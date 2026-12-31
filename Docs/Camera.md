# 本机摄像头面捕

在「面部追踪」中选择「本机摄像头」，点击设备名选择摄像头，点击旁边的箭头查看「分辨率」「帧率」「编码格式」。先选分辨率，再选帧率，最后选编码。每一步都会筛选当前设备可用的组合。只有一种格式的设备会只显示这一项。点击「启动摄像头」开始追踪。首次使用时请允许访问相机。

没有手动选择时，自动采用接近 1280 × 720、30 FPS 的设备模式。应用在收到第一帧后记住手动选择的设备和模式。设备断开或不再提供该模式时，请重新选择。启动应用时不会自动打开摄像头。

正对镜头，保持放松的表情，再点击「校准」。切换至 VTube Studio 或点击「停止摄像头」会关闭相机，并释放推理实例。摄像头画面在本机处理。按 [Google 的 MediaPipe Tasks 隐私说明](https://pypi.org/project/mediapipe/1.5.0/)，Google 会接收性能和使用统计，不会收到作为输入的画面。随包附带的 `StreamingAssets/MediaPipe/NOTICE.txt` 包含完整说明。

## 系统与依赖

| 平台 | 运行要求 | 随包原生库 |
| --- | --- | --- |
| Windows | x64，需 Media Foundation | `mediapipe.dll`、`nijirank_camera.dll` |
| Linux | x86-64、glibc 2.35+、libEGL.so.1、libGLESv2.so.2，当前账户可访问 V4L2 设备。MJPEG 模式需要 `libturbojpeg.so.0` | `libmediapipe.so`、`libnijirank_camera.so` |
| macOS | Apple Silicon、macOS 15+，需允许相机访问 | `libmediapipe.dylib`、`libnijirank_camera.dylib` |

macOSMain 面向 ARM64。Google 的 macOS 包文件名标注 11.0，但实际动态库中 `LC_BUILD_VERSION` 的最低系统版本为 15.0。Intel Mac 没有随附该版原生库。

[原生采集插件](../Native/Camera/) 使用 [Media Foundation](https://learn.microsoft.com/windows/win32/medfound/how-to-set-the-video-capture-format)、[V4L2](https://docs.kernel.org/userspace-api/media/v4l/vidioc-enum-frameintervals.html) 和 [AVFoundation](https://developer.apple.com/documentation/avfoundation/avcapturedevice/activeformat) 枚举并设置相机模式。菜单显示驱动报告且采集端可以解码的组合。支持连续范围的设备会显示范围端点或部分常用值。设备的编码格式只用于采集。Google [Face Landmarker](https://ai.google.dev/edge/mediapipe/solutions/vision/face_landmarker) 在独立 CPU 线程上按视频模式处理一张脸。主线程读取最近一次推理结果，预览中的 FPS 是实际处理速率，可能低于摄像头设置值。

## 参数

- 52 个分类中的 `_neutral` 代表中性表情，另外 51 项按名称映射到对应表情通道。该模型没有 `TongueOut`，需要吐舌动作时可选用 iPad 的 VTube Studio 输入。
- 和 VTube Studio 输入共用同一套校准。首次识别时保留原始头部姿态。「校准」将当前旋转和位置设为零点，再次校准会替换零点。「重置校准」恢复原始姿态。角度单位为度，位置是模型估计的米数。
- 眼球 X、Y 分别由水平与垂直方向的 EyeLook 权重相减得到，范围为 −1 至 1。

## 依赖来源

原生库来自 [Google 发布的 MediaPipe 1.5.0](https://pypi.org/project/mediapipe/1.5.0/#files)。已按 PyPI 的 SHA-256 校验各平台包。从三个 wheel 的 `mediapipe/tasks/c` 目录取出对应的原生库，Windows 的 `libmediapipe.dll` 重命名为 `mediapipe.dll`，以适配 Unity 的跨平台动态库命名。该 CPU 推理路径无需安装 Python、NijiExpose 或额外的 GPU 编译器。升级时应同时核对 [C 结构体布局](https://github.com/google-ai-edge/mediapipe/blob/v1.5.0/mediapipe/tasks/c/vision/face_landmarker/face_landmarker.h) 和平台导入配置。

[官方 Face Landmarker float16 v1 模型](https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task) 位于 `Assets/StreamingAssets/MediaPipe/face_landmarker.task`，SHA-256 为 `64184e229b263107bc2b804c6625db1341ff2bb731874b0bcc2fe6544e0bc9ff`。
