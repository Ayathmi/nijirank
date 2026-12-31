# Nijirank 桌面基础设施

源码位于 `Assets/Nijirank/Scripts`。从 `Assets/Nijirank/Scenes/Bootstrap.unity` 进入运行模式，`NijirankHost` 会创建根容器、全屏 UGUI Canvas、输入模块和补间时钟，并打开实时舞台。已有 EventSystem 时沿用现有实例。其它场景可显式放置一个宿主。

## 舞台

1. 按 Ctrl+O 打开 INP、INX、PNG 或 JPEG。Windows x64 窗口也可一次拖入一个文件。独立客户端可在命令行接收文件路径。模型保留对原文件的引用，移动文件后需要重新打开。
2. 左键选择，拖动定位，滚轮以指针为中心缩放，Home 复位取景。按住 Ctrl 把一个图层拖到另一个图层上，可以让前者跟随后者移动和缩放。拖到空白处松开 Ctrl 组合拖动即可分离。右键打开图层列表，可调整顺序、隐藏、翻转和移除。Delete 只会从舞台移除选中项。
3. 在「模型参数」中点击参数名，选择面捕通道，设置两组端点。输入以线性方式映射到输出，越界时固定到端点。可使用反向、阻尼，或恢复模型默认绑定。拖动参数滑条或点击数值输入会手动接管，选择「恢复自动」可交回面捕。物理轴只读。自定义映射只保存输入源和数值设置。模型文件内的原始绑定仍由播放器读取。
4. 「舞台背景」支持 HSV、RGB、HEX 和 Alpha。色板左侧的竖条控制透明度，右侧控制色相。在「自定义」中保存当前颜色及 Alpha，或添加图片、视频引用。媒体按原比例居中铺满，视频循环播放。选择纯色会停止媒体。删除条目不会删除源文件。视频格式由当前平台的 Unity 解码器决定。
5. 「显示设置」可分别调整每个角色的亮度、透明度，设置窗口大小、帧率和垂直同步，F11 切换全屏显示。装载路径、构图、映射、背景、收藏与语言保存在本机 PlayerPrefs 的 `Nijirank.Stage.v1`，不写回模型。编辑器和独立客户端分别保存。
6. 「并行演出」中由一位主持人创建房间。成员逐个选择要共享的本地角色，模型和后续动作经 TLS 1.3 传输。其他成员的模型只在内存中使用。仅在可信局域网中分享有授权的模型。详见[房间使用说明](Room.md)。
7. 「音频源」支持 WAV、MP3、OGG 和视频背景第一条音轨。可单独分配 Music 或 SFX、调节音量及静音。详见[音频与 Unity Audio](Audio.md)。

全部面板从工具栏旁浮出。常规窗口使用左侧栏，窄窗口和低高度窗口使用顶部横栏。面板打开时可以拖动和缩放舞台，重复点击工具栏入口或点击关闭按钮即可收起。根 Canvas、舞台、控制层、面板内容和滚动视口逐层伸展，模型按原始宽高比缩放。

## 直播画面

「舞台背景」中的 Alpha 控制独立输出的背景。设为 0 只输出可见的 INP / INX 角色，设在 0 和 1 之间按比例保留舞台颜色、图片或视频。额外作为图层载入的参考图和工具面板只在本机显示。Alpha 调回 1 时停止独立输出。直播时，Windows 游戏捕获会随之恢复完整窗口，请注意隐私。也可传入启动参数 `-nijirank-background-alpha 0`。

