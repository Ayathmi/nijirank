# 用 CLI 测试面捕与并行演出

以下示例使用 PowerShell 7。将 `nijirank` 换成你安装的命令路径，并按实际情况填写 Player 和模型路径。新启动的 CLI 测试实例默认使用独立的内存偏好。在同一台电脑上启动两个实例时，为它们指定不同的 `--instance`。

## 没有摄像头时测试绑定

```powershell
nijirank --instance rig app start --player $player --timeout 60
nijirank --instance rig model load --path $model
nijirank --instance rig tracking inject --yaw 20 --pitch -8 --channels '{"EyeBlinkLeft":1,"JawOpen":0.65}'
nijirank --instance rig tracking channels
nijirank --instance rig app wait --frames 2
nijirank --instance rig param list --layer 0
nijirank --instance rig tracking calibrate
nijirank --instance rig tracking inject --yaw 25 --pitch -8 --channels '{"TongueOut":1}'
nijirank --instance rig tracking calibrate --reset true
nijirank --instance rig tracking stop
```

每次 `inject` 替换整帧。未指定的通道归零，姿态一直保持到下次注入或停止。单独执行 `tracking inject` 可送入全零中性帧。模拟数据与实机数据走同一套校准、映射和物理计算。上例中校准后再次注入的相对偏航为 5°，重置校准后为 25°。如模型参数已被手动固定，请先恢复自动映射。

输入值会立即更新，模型参数在之后的渲染帧中求值。批量调用时，在注入和读取模型参数之间加入 `app.wait` 步骤。涉及阻尼或弹簧时可适当增加等待帧数，或连续采样观察变化。

`tracking channels` 返回 `result.channels`，其中包括 52 个表情权重和 10 个姿态分量。键名固定，不随界面语言切换。`--channels` 接受这个对象，忽略键名大小写。表情权重范围为 0 到 1，其他分量的输入范围为 −360 到 360。头部角度按度输入，可写 `HeadYaw`、`HeadPitch`、`HeadRoll` 或使用对应的 `--yaw`、`--pitch`、`--roll`，同一帧不得重复指定。位置使用 `PositionX/Y/Z`，眼部方向使用 `LeftEyeX/Y` 和 `RightEyeX/Y`。例如 `{"PositionX":0.2,"LeftEyeY":0.7}`。

## 连接实机

```powershell
nijirank --instance rig tracking start --source vts --address 192.168.1.25 --port 21412 --local-port 11125 --wait-ms 5000
nijirank --instance rig tracking status
nijirank --instance rig tracking stop

nijirank --instance rig tracking devices
$camera = (nijirank --instance rig tracking devices --device default | ConvertFrom-Json).result.devices[0]
$camera.modes | Format-Table
nijirank --instance rig tracking start --source camera --device $camera.id --mode $camera.modes[0].key --wait-ms 5000
nijirank --instance rig tracking status
nijirank --instance rig tracking stop
```

- 切换输入源或重新配置前先执行 `tracking stop`。VTube Studio 地址支持 IPv4 和 IPv6。同机多个实例监听同一网卡时，为它们分配不同的本机 UDP 端口。
- 查询摄像头模式时，`--device` 可指定设备 ID、设备名或 `default`。启动时 `--mode` 接受设备返回的完整模式键。指定设备但未指定模式时使用该设备的首选模式。枚举或启用摄像头可能触发系统授权。
- `tracking start` 默认在启动输入后返回。传入 `--wait-ms` 可等待首帧，最多 60000 毫秒，到时返回当前状态。若需要更长的 CLI 请求时限，请同时增大 `--timeout`，单位为秒。
- `listening` 表示输入源正在工作，`tracked` 表示当前帧检测到人脸。仅在 `tracked` 为真时执行校准。检查 `state`、`message`、`frames`、`invalid`、`rate` 可以区分等待数据、没有人脸、信号中断和设备报错。

## 在同一台电脑上验证房间同步

仅在可信局域网中测试。主持人创建房间时会在本机网络接口上监听房间端口，示例使用回环地址入房。共享操作会向房间成员发送完整的模型文件。请使用有权共享的测试模型。详见[并行演出](Room.md)。

```powershell
nijirank --instance host app start --player $player --timeout 60
nijirank --instance guest app start --player $player --timeout 60
nijirank --instance host model load --path $model
$room = (nijirank --instance host room host --port 38507 | ConvertFrom-Json).result
try {
    $join = @{ address = "127.0.0.1"; port = $room.port; code = $room.code } | ConvertTo-Json -Compress
    $join | nijirank --instance guest room join --args -
    nijirank --instance host room share --layer 0 --enabled true
    nijirank --instance host tracking inject --yaw 15 --channels '{"JawOpen":0.7}'
    $ready = nijirank --instance guest room wait --members 2 --guests 1 --motion true --wait-ms 20000 --timeout 30 | ConvertFrom-Json
    if (-not $ready.ok) { throw "Guest model did not receive a pose." }
    $layer = $ready.result.guests[0].layer
    nijirank --instance guest param list --layer $layer
    nijirank --instance host room share --layer 0 --enabled false
} finally {
    nijirank --instance host tracking stop
    nijirank --instance guest room leave
    nijirank --instance host room leave
}
```

- `room host` 每次生成新房间码，成功时返回 `result.code`。`room status` 默认省略房间码。主持端可显式传入 `--include-code true`。不要将房间码写入脚本、日志或直播画面。
- `room join` 支持局域网或回环 IPv4。房间连接默认等待 12 秒。端口范围为 1 到 65535，默认 38507。
- `room share` 使用从零开始的图层下标，省略 `--layer` 时使用当前选中图层。仅可共享本地 INP 或 INX。命令等待本机读取模型完成。对端可通过 `room wait` 等待模型加载和动作到达。
- `room wait` 中 `--members` 是含本机在内的最少成员数，`--guests` 是最少已加载远端模型数。`--motion true` 要求相应数量的角色已收到至少一帧动作，省略角色数时默认为 1。它不会等待特定动作完成。大模型可增加 `--wait-ms` 和 `--timeout`。
- `room status` 中的 `shares` 是本地共享角色，`guests` 是远端角色。远端角色的 `layer` 在加载前为 −1。同步后可以读取对应模型参数，与发送端比较。取消共享后，对端会在收到撤销通知时移除相应角色。离开房间会清除本机远端模型缓存。主持人执行 `room leave` 会结束整个房间。
