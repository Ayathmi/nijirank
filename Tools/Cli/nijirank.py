#!/usr/bin/env python3
"""Nijirank desktop automation. Requires Python 3.9+, standard library only."""
import argparse
import base64
import contextlib
import ctypes
import hmac
import json
import math
import os
from pathlib import Path
import re
import secrets
import socket
import struct
import subprocess
import sys
import time

FROZEN = getattr(sys, "frozen", False)
HERE = Path(sys.executable if FROZEN else __file__).resolve().parent
HOME = Path.home() / ".nijirank" / "cli"
WINDOWS = sys.platform == "win32"
NAME = re.compile(r"[A-Za-z0-9][A-Za-z0-9_-]{0,47}")
HELP = """Nijirank CLI   |   nijirank [--instance NAME] GROUP ACTION [--option VALUE ...]
Default instance: main. All commands return JSON. Use app start for automation.

launch    [--player PATH] [--path MODEL]   Open a normal desktop window without automation.
app       start [--player PATH] [--saved] [--width W --height H], list, status, wait [--frames N], stop, restart
          registration, register, unregister (shared OS search entry for the current user)
model     list, library, load --path FILE, get, reload, select, set, fit, move --to N, remove, clear
param     list [--search TEXT], sources, get, set, auto, map, reset
physics   get, set [--enabled BOOL] [--paused BOOL], reset, step --seconds S
animation list, set [--playing BOOL] [--speed S] [--time S] [--clip N] [--clip-playing BOOL] [--loop BOOL]
stage     get [--include-url true], set, snapshot --path FILE.png [--transparent true] [--frames N] [--overwrite true]
tracking  status, devices, start --source vts|camera, calibrate, channels, inject, stop
room      host, join, status, share --layer N --enabled BOOL, wait, leave
batch     --file STEPS.json   (or --file - for stdin)

--layer N defaults to the selected layer. Indices start at 0. Select axes by --index N or --name NAME [--slot N].
model set  --x X --y Y --zoom Z --brightness B --opacity A --visible BOOL --mirror BOOL --parent N
param set  --index N --value V   or   --values JSON
param map  --index N --source NAME --input-low N --input-high N --output-low N --output-high N --damping N
stage set  --color RRGGBB --alpha A --media PATH --width W --height H --fullscreen BOOL --fps N --vsync BOOL
           --ui BOOL --language zh-CN|en-US|ja-JP|ko-KR|zh-TW
tracking   start --source vts --address IP --port N --local-port N   or   inject --yaw N --channels JSON
room       host --port N   |   join --address IP --port N --code CODE   |   wait --members N --guests N --motion true

Global: --instance NAME, --timeout SECONDS, --pretty, --args JSON (use - to read stdin, @FILE to read a file).
Use --player for the first launch from a source checkout, or set NIJIRANK_PLAYER. Test sessions use isolated
in-memory preferences by default. --saved loads and changes the normal profile. See Docs/Cli.md for examples."""


def read_json(value):
    if value == "-":
        text = sys.stdin.buffer.read().decode("utf-8-sig")
    elif value.startswith("@"):
        text = Path(value[1:]).read_text(encoding="utf-8-sig")
    else:
        text = value
    return json.loads(text)


def prepare(command, args):
    if not isinstance(args, dict):
        raise ValueError("Expected an argument object")
    for k in ("path", "media", "player"):
        if k in args:
            if not isinstance(args[k], str) or not args[k].strip():
                raise ValueError("Invalid " + k)
            args[k] = str(Path(args[k]).expanduser().absolute())
    if command == "batch":
        if "file" in args:
            src = args.pop("file")
            if "steps" in args:
                raise ValueError("Use only one batch input")
            args["steps"] = read_json("-" if src == "-" else "@" + src)
        if not isinstance(args.get("steps"), list):
            raise ValueError("Expected an array of steps")
        for step in args["steps"]:
            if not isinstance(step, dict) or not isinstance(step.get("command"), str):
                raise ValueError("Every step needs a command")
            step["command"] = step["command"].strip().replace(" ", ".")
            if step["command"] == "batch":
                raise ValueError("Nested batches are not supported")
            prepare(step["command"], step.setdefault("args", {}))
    return args


