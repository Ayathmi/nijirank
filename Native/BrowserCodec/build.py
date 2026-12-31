"""Build a single Nijirank VP9 plug-in using the pinned JuliaBinaryWrappers archives."""
import argparse
import hashlib
import io
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile
import urllib.request


ROOT = Path(__file__).resolve().parent
RELEASE = "https://github.com/JuliaBinaryWrappers/LibVPX_jll.jl/releases/download/LibVPX-v1.15.2%2B0"
# SHA-256 from Artifacts.toml at tag LibVPX-v1.15.2+0.
TARGETS = {
    "windows": ("x86_64-w64-mingw32", "x86_64-windows-gnu", "Windows/x86_64/nijirank_vpx.dll",
                "a696854076d16d795cd943c5b31a9c79d86fd6c6350a1e7a7a5cd788a36b5c97"),
    "linux": ("x86_64-linux-gnu", "x86_64-linux-gnu.2.35", "Linux/x86_64/libnijirank_vpx.so",
              "60816164da8adceaae0ab1c59b65abe448ca71545c01fb7c54c551cdd6a485bb"),
    "macos": ("aarch64-apple-darwin", "aarch64-macos.12.0", "OSX/ARM64/libnijirank_vpx.dylib",
              "ef021884c82d3db2b93264c3610f1100673668de900b2bc2a53f86cc7911ced9"),
}
EXPORTS = ("nr_vp9_create", "nr_vp9_encode", "nr_vp9_destroy")


def tool(name):
    path = shutil.which(name)
    if not path:
        raise FileNotFoundError(name)
    return Path(path).resolve()


def build(args, work):
    arch, target, relative, expected = TARGETS[args.platform]
    zig = tool(args.zig)
    if args.archive:
        data = args.archive.read_bytes()
    else:
        with urllib.request.urlopen(f"{RELEASE}/LibVPX.v1.15.2.{arch}.tar.gz", timeout=60) as response:
            data = response.read()
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"Unexpected LibVPX archive for {arch}")
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as tar:
        tar.extractall(work, filter="data")

    def run(*cmd):
        subprocess.run(cmd, cwd=work, check=True)

    windows = args.platform == "windows"
    archive = "bin/libvpx.a" if windows else "lib/libvpx.a"
    filename = Path(relative).name
    cc = [zig, "cc", "-target", target, "-std=c11", "-fvisibility=hidden", "-O3",
          "-fPIC", "-Iinclude", ROOT / "encoder.c"]
    if windows:
        # The MinGW archive references the classic CRT setjmp pair.
        (work / "crt.def").write_text("LIBRARY msvcrt.dll\nEXPORTS\n_setjmp\nlongjmp\n", encoding="ascii")
        run(zig, "dlltool", "-m", "i386:x86-64", "-d", "crt.def", "-l", "crt.a")
        run(*cc, "-shared", archive, "crt.a", "-o", filename, "-lpthread", "-s")
    elif args.platform == "linux":
        symbols = "{ global: " + "; ".join(EXPORTS) + "; local: *; };"
        (work / "exports.map").write_text(symbols, encoding="ascii")
        run(*cc, "-shared", archive, "-o", filename, "-Wl,--version-script=exports.map",
            "-lm", "-lpthread", "-Wl,--no-undefined", f"-Wl,-soname,{filename}", "-s")
    else:
        lld = tool(args.lld)
        system = zig.parent / "lib/libc/darwin/libSystem.tbd"
        (work / "exports.txt").write_text("".join(f"_{s}\n" for s in EXPORTS), encoding="ascii", newline="\n")
        run(*cc, "-c", "-o", "encoder.o")
        run(lld, "-flavor", "darwin", "-arch", "arm64", "-platform_version", "macos", "12.0", "15.0",
            "-dylib", "-dead_strip", "-install_name", f"@rpath/{filename}", "-exported_symbols_list",
            "exports.txt", "-o", filename, "encoder.o", archive, system)

    dest = args.output / relative
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(work / filename, dest)
    print(dest)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("platform", choices=TARGETS)
    parser.add_argument("--zig", default="zig", help="Zig 0.14.1 executable")
    parser.add_argument("--lld", default="lld", help="LLD 22 executable with Darwin support (macOS only)")
    parser.add_argument("--archive", type=Path, help="Local LibVPX archive for this target")
    parser.add_argument("--output", required=True, type=Path, help="Destination root, e.g. Assets/Plugins/NijirankVpx")
    with tempfile.TemporaryDirectory(prefix="nijirank-vpx-") as scratch:
        build(parser.parse_args(), Path(scratch))
