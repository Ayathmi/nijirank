# Nijirank CLI

建模 Agent 可以让同一个 Player 保持运行。初次导出后执行 `model load`，随后对同一个文件执行 `model reload`。每次设置一组姿态后调用 `stage snapshot`，即可比较两次导出的效果。CLI 只操作运行中的 Nijirank，模型文件保持不变。

## 快速开始

使用带 CLI 的新版构建。在 Windows 的 Player 目录打开 PowerShell 7，按实际情况填写 `$model`。有独立 CLI 可执行文件时直接使用它，脚本版可将第一行改为 `Set-Alias nijirank "$PWD\cli\nijirank.ps1"`，需 Python 3.9 或更新版本。

```powershell
Set-Alias nijirank "$PWD\cli\nijirank.exe"
$model = "D:\Models\Ayako-VTS.inp"
nijirank -i rig app start --width 1024 --height 768
nijirank -i rig model load --path $model
nijirank -i rig param list --search Head
nijirank -i rig animation set --playing false --time 0
nijirank -i rig physics set --enabled true --paused true
nijirank -i rig param set --values '{"HeadYaw":0.5,"MouthOpen":0.7}'
nijirank -i rig physics step --seconds 0.0166667
nijirank -i rig stage snapshot --transparent --path "$PWD/pose.png"
# 在 Nijigenerate 重新导出到同一路径后运行
nijirank -i rig model reload
nijirank -i rig stage snapshot --transparent --path "$PWD/pose-v2.png"
nijirank -i rig app stop
```

Linux 和 macOS 可直接运行 `python3 cli/nijirank.py --help`，或在有执行权限时运行 `./cli/nijirank`。macOS 的 `cli` 与 `nijirank.app` 同级。脚本只用标准库。Windows 的 `.cmd` 适用于 cmd.exe，PowerShell 传 JSON 请使用上面的 `.ps1` 或独立可执行文件。

在源码目录可以直接运行 `python Tools/Cli/nijirank.py -i rig app start --player <Player路径>`，也可以通过 `NIJIRANK_PLAYER` 指向指定构建。路径可指向 Windows EXE、Linux 可执行文件或 macOS 应用包。Unity 构建时自动复制脚本和用法说明到 Player 旁的 `cli` 文件夹。独立 Windows CLI 可通过 PyInstaller 的 `--onedir --name nijirank` 模式打包，将生成目录中的可执行文件和 `_internal` 一并放进 `cli`。

## 实例与命令结果

- `nijirank launch` 和 `nijirank app launch` 启动普通窗口，使用日常配置，可加 `--path 模型路径`。返回 Player 路径和 PID。普通窗口没有控制接口，不进入 `app list`，通过窗口自身关闭。
- 在「显示设置 → 系统搜索」注册后，Linux 在 `~/.local/bin/nijirank` 提供当前安装位置对应的 CLI。若该目录未在 PATH 中，请运行 `~/.local/bin/nijirank launch`。脚本需要 Python 3.9 或更高版本。
- 受控实例可执行 `app registration` 读取系统搜索入口的目标路径，`app register` 改用当前实例，`app unregister` 撤销入口。这些操作会修改当前用户所有安装版本共享的系统入口，即使实例使用临时偏好也会生效。
- `app start` 以空白模型、音频及追踪偏好启动。加 `--saved` 会读取并修改日常使用的配置，避免让多个实例同时写同一份配置。窗口尺寸等 Unity 自身的系统设置不在临时偏好范围内。
- `app list` 列出本用户的 CLI 实例。使用 `--instance NAME` 或 `-i NAME` 选择实例，默认名是 `main`。实例名使用字母、数字、短横线和下划线，首字符为字母或数字。另一个会话用同一名称即可接续操作。
- `app status` 返回 PID、版本、日志路径、追踪状态和舞台信息。`app wait --frames 2` 等待玩家循环推进两帧。`app restart` 正常退出后重新启动，临时舞台会清空。`app stop` 等待实例退出，不按进程名强制结束其他程序。
- 默认超时 45 秒，可指定 `--timeout 90`。请求在一个实例内串行处理。超时后先查询状态，已开始的命令可能仍在执行。
- 成功时退出码为 0，标准输出为 `{"ok":true,"result":...}`。失败时退出码非零，并返回 `ok:false`、`type` 与 `error`。指定 `--pretty` 可缩进输出。`--args -` 从标准输入读取 JSON 对象，`--args @file.json` 从文件读取。JSON 参数名用小驼峰，例如 `--input-low` 写成 `inputLow`。
- 普通启动的 Player 和 Unity 编辑器不启用控制接口。`app start` 启动的实例只在 IPv4 回环地址使用临时端口，每个实例都有独立的随机会话密钥。实例记录与日志位于当前用户的 `~/.nijirank/cli/<实例名>/`。不要分享会话文件。命令允许本机读取模型和写入截图，房间成员无法通过房间协议执行这些命令。

## 操作范围

| 功能 | 命令 |
| --- | --- |
| [模型与图层](CliModels.md) | `model list / library / load / reload / get / select / set / fit / move / remove / clear` |
| [轴、映射与动画](CliModels.md) | `param list / sources / get / set / auto / map / reset`、`physics get / set / reset / step`、`animation list / set` |
| [面捕与模拟输入](CliTracking.md) | `tracking devices / start / status / channels / calibrate / inject / stop` |
| [局域网联动](CliTracking.md) | `room host / join / share / wait / status / leave` |
| 舞台 | `stage get / set / snapshot` |

舞台选项可组合使用。颜色和媒体一次只选一项，尺寸需同时指定宽高。以调用命令的目录为基准解析相对路径。

```powershell
nijirank -i rig stage set --color 334466 --alpha 0 --ui false --fps 60 --vsync false
nijirank -i rig stage set --width 1280 --height 720 --language ja-JP
nijirank -i rig stage set --media "$PWD/backdrop.png" --alpha 1
nijirank -i rig stage get
nijirank -i rig stage snapshot --path "$PWD/stage.png" --frames 2 --overwrite
```

`--fullscreen` 切换全屏，`--language` 支持 `zh-CN`、`en-US`、`ja-JP`、`ko-KR`、`zh-TW`。背景 Alpha 范围为 0 到 1，低于 1 时启用独立推流。macOS 和 Linux 使用 `stage get --include-url` 获取本机浏览器源地址。截图默认导出不含操作面板的本地舞台，`--transparent` 只绘制可见角色，排除背景和静态图片层，不改变推流状态。默认不覆盖现有截图。

## 批量测模

将下列 JSON 保存为 `pose.json`，加载模型后执行 `nijirank -i rig batch --file pose.json`。也可用 `--file -` 从标准输入读取。每次最多 512 步、1 MiB，顺序执行，遇错停止并报告步骤编号，之前已完成的步骤保留。多轴同帧设置使用单次 `param.set` 的 `values`。

```json
[
  {"command":"animation.set","args":{"playing":false,"time":0}},
  {"command":"physics.set","args":{"enabled":true,"paused":true}},
  {"command":"param.set","args":{"values":{"HeadYaw":-0.6,"MouthOpen":0.4}}},
  {"command":"physics.reset"},
  {"command":"stage.snapshot","args":{"path":"left.png","transparent":true}},
  {"command":"param.set","args":{"name":"HeadYaw","value":0.6}},
  {"command":"physics.step","args":{"seconds":0.0166667}},
  {"command":"stage.snapshot","args":{"path":"right.png","transparent":true}},
  {"command":"param.reset","args":{"all":true}}
]
```