def parse():
    parser = argparse.ArgumentParser(add_help=False, allow_abbrev=False, exit_on_error=False)
    parser.add_argument("--instance", "-i", default="main")
    parser.add_argument("--timeout", type=float, default=45)
    parser.add_argument("--args", default="{}")
    parser.add_argument("--pretty", action="store_true")
    options, rest = parser.parse_known_args()
    if not NAME.fullmatch(options.instance):
        raise ValueError("Use a 1-48 character instance name with letters, digits, _ or -")
    if not math.isfinite(options.timeout) or not 0 < options.timeout <= 3600:
        raise ValueError("Timeout must be in (0, 3600] seconds")
    if not rest:
        raise ValueError("A command is required")
    command = rest.pop(0)
    if command in ("start", "stop", "restart", "list", "status", "launch"):
        command = "app." + command
    elif command == "snapshot":
        command = "stage.snapshot"
    elif command != "batch" and "." not in command:
        if not rest or rest[0].startswith("--"):
            raise ValueError("Expected an action. See --help")
        command += "." + rest.pop(0)
    args = read_json(options.args)
    if not isinstance(args, dict):
        raise ValueError("--args requires a JSON object")
    while rest:
        flag, sep, value = rest.pop(0).partition("=")
        if not re.fullmatch(r"--[A-Za-z][A-Za-z0-9-]*", flag):
            raise ValueError("Expected --option, received " + flag)
        key = re.sub("-([a-z])", lambda m: m[1].upper(), flag[2:])
        if key in args:
            raise ValueError("Duplicate option " + flag)
        if not sep:
            if not rest or rest[0].startswith("--"):
                if key not in {"saved", "transparent", "overwrite", "all", "includeCode", "includeUrl", "reset"}:
                    raise ValueError("Expected value for " + flag)
                value = "true"
            else:
                value = rest.pop(0)
        args[key] = read_json(value) if key in {"channels", "values", "steps"} else value
    return options, command, prepare(command, args)


def alive(pid):
    if WINDOWS:
        kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        kernel.OpenProcess.restype = ctypes.c_void_p
        handle = kernel.OpenProcess(0x100000, False, pid)
        if not handle:
            return ctypes.get_last_error() == 5
        try:
            return kernel.WaitForSingleObject(ctypes.c_void_p(handle), 0) == 258
        finally:
            kernel.CloseHandle(ctypes.c_void_p(handle))
    try:
        os.kill(pid, 0)
        return True
    except ProcessLookupError:
        return False


@contextlib.contextmanager
def lifecycle(folder):
    # Only competing launches/restarts need a filesystem lock. It is released by the OS on exit.
    folder.mkdir(parents=True, exist_ok=True, mode=0o700)
    with (folder / "lifecycle.lock").open("a+b") as lock:
        lock.seek(0)
        if WINDOWS:
            import msvcrt
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        else:
            import fcntl
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        yield


def current(folder):
    path = folder / "session.json"
    if not path.exists():
        return None
    session = json.loads(path.read_text(encoding="utf-8"))
    return session if alive(session["pid"]) else None


def public(session):
    return {k: session[k] for k in ("instance", "pid", "log", "player", "saved")}


def exchange(session, command, args, timeout):
    body = json.dumps({"command": command, "args": args}, ensure_ascii=False, allow_nan=False).encode()
    if len(body) > 1024 * 1024:
        raise ValueError("Command exceeds 1 MiB")
    key = base64.b64decode(session["key"])
    port = int(Path(session["endpoint"]).read_text(encoding="ascii"))
    with socket.create_connection(("127.0.0.1", port), timeout) as sock:
        sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        with sock.makefile("rb") as stream:
            hello = secrets.token_bytes(32)
            sock.sendall(hello)
            nonce, signature = stream.read(32), stream.read(32)
            if len(nonce) != 32 or not hmac.compare_digest(signature, hmac.digest(key, hello, "sha256")):
                raise RuntimeError("Instance verification failed")
            sock.sendall(struct.pack(">I", len(body)) + hmac.digest(key, nonce + body, "sha256") + body)
            payload = stream.read(32 * 1024 * 1024 + 1)
            if not payload or len(payload) > 32 * 1024 * 1024:
                raise RuntimeError("No valid response from the player")
            return json.loads(payload)


def player_path(requested):
    supplied = requested or os.environ.get("NIJIRANK_PLAYER")
    if supplied:
        player = Path(supplied).expanduser().absolute()
    elif WINDOWS:
        player = HERE.parent / "nijirank.exe"
    elif sys.platform == "darwin":
        player = HERE.parent / "nijirank.app"
    else:
        player = HERE.parent / "nijirank.x86_64"
    if player.suffix == ".app":
        player = player / "Contents" / "MacOS" / "nijirank"
    if not player.is_file():
        raise ValueError("Cannot find Player. Supply --player PATH or set NIJIRANK_PLAYER")
    return player


def launch_options(args):
    unknown = args.keys() - {"player", "saved", "width", "height"}
    if unknown:
        raise ValueError("Unknown start options: " + ", ".join(sorted(unknown)))
    player = player_path(args.get("player"))
    saved = str(args.get("saved", False)).lower()
    if saved not in ("true", "false"):
        raise ValueError("--saved must be true or false")
    saved = saved == "true"
    screen = []
    if "width" in args or "height" in args:
        width, height = int(args.get("width", 0)), int(args.get("height", 0))
        if not 320 <= width <= 16384 or not 240 <= height <= 16384:
            raise ValueError("Specify width and height together (at least 320x240)")
        screen = ["-screen-width", str(width), "-screen-height", str(height), "-screen-fullscreen", "0"]
    return player, saved, screen


