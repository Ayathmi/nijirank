<h1 align="center">
  <img src="Docs/images/nijirank.svg" alt="Nijirank · VTuber Tracking &amp; Streaming" width="100%">
</h1>

Nijirank 是一款用于 VTuber 直播和录制的桌面应用。它能加载 Inochi2D 的 `.inp` 和 `.inx` 模型，使用本机摄像头或 iPad 驱动角色，并将独立的透明画面送入 OBS。多人联动时，每位成员都可以在自己的电脑上安排同一组角色的构图。

> [!IMPORTANT]
> **Wwise 在 Audiokinetic 非商业授权（Non-Commercial License）范围内免费使用。**
> 开发或分发含 Wwise 的版本时，请确认已取得适用于该项目和目标平台的有效授权。Nijirank 原创代码采用 [MIT 许可证](LICENSE)，该许可不涵盖 Wwise。涉及商业用途时，请先向 Audiokinetic 确认适用的授权。详见[许可与第三方组件](#许可与第三方组件)。

## 快速开始

1. **载入角色。** 启动客户端，按 `Ctrl+O` 选择自己的 `.inp` 或 `.inx` 文件。Windows 也可以直接把模型拖入窗口。PNG 和 JPEG 可作为静态图层使用。
2. **连接面捕。** 打开「面部追踪」，选择下方任一输入源。正视镜头，保持自然表情，点击「校准」。
3. **调整构图。** 左键拖动角色，滚轮以指针为中心缩放，按 `Home` 复位。右键打开图层列表，在「显示设置」中分别调整每个角色的亮度和透明度。
4. **配置输出。** 在「舞台背景」选择颜色、图片或循环视频。将 Alpha 设为 `0`，再按下表配置 OBS，即可只捕获角色。本地窗口仍显示背景和操作面板。

### 面捕输入

| 输入源 | 连接方式 |
| --- | --- |
| 本机摄像头 | 选择设备，点击「启动摄像头」。Google MediaPipe 在本机处理画面，无需安装 Python。设备要求与统计信息说明见[摄像头文档](Docs/Camera.md)。 |
| iPad 上的 VTube Studio | 两台设备连接同一局域网，在 iPad 开启 **3rd Party PC Clients** 并保持前台追踪。在 Nijirank 填写 iPad 的 IPv4 地址和端口，点击「连接」。需要吐舌追踪时请选择此方式。 |

### OBS 透明输出

| 平台 | OBS 来源 | 配置 |
| --- | --- | --- |
| Windows x64 | 游戏捕获 | 指定 `nijirank.exe`，勾选「允许透明」，关闭「预乘 Alpha」和「捕获光标」。 |
| Linux x86-64 | 浏览器源 | 在「舞台背景」复制 OBS 浏览器源地址，粘贴到同一台电脑的 OBS。需要带浏览器源的 OBS 发行版。 |
| macOS Apple Silicon | 浏览器源 | 使用与 Linux 相同的步骤。本机摄像头需要 macOS 15 或更高版本。 |

Alpha 介于 `0` 和 `1` 之间时，输出会保留半透明背景。**调回 `1` 会停止独立输出，Windows 游戏捕获将重新显示完整窗口和操作面板。** 直播时请先检查 OBS 预览。Linux 和 macOS 的[浏览器源](Docs/BrowserOutput.md)仅供本机访问。

在「音频源」中添加 WAV、MP3 或 OGG Vorbis 文件，也可以选择视频背景的第一条音轨。每个音源都能单独设置音量、静音和 Music / SFX 总线。背景 Alpha 只影响画面，OBS 需另行采集应用音频或桌面音频。详见[音频设置](Docs/Audio.md)。

## 调整角色动作

在「模型参数」中点击参数名，选择面捕输入通道，填写输入和输出的两个端点。Nijirank 在端点之间做线性映射。输入超出范围时，输出保持在对应端点。

例如，将 `JawOpen` 的输入设为 `0.2 → 0.8`，输出设为 `0 → 1`。嘴部开合值低于 `0.2` 时角色闭嘴，达到 `0.5` 时张开一半，达到 `0.8` 时完全张开。

可按需设置反向和阻尼。直接拖动参数滑条会手动接管该参数，点击「恢复自动」交回面捕。选择「模型默认」可重新使用模型自带的绑定。设置保存在本机，不会改写模型文件。

## 局域网并行演出

一名成员选中本地角色，在「并行演出」中创建房间。其他成员选中各自的角色，填写主持人的 IPv4 地址、端口和六位房间码即可加入。默认使用 TCP `38507`，每个房间最多 8 人，单个模型最大 96 MiB。

> [!WARNING]
> 加入房间会向所有成员发送所选角色的**完整模型文件**。传输未加密，请只在可信局域网中使用，并确认自己有权分享该模型。

模型传输完成后只同步动作。各端独立控制背景、音频、角色位置、缩放、亮度和透明度。客户端仅在内存中缓存远端模型，成员离开或检测到断线时清除对应缓存。主持人离开后房间解散。详见[并行演出说明](Docs/Room.md)。

## 从源码构建

使用已构建的客户端可以跳过本节。

1. 安装 Git LFS，在仓库根目录执行 `git lfs install` 和 `git lfs pull`，确保原生插件已下载。
2. 使用 [Unity 6000.7.0f1](ProjectSettings/ProjectVersion.txt) 打开项目，安装目标平台的构建支持，等待 Package Manager 还原依赖。
3. 使用 Wwise Authoring **2026.1.5 Build 9357** 打开 [Wwise 工程](nijirank_WwiseProject/nijirank_WwiseProject.wproj)，按[音频构建说明](Docs/Audio.md#重新生成-soundbank)生成目标平台的 `Init.bnk` 和 `NijirankAudio.bnk`。Git 已忽略生成的 SoundBank。
4. 打开 [Bootstrap 场景](Assets/Nijirank/Scenes/Bootstrap.unity) 进入播放模式。需要生成客户端时，在 Build Profiles 中选择目标配置。

| 构建配置 | 架构 | 脚本后端 |
| --- | --- | --- |
| `WindowsMain` | x64 | IL2CPP |
| `LinuxMain` | x86-64 | IL2CPP |
| `macOSMain` | ARM64 | CoreCLR |

首次构建 Windows 或 Linux 时，检查 HybridCLR Installer 中的本地工具链，并为对应目标执行 Generate All。macOS 构建会自动停用 HybridCLR 集成，无需执行 Generate All。更多工程结构和构建细节见[开发文档](Docs/Infrastructure.md)。

## 许可与第三方组件

Nijirank 的原创代码采用 [MIT 许可证](LICENSE)。使用、修改或分发这些代码时，请保留版权声明和许可全文。第三方代码、二进制库、模型和素材分别遵循各自的授权。

- **Audiokinetic Wwise** 是专有音频中间件。符合条件的项目取得非商业授权后，可在授权范围内免费使用 Wwise。该授权不涵盖商业制作或商业外包，也不允许单独分发 Wwise 技术。请查看 [Wwise Unity 集成许可声明](Assets/Wwise/API/LICENSE.md) 和 Wwise 安装目录下的 `EULAs/Eula.txt` 第 2.2(e) 节。项目注册与授权申请请通过 [Audiokinetic](https://www.audiokinetic.com/register-project/) 办理。
- **Google MediaPipe** 随附[许可证](Assets/StreamingAssets/MediaPipe/LICENSE.txt)和[第三方声明](Assets/StreamingAssets/MediaPipe/NOTICE.txt)。
- **NLayer 和 NVorbis** 的版权及许可全文见[音频解码器许可](Assets/StreamingAssets/AudioLicenses.txt)。
- **Unity** 的使用与分发受 [Unity 服务条款](https://unity.com/legal/terms-of-service)约束。
