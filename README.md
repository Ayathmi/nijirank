<h1 align="center">
  <img src="Docs/images/nijirank.svg" alt="Nijirank · VTuber Tracking &amp; Streaming" width="100%">
</h1>

Nijirank 是一款用于 VTuber 直播与录制的桌面应用。使用本机摄像头或装有 VTube Studio 的 iPad 驱动 Inochi2D 角色，将透明画面送入 OBS，或邀请局域网中的其他表演者同台。支持简体中文、繁體中文、英语、日本語和韩语。

## 第一次使用

1. 点击「打开模型」或按 `Ctrl+O`，选择 `.inp` 或 `.inx` 文件。PNG 和 JPEG 也可以作为静态图层加入舞台。Windows 支持直接拖入文件。
2. 打开「面部追踪」，选择输入源。看到追踪框响应后，正视镜头、放松表情，点击「校准」。换座位或调整镜头后可以再次校准。
3. 左键拖动角色，滚轮缩放。按住 `Ctrl` 将一个图层拖到另一个上面，可以让它跟随移动和缩放。按 `Home` 让所选角色重新适应窗口。
4. 在「舞台背景」选择颜色，或点「自定义」里的 `+` 保存颜色、导入图片或循环视频。右键点击自定义色块或媒体图标可移除引用。
5. 在「显示设置」调整各角色的亮度与透明度，输入宽和高并点击「确定」可设置窗口大小。按 `F11` 切换全屏，按 `F10` 或双击舞台隐藏、显示菜单。

Windows 和 macOS 使用系统文件选择器，Linux 使用应用内文件导航。右键点击舞台打开「模型与图层」，展开单个图层右侧的箭头即可排序、翻转、解除跟随或移除。在「模型库」里可以重新打开用过的本地模型。模型库只保存路径，删除记录不会删除源文件。文件搬移后请重新打开。

## 系统搜索

在「显示设置 → 系统搜索」查看当前入口的目标路径。点击「注册」将目标切换到当前安装位置。任何版本都能点击「撤销」移除该用户共享的入口。移动或更换安装目录后请重新注册。