def spawn(player, options, env):
    if WINDOWS and FROZEN:
        ctypes.windll.kernel32.SetDllDirectoryW(None)
    return subprocess.Popen([str(player), *options], env=env, cwd=player.parent, stdin=subprocess.DEVNULL,
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                            start_new_session=not WINDOWS,
                            creationflags=subprocess.CREATE_NEW_PROCESS_GROUP if WINDOWS else 0)


def launch(args):
    unknown = args.keys() - {"player", "path"}
    if unknown:
        raise ValueError("Unknown launch options: " + ", ".join(sorted(unknown)))
    player = player_path(args.get("player"))
    model = args.get("path")
    if model and not Path(model).is_file():
        raise ValueError("Cannot find model: " + model)
    env = {k: v for k, v in os.environ.items() if not k.startswith("NIJIRANK_CLI_")}
    child = spawn(player, [model] if model else [], env)
    return {"ok": True, "result": {"pid": child.pid, "player": str(player)}}


def start(folder, timeout, player, saved, screen):
    sid = secrets.token_hex(12)
    log = folder / "player.log"
    endpoint = folder / (sid + ".port")
    secret = base64.b64encode(secrets.token_bytes(32)).decode("ascii")
    env = dict(os.environ, NIJIRANK_CLI_SECRET=secret, NIJIRANK_CLI_ENDPOINT=str(endpoint),
               NIJIRANK_CLI_MODE="saved" if saved else "isolated")
    child = spawn(player, ["-logFile", str(log), *screen], env)
    session = dict(instance=folder.name, pid=child.pid, key=secret, endpoint=str(endpoint),
                   player=str(player), log=str(log), saved=saved)
    temp = folder / (sid + ".tmp")
    with temp.open("x", encoding="utf-8") as state:
        json.dump(session, state)
    temp.replace(folder / "session.json")
    until = time.monotonic() + timeout
    while not endpoint.exists():
        if child.poll() is not None:
            raise RuntimeError(f"Player exited with {child.returncode}. See {log}")
        if time.monotonic() >= until:
            raise TimeoutError(f"Player {child.pid} has not reported readiness. See {log}")
        time.sleep(.08)
    response = exchange(session, "app.status", {}, max(.1, until - time.monotonic()))
    if response["ok"]:
        response["result"].update(public(session))
    return response


def stop(folder, session, timeout):
    response = exchange(session, "app.stop", {}, timeout)
    if not response["ok"]:
        return response
    until = time.monotonic() + timeout
    while alive(session["pid"]):
        if time.monotonic() > until:
            raise TimeoutError("Shutdown requested, but the instance is still running")
        time.sleep(.08)
    (folder / "session.json").unlink(missing_ok=True)
    Path(session["endpoint"]).unlink(missing_ok=True)
    return {"ok": True, "result": {"stopped": True, "instance": session["instance"], "pid": session["pid"]}}


def run(opt, cmd, args):
    if cmd == "app.launch":
        return launch(args)
    folder = HOME / opt.instance
    if cmd in ("app.stop", "app.list", "app.status") and args:
        raise ValueError("This command takes no arguments")
    if cmd == "app.list":
        instances = []
        for path in sorted(HOME.glob("*/session.json")):
            session = current(path.parent)
            if session:
                instances.append(dict(public(session), ready=Path(session["endpoint"]).exists()))
        return {"ok": True, "result": {"instances": instances}}
    if cmd in ("app.start", "app.stop", "app.restart"):
        with lifecycle(folder):
            session = current(folder)
            if session and cmd == "app.start":
                raise RuntimeError(f"Instance {opt.instance} is already running")
            if cmd == "app.stop":
                if session:
                    return stop(folder, session, opt.timeout)
                return {"ok": True, "result": {"stopped": False, "instance": opt.instance}}
            if session:
                args.setdefault("player", session["player"])
                args.setdefault("saved", session["saved"])
            options = launch_options(args)
            if session:
                response = stop(folder, session, opt.timeout)
                if not response["ok"]:
                    return response
            return start(folder, opt.timeout, *options)
    session = current(folder)
    if not session:
        raise RuntimeError(f"No active instance {opt.instance}. Use app start first.")
    if not Path(session["endpoint"]).is_file():
        raise RuntimeError("Player is still starting. See " + session["log"])
    response = exchange(session, cmd, args, opt.timeout)
    if response["ok"] and cmd == "app.status":
        response["result"].update(public(session))
    return response


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    if len(sys.argv) == 1 or any(x in sys.argv[1:] for x in ("-h", "--help")):
        print(HELP)
        return 0
    try:
        opt, cmd, args = parse()
        if not WINDOWS and cmd != "app.launch":
            os.umask(0o077)
        result = run(opt, cmd, args)
    except (OSError, ValueError, RuntimeError, KeyError, TypeError, argparse.ArgumentError) as error:
        result = {"ok": False, "error": str(error), "type": type(error).__name__}
    print(json.dumps(result, ensure_ascii=False, indent=2 if "--pretty" in sys.argv else None))
    return 0 if result["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
