using System;
using System.Net;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static Nijirank.Features.Tracking.CliArgs;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        async UniTask<JToken> CliRoomCommand(string command, JObject args)
        {
            switch (command)
            {
                case "room.status":
                    Only(args, "includeCode");
                    return CliRoomStatus(Bool(args, "includeCode", false));
                case "room.host":
                case "room.join":
                    await CliEnterRoom(command == "room.host", args);
                    return CliRoomStatus(command == "room.host");
                case "room.share":
                    await CliShare(args);
                    break;
                case "room.wait":
                    Only(args, "members", "guests", "motion", "waitMs");
                    int members = Int(args, "members", 1, 1, PerformanceRoom.MaxMembers);
                    bool motion = Bool(args, "motion", false);
                    int guests = Int(args, "guests", motion ? 1 : 0, motion ? 1 : 0,
                        (PerformanceRoom.MaxMembers - 1) * PerformanceRoom.MaxActorsPerMember);
                    bool Ready()
                    {
                        if (!_connected || _headcount < members) return false;
                        int loaded = 0;
                        foreach (Guest guest in _guests.Values)
                            if (guest.Layer != null && (!motion || guest.Latest != null)) loaded++;
                        return loaded >= guests;
                    }
                    await CliWaitForRoom(Ready, Int(args, "waitMs", 10000, 1, 60000));
                    break;
                case "room.leave":
                    Only(args);
                    LeaveRoom(true);
                    break;
                default:
                    throw new ArgumentException("Unknown command: " + command);
            }
            return CliRoomStatus(false);
        }

        JObject CliRoomStatus(bool includeCode)
        {
            var shares = new JArray();
            foreach (var pair in _shares)
            {
                shares.Add(new JObject
                {
                    ["layer"] = Layers.IndexOf(pair.Key), ["slot"] = pair.Value,
                    ["name"] = pair.Key.Model.Name, ["ready"] = _room?.IsShareReady(pair.Value) == true
                });
            }
            var guests = new JArray();
            foreach (var pair in _guests)
            {
                var guest = pair.Value;
                guests.Add(new JObject
                {
                    ["id"] = pair.Key, ["name"] = guest.Name,
                    ["layer"] = guest.Layer == null ? -1 : Layers.IndexOf(guest.Layer),
                    ["ready"] = guest.Layer != null, ["failed"] = guest.Failed,
                    ["motion"] = guest.Latest != null, ["poseValues"] = guest.Latest?.Length ?? 0
                });
            }
            var status = new JObject
            {
                ["role"] = _room == null ? "none" : _hosting ? "host" : "guest",
                ["connected"] = _connected, ["port"] = _room?.Port ?? 0,
                ["members"] = _headcount, ["shares"] = shares, ["guests"] = guests
            };
            if (_room != null && !_hosting) status["address"] = _hostAddress;
            if (_connected && _hosting && includeCode) status["code"] = _hostCode;
            return status;
        }

        async UniTask CliEnterRoom(bool host, JObject args)
        {
            if (host) Only(args, "port", "waitMs");
            else Only(args, "port", "address", "code", "waitMs");
            if (_room != null) throw new InvalidOperationException("Leave the current room first.");
            if (_loading || _restoring) throw new InvalidOperationException("Wait for model loading to finish.");
            int port = Int(args, "port", 38507, 1, 65535);
            int wait = Int(args, "waitMs", 12000, 1, 60000);
            if (host) _hostCode = PerformanceRoom.NewCode();
            else
            {
                string address = Str(args, "address").Trim(), code = Str(args, "code").Trim();
                if (!IPAddress.TryParse(address, out var ip) || ip.ToString() != address || !PerformanceRoom.Local(ip))
                    throw new ArgumentException("Use the host's LAN or loopback IPv4 address.");
                if (!RoomTls.Valid(code)) throw new ArgumentException("Invalid room code.");
                _hostAddress = address;
                _roomCode = code;
            }
            _hosting = host;
            _roomPort = port.ToString();
            EnterRoom();
            var room = _room;
            try
            {
                // A guest receives its seat before the host publishes the first roster.
                await CliWaitForRoom(() => _connected && _headcount >= (host ? 1 : 2), wait);
            }
            catch
            {
                if (_room == room && room != null) LeaveRoom(true);
                throw;
            }
        }

        async UniTask CliShare(JObject args)
        {
            Only(args, "layer", "enabled", "waitMs");
            if (!_connected) throw new InvalidOperationException("Connect to a room first.");
            int index = Int(args, "layer", _layout.selected, 0, Layers.Count - 1);
            if ((uint)index >= Layers.Count) throw new ArgumentException("Select a local model layer.");
            var layer = Layers[index];
            if (layer.Remote || layer.Model == null || layer.Model.IsImage)
                throw new ArgumentException("Only local INP or INX models can be shared.");
            bool enabled = Bool(args, "enabled");
            int wait = Int(args, "waitMs", 10000, 1, 60000);
            bool active = _shares.TryGetValue(layer, out int slot);
            if (enabled != active)
            {
                if (enabled && _shares.Count >= PerformanceRoom.MaxActorsPerMember)
                    throw new InvalidOperationException("Avatar sharing limit reached.");
                SetShare(layer, enabled);
                if (_page == Page.Room) Redraw();
            }
            if (!enabled) return;
            if (!_shares.TryGetValue(layer, out slot))
                throw new InvalidOperationException("Could not share the selected model.");

            var room = _room;
            string failure = null;
            void OnFailure(int failed, string error) { if (failed == slot) failure = error; }
            room.ShareFailed += OnFailure;
            try
            {
                bool Ready()
                {
                    if (!_shares.TryGetValue(layer, out int current) || current != slot)
                        throw new InvalidOperationException(failure ?? "The share was cancelled.");
                    return room.IsShareReady(slot);
                }
                await CliWaitForRoom(Ready, wait);
            }
            catch
            {
                if (!active && _room == room && _shares.TryGetValue(layer, out int current) && current == slot)
                {
                    SetShare(layer, false);
                    if (_page == Page.Room) Redraw();
                }
                throw;
            }
            finally { room.ShareFailed -= OnFailure; }
        }

        // Room events and stage loading are pumped by the view's LateUpdate. Never block
        // the main thread, or accidentally resume a command against a replacement room.
        async UniTask CliWaitForRoom(Func<bool> ready, int waitMs)
        {
            var room = _room ?? throw new InvalidOperationException("No active room.");
            string failure = null;
            void OnClosed(string error) => failure = error;
            room.Closed += OnClosed;
            double until = Time.realtimeSinceStartupAsDouble + waitMs / 1000d;
            try
            {
                while (_room == room)
                {
                    if (ready()) return;
                    if (Time.realtimeSinceStartupAsDouble >= until)
                        throw new InvalidOperationException("Timed out waiting for the room. Check room status.");
                    await UniTask.NextFrame(cancellationToken: Lifetime);
                }
                throw new InvalidOperationException(failure ?? "Room closed.");
            }
            finally { room.Closed -= OnClosed; }
        }
    }
}
