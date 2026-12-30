# 音频源与 Wwise

在工具栏打开「音频源」，选择「添加音频」后，从本机选择 WAV、MP3 或 OGG Vorbis。文件加入列表时立即播放，可同时播放多份文件。选中任意一项后，可切换 Music / SFX 总线，设置音量和静音，或暂停、停止、循环及移除文件。移除只会删除列表中的引用。

「舞台背景」的视频若带有声音，第一条音轨会自动显示为「视频背景」。音轨跟随视频的播放、循环和切换，音量、静音和总线按视频文件单独保存。背景 Alpha 只影响画面。想只显示人物并关闭背景声音时，在「音频源」中将视频背景静音。

音频只在本机混音，并行演出不发送声音或文件。OBS 的透明画面源与声音分开，请在 OBS 采集 Nijirank 应用音频或桌面音频，同一信号只采集一次。切换到 OBS 或其他窗口时，三个桌面平台的 Wwise 混音均保持运行。

## 格式与设置

- 本地文件支持 8–192 kHz、单声道或双声道。WAV 支持 8/16/24/32 位 PCM 与 32 位 IEEE 浮点。MP3 使用 [NLayer 3.1.1](https://www.nuget.org/packages/NLayer/3.1.1)，OGG Vorbis 使用 [NVorbis 0.10.5](https://www.nuget.org/packages/NVorbis/0.10.5)。两个解码器均使用 MIT 许可，许可副本随客户端放在 `StreamingAssets/AudioLicenses.txt`。
- 视频格式取决于本机 Unity VideoPlayer 的解码能力。播放器使用 `APIOnly`，把音频样本交给 Wwise Audio Input。启用的视频音轨支持 1–8 声道，最终输出双声道。此功能不使用麦克风。
- 每个源的音量独立于总线。总线滑条采用线性振幅，0 为静音，1 为原音量。应用按工程当前的 −200 至 0 dB 曲线换算到 0–100 的 `Music_Volume` 和 `SFX_Volume`。
- `Nijirank.Audio.v1` 保存文件引用、路由、增益、静音、循环与总线音量。重启后本地音频文件等待手动播放，视频音轨随已恢复的背景播放。

## 重新生成 SoundBank

在项目根目录运行以下 PowerShell 命令，或在 Wwise Authoring 中为相同目标平台生成 SoundBank。

```powershell
& "$env:WWISEROOT/Authoring/x64/Release/bin/WwiseConsole.exe" generate-soundbank (Resolve-Path "nijirank_WwiseProject/nijirank_WwiseProject.wproj").Path --platform Windows Linux Mac
```

确认目标平台目录同时存在 `Init.bnk` 和 `NijirankAudio.bnk`。后者包含 `Play_Input_Music` 和 `Play_Input_SFX` 两个事件。项目使用 Wwise Unity 集成在构建时复制相应平台的 SoundBank。生成物沿用现有 Git 忽略规则。
