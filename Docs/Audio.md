# 音频源与 Unity Audio

在「音频源」选择「添加音频」，打开本机 WAV、MP3 或 OGG Vorbis 文件。新加入的文件会立即播放，可同时播放多首。选中一个音频源后可暂停、停止、循环或移除。移除只删除列表中的引用，不会修改原文件。

## 分组与音量

- 每个音频源可加入 Music 或 SFX 组。切换分组不会重启播放。
- 实际音量等于音频源音量乘以分组音量。两者均从 0 到 1。静音会保留音量设置和播放进度。
- 带音轨的视频背景会在列表中显示为「视频背景」。第一条音轨跟随画面播放和循环。每个视频分别保存分组、音量和静音状态。背景 Alpha 只影响画面。
- 应用在本机保存文件引用和混音设置。重启后，视频音轨随背景恢复，本地音频文件等候手动播放。

## 录制与直播

并行演出不发送音频文件或混音信号。使用 OBS 时，请单独采集 Nijirank 应用音频或桌面音频。同一信号只需采集一次，以免重音。

## 工程配置

项目已启用 Unity Audio。启动场景的主摄像机包含一个 AudioListener。每个播放中的文件独立使用一个二维 AudioSource，本机文件通过 [UnityWebRequestMultimedia.GetAudioClip](https://docs.unity3d.com/6000.7/Documentation/ScriptReference/Networking.UnityWebRequestMultimedia.GetAudioClip.html) 加载为流式 AudioClip。视频通过 [VideoPlayer.SetTargetAudioSource](https://docs.unity3d.com/6000.7/Documentation/ScriptReference/Video.VideoPlayer.SetTargetAudioSource.html) 接入同一套混音控制。可解码的容器与编码组合取决于 Unity 和目标平台。

偏好键 `Nijirank.Audio.v1` 保持不变，已有的文件引用、分组、增益、静音和循环设置可继续使用。
