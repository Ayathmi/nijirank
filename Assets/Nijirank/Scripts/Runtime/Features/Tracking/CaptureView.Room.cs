using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Rendering;
using UnityEngine;

namespace Nijirank.Features.Tracking
{
    public sealed partial class CaptureView
    {
        sealed class Guest
        {
            public readonly CancellationTokenSource Lifetime = new();
            public StageLayer Layer;
            public PuppetModel Loading = new();
            public float[] Latest;
            public string Name;
            public int Seat;
            public bool Failed;
        }

        readonly Dictionary<int, Guest> _guests = new();
        PerformanceRoom _room;
        readonly Dictionary<StageLayer, int> _shares = new();
        bool _hosting = true, _connected;
        string _hostAddress = "", _roomPort = "38507", _roomCode = "";
        string _hostCode;
        int _headcount;
        bool _roomDirty;

        void RemoteNotice(RectTransform parent)
        {
            var note = Label(parent, L("该角色的动作由房间成员控制", "This actor is controlled by a room member"),
                0, 0, 0, 0, 14, Muted, false, Center);
            Stretch(note.rectTransform, 12, 0, 12);
        }

        void ShowRoom(RectTransform body)
        {
            StartRows(body);
            if (_room != null)
            {
                Heading(_connected ? L("正在演出", "On stage") + "    " + _headcount + " / " + PerformanceRoom.MaxMembers
                    : L("连接中…", "Connecting…"));
                if (_hosting)
                {
                    Heading(L("房间码", "Room code"));
                    RoomText(_hostCode);
                    var shown = new HashSet<string>();
                    foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                        {
                            if (!PerformanceRoom.Local(unicast.Address)) continue;
                            string ip = unicast.Address.ToString();
                            if (!shown.Add(ip)) continue;
                            if (shown.Count == 1) Heading(L("可用地址", "Available addresses"));
                            RoomText(ip);
                        }
                    }
                }
                else RoomText(_hostAddress);
                Heading(L("端口", "Port") + "    " + _roomPort);
                ShareRows();
                foreach (var guest in _guests.Values)
                {
                    if (guest.Layer == null)
                        Heading(guest.Name + (guest.Failed ? L("   加载失败", "   Unavailable") : L("   加载中", "   Loading")));
                    else Choice((guest.Layer.Model.Name, () => SelectLayer(Layers.IndexOf(guest.Layer)), guest.Layer == Selection));
                }
                Choice((Title(Page.Display), () => Switch(Page.Display), false));
                Choice((_hosting ? L("结束演出", "End session") : L("离开房间", "Leave room"), () => LeaveRoom(true), false));
                return;
            }

            Choice((L("主持", "Host"), () => { _hosting = true; Redraw(); }, _hosting),
                   (L("加入", "Join"), () => { _hosting = false; Redraw(); }, !_hosting));
            if (!_hosting)
            {
                Heading(L("主持人 IPv4 地址", "Host IPv4"));
                var address = Field(_rows, "Host IP", _hostAddress, "192.168.1.10", 0, Row(42), RowWidth, true);
                address.onValueChanged.AddListener(s => _hostAddress = s);
            }
            Heading(L("端口", "Port"));
            var port = Field(_rows, "Room port", _roomPort, "38507", 0, Row(42), RowWidth, false);
            port.onValueChanged.AddListener(s => _roomPort = s);
            Heading(L("房间码", "Room code"));
            if (_hosting)
            {
                _hostCode ??= PerformanceRoom.NewCode();
                RoomText(_hostCode, true);
            }
            else
            {
                var code = Field(_rows, "Room code", "", L("粘贴房间码", "Paste room code"), 0, Row(42), RowWidth, false);
                code.characterLimit = RoomTls.CodeLength;
                code.onValidateInput = (_, _, c) => c is >= '0' and <= '9' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or '-' or '_' ? c : (char)0;
                code.text = _roomCode;
                code.onValueChanged.AddListener(s => _roomCode = s);
            }
            ShareRows();
            Label(_rows, L("请只在可信局域网中进行联动", "Only connect on a trusted LAN."),
                2, Row(36), RowWidth-4, 36, 13, Muted);
            Choice((_hosting ? L("创建房间", "Create room") : L("加入房间", "Join room"), EnterRoom, true));
        }

        void RoomText(string value, bool refresh = false)
        {
            float y = Row(36), x = RowWidth - (refresh ? 78 : 36);
            var label = Label(_rows, value, 2, y, x-8, 36, 16);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 11;
            label.resizeTextMaxSize = 16;
            RectTransform copy = null;
            copy = (RectTransform)ActionButton(_rows, "Copy", x, y, 36, 36, () =>
            {
                GUIUtility.systemCopyBuffer = value;
                Bubble(copy, L("已复制", "Copied"));
            }, icon: "roomCopy").transform;
            if (refresh)
                ActionButton(_rows, "New code", RowWidth-36, y, 36, 36,
                    () => { _hostCode = PerformanceRoom.NewCode(); Redraw(); }, icon: "roomRefresh");
        }

