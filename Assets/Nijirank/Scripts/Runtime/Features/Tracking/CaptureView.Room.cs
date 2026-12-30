using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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
        StageLayer _sharedActor;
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
                    Heading(L("房间码   ", "Room code   ") + _hostCode);
                    foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                        {
                            if (unicast.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                            string endpoint = unicast.Address + ":" + _roomPort;
                            Choice((endpoint, () => { GUIUtility.systemCopyBuffer = unicast.Address.ToString(); Toast(L("已复制地址", "Address copied")); }, false));
                        }
                    }
                }
                else Heading(_hostAddress + ":" + _roomPort);
                Choice((L("我  ·  ", "You  ·  ") + _sharedActor.Model.Name,
                    () => SelectLayer(Layers.IndexOf(_sharedActor)), _sharedActor == Selection));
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
            if (SelectedModel == null || SelectedModel.IsImage || _restoring || _loading)
            {
                Heading(L("请先选择要分享的本地角色", "Select a local avatar to share"));
                Choice((Title(Page.Layers), () => Switch(Page.Layers), false));
                return;
            }
            Heading(L("共享角色", "Shared avatar"));
            Choice((SelectedModel.Name, () => Switch(Page.Layers), true));
            if (!_hosting)
            {
                Heading(L("主持人 IPv4 地址", "Host IPv4"));
                var address = Field(_rows, "Host IP", _hostAddress, "192.168.1.10", 0, Row(42), RowWidth, true);
                address.onValueChanged.AddListener(s => _hostAddress = s);
            }
            Heading(L("端口    /    房间码", "Port    /    Room code"));
            float width = (RowWidth-8)/2, y = Row(42);
            var port = Field(_rows, "Room port", _roomPort, "38507", 0, y, width, false);
            port.onValueChanged.AddListener(s => _roomPort = s);
            if (_hosting)
            {
                _hostCode ??= PerformanceRoom.NewCode();
                ActionButton(_rows, "New code", width+8, y, width, 42,
                    () => { _hostCode = PerformanceRoom.NewCode(); Redraw(); }, _hostCode + "   ↻");
            }
            else
            {
                var code = Field(_rows, "Room code", "", "000000", width+8, y, width, false);
                code.characterLimit = 6;
                code.text = _roomCode;
                code.onValueChanged.AddListener(s => _roomCode = s);
            }
            Label(_rows, L("只与可信局域网成员联动。入房会向全员发送所选模型文件，之后仅同步动作。对方模型仅缓存在内存，离开时清除。",
                "Trusted LAN only. Joining shares the selected model file with everyone, then only motion. Guest models stay in memory until you leave."),
                2, Row(94), RowWidth-4, 94, 13, Muted, false, TextAnchor.UpperLeft);
            Choice((_hosting ? L("创建房间", "Create room") : L("加入房间", "Join room"), EnterRoom, true));
        }

        void EnterRoom()
        {
            if (_room != null || SelectedModel == null || SelectedModel.IsImage || _restoring || _loading) return;
            if (!int.TryParse(_roomPort, out int port) || port < 1 || port > 65535 ||
                (!_hosting && (string.IsNullOrEmpty(_hostAddress) || _roomCode.Length != 6)))
            {
                Toast(L("请核对地址、端口和六位房间码", "Check the IP, port and six-digit code"));
                return;
            }
            _sharedActor = Selection;
            _room = new PerformanceRoom();
            _room.Arrived += (id, name, bytes) => AddGuest(id, name, bytes).Forget();
            _room.Departed += DropGuest;
            _room.Motion += (id, values) =>
            {
                if (!_guests.TryGetValue(id, out var guest)) return;
                guest.Latest = values;
                guest.Layer?.Model.ApplyPose(values);
            };
            _room.Closed += message => { LeaveRoom(true); Toast(message, 6); };
            if (_hosting) _room.Host(port, _hostCode, _sharedActor.path);
            else _room.Join(_hostAddress, port, _roomCode, _sharedActor.path);
            Redraw();
        }

        void TickRoom()
        {
            if (_room == null) return;
            _room.Tick();
            if (_room == null) return;
            int count = _room.MemberCount;
            bool changed = _connected != _room.Connected || count != _headcount;
            _connected = _room.Connected;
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
            int mask = 0;
            foreach (var other in _guests.Values) mask |= 1 << other.Seat;
            while ((mask & (1 << guest.Seat)) != 0) guest.Seat++;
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
            _sharedActor = null;
            _connected = _roomDirty = false;
            _headcount = 0;
            _hostCode = null;
            if (redraw) Redraw();
        }
    }
}