| 平台 | 注册内容 |
| --- | --- |
| Windows | 当前用户的 [App Paths](https://learn.microsoft.com/en-us/windows/win32/shell/app-registration) 和开始菜单 `Nijirank.lnk`，均指向当前 Player。 |
| macOS | 用户应用程序目录中的 Finder 别名 `~/Applications/Nijirank`，指向原位置的应用包。 |
| Linux | 用户应用菜单中的 `com.ayathmi.nijirank.desktop` 和 `~/.local/bin/nijirank`。用 `nijirank launch` 启动普通窗口。 |

搜索工具的结果取决于其索引范围和刷新时间。[Everything](https://www.voidtools.com/support/everything/) 也可能列出磁盘上其他版本的可执行文件。

## 面部追踪与参数

| 输入源 | 设置 |
| --- | --- |
| 本机摄像头 | 选择设备，展开设备旁的箭头选择分辨率、帧率与编码格式，然后启动。可选组合取决于设备和平台驱动。 |
| VTube Studio | 在 iPad 上开启 **3rd Party PC Clients** 并保持前台追踪。两台设备接入同一局域网，在 Nijirank 输入 App 的 IPv4 或 IPv6 地址及端口，点击连接。链路本地地址可写为 `fe80::1234%12`，其中 `12` 是电脑的网卡索引。App 和局域网均需支持 IPv6。 |

本机追踪使用 Google MediaPipe，画面在设备上处理。Google 会收集性能与使用统计信息。该方案不提供吐舌通道，需要吐舌追踪时请选择 VTube Studio。参见[摄像头设置](Docs/Camera.md)和[随附说明](Assets/StreamingAssets/MediaPipe/NOTICE.txt)。

打开「模型参数」，点击参数名选择面捕来源、设置输入与输出端点。假设将 `JawOpen` 的输入设为 `0.2 → 0.8`、输出设为 `0 → 1`，那么输入 `0.5` 时输出为 `0.5`，超出范围时保持在最近的端点。还可以设置反向与阻尼。

拖动滑条或点击数值直接输入，可以手动控制参数。「恢复自动」将当前参数交还给追踪输入。「恢复默认映射」会重置整个模型的手动接管、输入源、方向、映射范围和阻尼。调整保存在本机，原始模型文件保持不变。

## 录制和直播

把「舞台背景」色板左侧的 Alpha 竖条拖到底部，或点击 HEX 旁的数值输入 `0`，输出只保留角色，本地仍能看见背景和菜单。介于 `0` 和 `1` 时会输出半透明背景。**调回 `1` 会停止独立输出，Windows 游戏捕获将重新显示完整窗口。** 开播前请检查 OBS 预览。

| 平台 | OBS 来源 | 设置 |
| --- | --- | --- |
| Windows x64 | 游戏捕获 | 指定 `nijirank.exe`，勾选「允许透明」，关闭「预乘 Alpha」和「捕获光标」。 |
| Linux x86-64、macOS Apple Silicon | 浏览器源 | 在「舞台背景」复制浏览器源地址，粘贴到同一台电脑上的 OBS。浏览器源需支持 WebCodecs 和 VP9 解码。详见[浏览器源说明](Docs/BrowserOutput.md)。 |

### 音频

通过「添加音频」导入 WAV、MP3 或 OGG Vorbis。视频背景的第一条音轨也会出现在音频源列表。每个音源可单独调整音量、静音、选择 Music 或 SFX 分组。Unity Audio 将音源音量与分组音量相乘。背景 Alpha 只影响画面，录制时在 OBS 中单独采集应用或桌面音频。详见[音频设置](Docs/Audio.md)。

## 局域网并行演出

1. 主持人打开「并行演出」，选择「主持」并创建房间。将可用的 IPv4 地址、端口及房间码私下发给参与者。默认端口为 TCP `38507`。
2. 其他成员选择「加入」，填写上述信息。每位成员都可以在「共享角色」逐个打开或关闭本地模型的共享开关。默认不共享。
3. 模型传输完成后同步角色动作。各端分别设置背景、音频、角色位置、缩放、亮度和透明度。远端模型只缓存在内存，取消共享、离房或检测到断线后清除。

> [!IMPORTANT]
> 请只在可信局域网中进行联动。共享会将完整模型发送给房间成员，请确认有权分享，并避免在直播中展示房间码。

新版本通过 [TLS 1.3](https://www.rfc-editor.org/rfc/rfc9846.html) 加密主持人与各成员之间的连接，使用随机生成的 128 位房间密钥和临时密钥交换，遵循 [RFC 9257](https://www.rfc-editor.org/rfc/rfc9257.html) 的建议。房间码是入房凭证，持码者可以加入。加密无法阻止接收方另行保存模型。旧版明文房间不兼容。每间房最多 8 个实例，每人最多共享 8 个角色，单个模型上限为 96 MiB，每人合计上限为 256 MiB。详见[并行演出说明](Docs/Room.md)。

## 用 CLI 测试模型

使用 [Nijirank CLI](Docs/Cli.md) 启动独立的测试实例，可以从 Nijigenerate 反复导出、重载模型，批量调整参数、单步推进物理并保存透明 PNG。也可以在本机启动两个实例，验证房间共享与动作同步。普通启动不启用 CLI。详见[模型与动画测试](Docs/CliModels.md)及[面捕与联动测试](Docs/CliTracking.md)。

## 从源码构建

1. 安装 Git LFS，在仓库根目录执行 `git lfs install` 和 `git lfs pull`，下载原生插件与资源。
2. 用 [Unity 6000.7.0f1](ProjectSettings/ProjectVersion.txt) 打开项目，安装目标平台构建支持并等待依赖还原。
3. 打开 [Bootstrap 场景](Assets/Nijirank/Scenes/Bootstrap.unity) 进入播放模式。确认 Project Settings 中的 **Disable Unity Audio** 未勾选。
4. 在 Build Profiles 选择目标配置。首次构建 Windows 或 Linux 时，检查 HybridCLR Installer 的本地工具链并为目标执行 Generate All。macOS 构建会停用 HybridCLR 集成。详见[工程说明](Docs/Infrastructure.md)。

| 配置 | 架构 | 脚本后端 |
| --- | --- | --- |
| `WindowsMain` | x64 | IL2CPP |
| `LinuxMain` | x86-64 | IL2CPP |
| `macOSMain` | ARM64 | CoreCLR |

构建后，Player 旁的 `cli` 目录包含命令行脚本和使用说明。脚本使用 Python 3.9 及以上版本的标准库。

界面文本使用 Unity 6.7 内置的 Unity Localization。在 Unity 中编辑 [Nijirank 资源表](Assets/Nijirank/Settings/Localizations/Nijirank/Nijirank.asset)，为同一键维护五种语言的译文。[Localization Settings](Assets/Nijirank/Settings/Localizations/Localization%20Settings.asset) 管理可用语言及预加载。模型参数名、文件名和 CLI 字段名不随显示语言改变。

第三方程序集和原生插件统一放在 [Assets/Plugins](Assets/Plugins) 下。

## 许可与第三方组件

Nijirank 原创代码使用 [MIT 许可证](LICENSE)。模型、媒体素材及第三方组件按各自许可使用。

- Google MediaPipe 的[许可证](Assets/StreamingAssets/MediaPipe/LICENSE.txt)和[第三方声明](Assets/StreamingAssets/MediaPipe/NOTICE.txt)随项目提供。
- Bouncy Castle C# 用于房间连接，见[许可说明](Assets/Plugins/BouncyCastle/LICENSE.md)。
- libvpx 用于浏览器源的 VP9 编码，见[构建说明](Native/BrowserCodec/README.md)和[许可文件](Assets/StreamingAssets/LibVPX)。
- Unity 的使用和分发遵循 [Unity 服务条款](https://unity.com/legal/terms-of-service)。