        void ShareRows()
        {
            Heading(L("共享角色", "Shared avatars"));
            bool any = false;
            foreach (var layer in Layers)
            {
                if (layer.Remote || layer.Model == null || layer.Model.IsImage) continue;
                any = true;
                float y = Row(34);
                var label = Label(_rows, layer.Model.Name, 2, y, RowWidth-56, 34);
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 11;
                label.resizeTextMaxSize = 15;
                Switch(_rows, "Share " + layer.Model.Name, RowWidth-46, y+5,
                    _shares.ContainsKey(layer), on => SetShare(layer, on));
            }
            if (!any) Choice((Title(Page.Layers), () => Switch(Page.Layers), false));
        }

        void SetShare(StageLayer layer, bool on)
        {
            if (on)
            {
                int slot = 0;
                while (_shares.ContainsValue(slot)) slot++;
                if (slot >= PerformanceRoom.MaxActorsPerMember)
                {
                    Toast(L("每人最多共享 8 个角色", "Share up to 8 avatars per member"));
                    Redraw();
                    return;
                }
                _shares[layer] = slot;
                if (_connected) _room.Share(slot, layer.path);
            }
            else if (_shares.TryGetValue(layer, out int slot))
            {
                _shares.Remove(layer);
                if (_connected) _room.Share(slot, null);
            }
        }

        void EnterRoom()
        {
            if (_room != null || _restoring || _loading) return;
            if (!int.TryParse(_roomPort, out int port) || port < 1 || port > 65535 ||
                (!_hosting && (string.IsNullOrEmpty(_hostAddress) || !RoomTls.Valid(_roomCode))))
            {
                Toast(L("请核对地址、端口和房间码", "Check the IP, port and room code"));
                return;
            }
            _room = new PerformanceRoom();
            _room.ShareFailed += (slot, message) =>
            {
                var layer = Layers.Find(l => _shares.TryGetValue(l, out int active) && active == slot);
                if (layer != null) _shares.Remove(layer);
                Toast(LocalizedError(message), 6);
                if (_page == Page.Room) _roomDirty = true;
            };
            _room.Arrived += (id, name, bytes) => AddGuest(id, name, bytes).Forget();
            _room.Departed += DropGuest;
            _room.Motion += (id, values) =>
            {
                if (!_guests.TryGetValue(id, out var guest)) return;
                guest.Latest = values;
                guest.Layer?.Model.ApplyPose(values);
            };
            _room.Closed += message => { LeaveRoom(true); Toast(LocalizedError(message), 6); };
            if (_hosting) _room.Host(port, _hostCode);
            else _room.Join(_hostAddress, port, _roomCode);
            Redraw();
        }

        void TickRoom()
        {
            if (_room == null) return;
            _room.Tick();
            if (_room == null) return;
            bool connected = _room.Connected;
            int count = _room.MemberCount;
            bool changed = _connected != connected || count != _headcount;
            if (!_connected && connected)
                foreach (var share in _shares) _room.Share(share.Value, share.Key.path);
            _connected = connected;
            _headcount = count;
            if (_roomDirty || (changed && _page == Page.Room))
            {
                _roomDirty = false;
                Redraw();
            }
        }

        async UniTask AddGuest(int id, string name, byte[] bytes)
        {
            var guest = new Guest { Name = name };
            ulong mask = 0;
            foreach (var other in _guests.Values) mask |= 1UL << other.Seat;
            while ((mask & (1UL << guest.Seat)) != 0) guest.Seat++;
            _guests.Add(id, guest);
            var token = guest.Lifetime.Token;
            try
            {
                await guest.Loading.LoadMemoryAsync(name, bytes, token);
                token.ThrowIfCancellationRequested();
                guest.Loading.ApplyPose(guest.Latest ?? guest.Loading.Pose);
                float offset = guest.Seat switch
                {
                    0 => .24f, 1 => -.24f, 2 => .38f, 3 => -.38f, 4 => .12f, 5 => -.12f, _ => 0
                };
                guest.Layer = new StageLayer { Remote = true, Model = guest.Loading,
                    center = new Vector2(.5f + offset, guest.Seat == 6 ? .32f : .5f), zoom = .8f };
                guest.Loading = null;
                Layers.Add(guest.Layer);
            }
            catch (Exception) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                guest.Failed = true;
                Toast(L("无法载入远端角色", "Unable to load guest avatar"));
            }
            finally
            {
                guest.Loading?.Dispose();
                guest.Loading = null;
                if (!token.IsCancellationRequested) _roomDirty = true;
            }
        }

        void DropGuest(int id)
        {
            if (!_guests.TryGetValue(id, out var guest)) return;
            _guests.Remove(id);
            guest.Lifetime.Cancel();
            guest.Lifetime.Dispose();
            guest.Loading?.Dispose();
            guest.Loading = null;
            guest.Latest = null;
            if (guest.Layer != null) RemoveAt(Layers.IndexOf(guest.Layer));
            guest.Layer = null;
            _roomDirty = true;
        }

        void LeaveRoom(bool redraw)
        {
            if (_room == null) return;
            _room.Dispose();
            _room = null;
            _shares.Clear();
            _roomCode = "";
            _connected = _roomDirty = false;
            _headcount = 0;
            _hostCode = null;
            if (redraw) Redraw();
        }
    }
}