- Windows x64 使用 [OBS 游戏捕获](https://obsproject.com/kb/game-capture-source) 指定 `nijirank.exe`，勾选「允许透明」，关闭「预乘 Alpha」和「捕获光标」。本地预览使用异步读回，可能比 GPU 输出延迟数帧。普通窗口捕获或显示器采集会包含界面。
- Linux、macOS 和 Unity 编辑器使用[本机 OBS 浏览器源](BrowserOutput.md)。Alpha 小于 1 时点击「复制 OBS 浏览器源地址」并粘贴到同机的 OBS。OBS 另行采集应用声音。

所有快捷键都需要窗口焦点。输入框编辑期间暂停舞台快捷键。双击舞台或 F10 切换本地控件，Esc 恢复界面并收起面板，F11 切换独立窗口的全屏模式。

## iPad 面捕

1. 在同一局域网内，打开 iPad 上的 VTube Studio，允许本地网络访问，开启设置第一页底部的 **3rd Party PC Clients**，保持应用前台追踪。
2. 在「面部追踪」中选择 VTube Studio，填入 App 的局域网 IPv4 或 IPv6 地址和端口。App 端口默认 21412，本机接收端口默认 11125。点击「连接」。首个有效回包到达后保存地址与端口，下次启动仍需手动连接。
3. 正视屏幕并点击「校准」以当前位置、旋转作为零点。表情和眼球不受影响。诊断线框随追踪更新，「表情通道」列出全部 52 项、姿态、眼球、位置和快捷键。断开时立即释放本机端口。没有对外控制接口或插件服务器。

采用 [DenchiSoft 的 VTube Studio iOS UDP 协议](https://github.com/DenchiSoft/VTubeStudioBlendshapeUDPReceiverTest)。每秒发送一条有效期 5 秒的请求，按设备 IP 过滤回包并按时间戳选择最新帧。首次等待超过 4 秒提示未收到数据，追踪中断 1.2 秒清空姿态。连接保持期间继续请求。收到 FaceFound 为 false 的有效帧时立即归零，同时保留时间戳和快捷键。

宿主以执行顺序 -9000 在 Update 中更新 `NijirankHost.Current.Tracking.Frame`。使用者在后续 Update 或 LateUpdate 同步读取该复用对象。`RotationDegrees` 的 X、Y、Z 依次是 yaw、pitch、roll，`Rotation` 为 Unity 四元数。位置和旋转可由会话校准。

## 本机面捕

使用 [Google MediaPipe 本机摄像头面捕](Camera.md) 可替代 iPad 输入。支持 Windows x64、Linux x64 和 Apple Silicon Mac。吐舌仍需 iPad。

## 模型与界面

界面交互参照 NijiExpose，配色、按钮与通用位图参照 Cubisc Studio 0.6.0。位图位于 `Assets/Nijirank/Arts/Resources/NijirankUI`。运行时无需访问 Cubisc。

渲染以 Ayako 导出的模型为目标，支持 PNG/JPEG 图集、网格变形、遮罩、参数绑定、SimplePhysics 和关键帧通道。特殊节点、任意扩展、其它纹理编码和全部混合模式尚未覆盖。模型不会作为脚本执行。

## 程序集和边界

| 程序集 | 工作范围 |
| --- | --- |
| Nijirank.Foundation | 纯 C# 容器 ServiceScope。显式工厂，支持单例、按作用域缓存和瞬态创建 |
| Nijirank.Tweening | 可独立驱动的补间时钟、结构体句柄和 UniTask 等待 |
| Nijirank.UI | IUIView → UIViewBase → UIView、MVC 绑定、页面栈和路由 |
| Nijirank.Tracking | IFaceSource、VtsFaceSource、CameraFaceSource 和可复用的 FaceFrame |
| Nijirank.Rendering | INP 容器解析、表达式、关键帧、物理、网格与 GPU 合成 |
| Nijirank.Features | 面捕与校准、舞台 MVC、图层和参数设置、文件浏览与窗口控制 |
| Nijirank.Host | Bootstrap 入口和根服务装配 |
| Nijirank.Build.Editor | 桌面构建校验和 HybridCLR 开关，仅编辑器 |
| Nijirank.Tests.Editor、Nijirank.Tests.PlayMode | 测试程序集，常规 Player 构建不包含 |

每帧只读取一次本机面捕数据。本地角色各自计算映射、动画和物理。房间中的远端角色用已求值的参数驱动网格，合成时应用当前设备的显示设置。

### 是否使用 Entities

桌面宿主采用常规 C# 对象和 UGUI，不依赖 `com.unity.feature.ecs`。角色具有大量网格顶点时，仍可以用连续数组存储权重、变形数据及动力学状态。先测量主线程的耗时和数据传输开销，再在耗时的批处理步骤中引入 Jobs、Burst 或 GPU 计算。需要同时管理大量独立角色、频繁创建或销毁同类对象，且性能分析确认对象更新成为瓶颈时，再评估使用 Entities 管理这些数据。保留 UI 与追踪协议的边界，使渲染实现可以单独替换。

## 页面和控制器

在预制体根节点添加派生自 `UIView` 的组件。可用 `TrackingStatusView` 作为首个示例，给它绑定 UGUI Text 和 Button。根节点使用 RectTransform 和 CanvasGroup。下面的调用代码放在能引用 Host 和 Features 的调用端，业务内部可直接注入 UIStack。

```csharp
using System.Threading;
using Cysharp.Threading.Tasks;
using Nijirank.Features.Tracking;
using Nijirank.Host;

public static class StatusExample
{
    public static async UniTask ShowAsync(TrackingStatusView prefab, CancellationToken token)
    {
        var host = NijirankHost.Current;
        var model = new TrackingStatusModel();
        var route = TrackingStatusController.Route(prefab, model);
        var page = await host.Views.PushAsync(route, token);
        model.Tracked = true; // 实际接入时在主线程按追踪状态更新
        // 也可以通过关闭按钮发出 RequestClose，或由调用端 await host.Views.PopAsync(token)
    }
}
```

- IUIView 暴露状态、可交互性、Rect 和 Lifetime。UIViewBase 管理挂载、生命周期、交互和层级顺序。UIView 提供不受 timeScale 影响的默认淡入淡出。页面可以覆盖 OnPrepareAsync、OnEnterAsync、OnExitAsync 和 OnClosed。
- 每次 Push 都会创建一个子容器。路由注册模型和 IUIController，构造器显式接收依赖。使用控制器的 OnBindAsync、Render 和 OnUnbind 绑定及清理事件。将需要页面服务的初始化放在 OnPrepareAsync 或 OnBindAsync。预制体实例化时 Awake 和 OnEnable 可能早于服务注入。
- 新页面加载时立即阻止旧页面输入。入栈失败或取消后恢复旧页面，退场取消后恢复当前页面。导航在主线程按顺序 await，过渡期间检查 IsBusy 避免重入。关闭时先取消 Lifetime，再按逆序释放作用域拥有的对象。RegisterInstance 默认借用实例，移交所有权时显式传入 owned 为 true。
- 自定义 UIRoute 可以异步加载预制体。每次返回新视图，在 release 回调中销毁实例并归还资源句柄。工厂返回前失败时由工厂清理已经分配的资源。模型变更通知同步执行，网络回调应先切换到主线程。

## 补间

```csharp
var tweens = NijirankHost.Current.Tweens;
var fade = tweens.Fade(group, 1f, .18f).SetEase(Ease.OutCubic);
var slide = tweens.Anchor(rect, Vector2.zero, .22f).SetEase(Ease.OutBack);
await UniTask.WhenAll(fade.ToUniTask(token), slide.ToUniTask(token));
await tweens.Scale(rect, Vector3.one * 1.04f, .1f, unscaled: true)
    .SetDelay(.05f).SetLoops(2, yoyo: true).ToUniTask(token);
```

- 宿主启动时预热 256 个槽位，每帧驱动一次 Tick。独立使用时可自行指定容量并调用 Warmup。容量耗尽会抛出异常，避免运行时扩容。UI 默认使用未缩放时间，Transform 和 Value 默认使用缩放时间。
- 每个运行中的句柄只挂接一个等待者，并消费一次。可直接 await 句柄或调用 ToUniTask 传入取消令牌。并行等待时先挂接全部等待者。支持 Pause、Resume、Kill、Complete 和 OnComplete。取消令牌在下一次 Tick 检查，暂停时也检查。显式 Kill、目标销毁和时钟释放都会取消等待。
- SetLoops 的次数包含第一轮，-1 为无限循环。零时长任务在首个达到延迟的 Tick 完成。已有动画不会因同一目标开始另一个动画而自动停止，需要替换时保存并终止旧句柄。
- 数值补间支持 float 和 Vector3。重复调用时缓存 setter 和回调委托。无分配目标涵盖预热后、池容量内的正常补间路径。首次初始化、捕获变量的闭包、等待池不足、异常取消、UGUI 布局重建、页面实例化和外层异步组合均需分别评估。

## 桌面构建

运行菜单 `Nijirank/Build/Validate Desktop Profiles`，可在不切换目标的情况下校验三份 Profile。WindowsMain 仅允许 x64，WindowsMain 和 LinuxMain 使用 IL2CPP。macOSMain 使用 CoreCLR 并要求设置应用标识符。各平台保留独立的 Player Settings。

全局 Standalone 与三份 Profile 的 Managed Stripping Level 统一使用 `Minimal`。这会保留用户编写的代码，仍允许 Unity 裁剪引擎和 .NET 类库中的未用代码。独立的 Strip Engine Code 设置保持原样。详情见 [Unity 6.7 托管代码裁剪说明](https://docs.unity3d.com/6000.7/Documentation/Manual/managed-code-stripping-configure.html)。

macOS 构建开始时暂时关闭 HybridCLR 集成，让它跳过 IL2CPP 后端强制设置和热更新 DLL 剔除。所有运行时程序集走主包路径，CoreCLR 执行托管代码。完成后恢复开关和原有进程环境变量，取消或失败时提供编辑器空闲恢复。该策略不写入热更新清单。Unity 的常规裁剪仍可移除无引用的代码。`Runtime/link.xml` 只保留 IFaceSource、FaceFrame、FaceChannel 和 IAvatarRenderer 四种接入类型，避免没有具体实现时追踪与渲染程序集被整体裁掉。

当前未指定热更新 DLL。若未来在 Windows 或 Linux 启用热更新，先实现业务程序集加载及元数据补充，再调整 HybridCLR 列表，并为相应 IL2CPP 目标重新生成。调用 HybridCLR 运行时 API 的代码应受 `ENABLE_IL2CPP` 约束。不要在 macOS CoreCLR 目标运行 HybridCLR Generate All。

## 回归测试

在 Unity Test Runner 中分别选择 Nijirank.Tests.Editor 和 Nijirank.Tests.PlayMode。也可在 nijirank 项目根目录执行以下命令。多个编辑器同时运行时，用路径、进程和端口定位实例。

```powershell
$root = (Resolve-Path -LiteralPath .).Path
if ((Split-Path $root -Leaf) -ne 'nijirank') { throw 'Wrong project' }
$all = (unity status --project-path $root --json | ConvertFrom-Json).data.instances
$match = @($all | Where-Object { $_.projectPath -eq $root -and $_.role -eq 'main' -and $_.state -eq 'ready' })
if ($match.Count -ne 1) { throw 'Expected one ready nijirank Editor' }
$target = @('--project-path', $root, '--pid', [string]$match[0].pid, '--port', [string]$match[0].port)
unity command @target test run --mode editor --filter Nijirank.Tests.Editor --filter-type Assembly --json
unity command @target test run --mode playmode --filter Nijirank.Tests.PlayMode --filter-type Assembly --async-tests --json
# 将上一步返回的操作 ID 赋给 $operationId 后查询
unity command @target test status --id $operationId --json
```

以最终报告中的用例数、失败数和完成状态判定结果。PlayMode 用例会临时暂停游戏时间并在清理时恢复。GC 测试按当前线程的 GC.GetAllocatedBytesForCurrentThread 计数，先预热 32 轮再测 1,000 轮。
