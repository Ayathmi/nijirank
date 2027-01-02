# 用 CLI 检查模型与动作

以下示例适用于 PowerShell 7。将 `$player` 和 `$model` 设为支持 CLI 的 Nijirank Player 及模型文件的绝对路径。示例使用 Ayako 的参数名，测试其他模型时请先查询轴名与范围。

## 从 Nijigenerate 导出后预览

```powershell
nijirank --instance rig app start --player $player
nijirank --instance rig model load --path $model
nijirank --instance rig model list
$axes = (nijirank --instance rig param list | ConvertFrom-Json).result.axes
$axes | Format-Table index,slot,name,min,max,current,physical
nijirank --instance rig animation set --playing false --time 0 --clip -1
nijirank --instance rig param set --values '{"HeadYaw":0.6,"HeadPitch":-0.25,"MouthOpen":0.7}'
nijirank --instance rig stage snapshot --transparent true --path "$PWD/before.png"
```

在 Nijigenerate 中修改模型并导出到同一路径。等写入结束后，执行下列命令。

```powershell
nijirank --instance rig model reload
nijirank --instance rig param get --name HeadYaw
nijirank --instance rig stage snapshot --transparent true --path "$PWD/after.png"
nijirank --instance rig param auto --all true
nijirank --instance rig animation set --playing true
```

`model reload` 先完成新模型的加载，成功后再替换原层。若文件缺失、格式错误或无法解析，原模型会继续显示。重载保留图层变换和动画时钟，按片段名恢复播放位置。参数优先匹配模型内的 UUID 与 X/Y 分量。若导出时生成了新 UUID，旧版和新版中均无重名的参数可按名称匹配。手动值会限制在新版模型的范围内。重载会重新初始化弹簧。

## 模型与图层

图层编号从 0 开始，越大越靠前。省略 `--layer` 时操作当前选中层。移动、移除图层或房间成员进出后，请重新读取 `model list` 的 `result.layers` 和 `result.selected`。

| 命令 | 用法 |
| --- | --- |
| `model load --path PATH` | 添加并选中一个 INP、INX、PNG 或 JPEG 文件。重复加载同一路径可用于并排比较。 |
| `model list` 与 `model get --layer 0` | 查看全部图层或一个图层的名称、路径、变换、部件数、轴数和分享状态。远端角色没有本地路径。 |
| `model library` | 查看最近使用的本地模型路径和文件是否仍存在。 |
| `model select --layer 0` | 选中图层。 |
| `model reload --layer 0` | 从原始路径重载。共享中的角色需先执行 `room share --layer 0 --enabled false`。 |
| `model set --x 0.5 --y 0.5 --zoom 1 --visible true --mirror false --brightness 1 --opacity 1` | 只修改传入的字段。以舞台左上角为原点，右下角为 (1,1)，允许移出画面。缩放范围 0.05–6，亮度 0–2，不透明度 0–1。 |
| `model set --layer 1 --parent 0` | 让图层 1 跟随图层 0 移动和缩放。指定 `--parent -1` 取消跟随。 |
| `model fit` | 选中图层，居中并适应窗口。 |
| `model move --layer 0 --to 2` | 将图层移到指定顺序，选中移动的图层。 |
| `model remove --layer 0` 与 `model clear` | 移除指定本地图层或全部本地图层，同时取消相应的房间共享。磁盘文件保留。 |

远端角色允许调整本地显示、查询参数和实时动作。参数、物理和动画由分享方控制。参阅[面捕与并行演出测试](CliTracking.md)。

## 参数与映射

`param list --search Head` 按名称过滤。单轴命令可使用 `--name`、`--index` 或 `--slot`。名称区分大小写，重复时请增加槽号或直接使用序号。`index` 是未过滤轴列表中的编号。`slot` 是姿态数组中的位置，每个 INP 参数预留两个位置，单轴参数会跳过第二个位置。向量轴的名称带有 ` X` 或 ` Y` 后缀。

```powershell
nijirank --instance rig param set --name HeadYaw --value 0.5
nijirank --instance rig param set --values '[{"slot":0,"value":0.15},{"slot":2,"value":0.2}]'
nijirank --instance rig param auto --index 0
nijirank --instance rig param sources
nijirank --instance rig param map --name HeadYaw --source HeadYaw --input-low -30 --input-high 30 --output-low -1 --output-high 1 --invert false --damping 0
nijirank --instance rig tracking inject --yaw 15
nijirank --instance rig app wait --frames 2
nijirank --instance rig param get --name HeadYaw
nijirank --instance rig param reset --all true
```

- `param set` 固定轴值。`--values` 接受名称到数值的对象或轴对象数组。全部项目通过校验后在同一帧生效。若某个值越界、目标重复、轴不存在或为物理输出，本次操作不修改任何轴。
- `param auto` 解除手动固定，保留当前映射。`param reset` 恢复模型自带的映射和阻尼。两者均可指定单轴，或用 `--all true` 处理全部可写轴。
- `param map` 自动解除手动固定。切换输入来源时会重设映射范围，指定 `--source default` 使用模型自带的输入。输入或输出范围需成对指定，两个输入端点须不同。输出以模型参数为单位，线性映射超出输入范围后会停在端点。阻尼为 0–10 的整数。上例在无片段干预时，15° 偏航对应 0.5。
- `result.axes` 中的 `current` 是计算动画与物理后的实际值。若片段覆盖了手动值，先用 `animation set --clip -1` 停止片段。`physical` 为真的轴只读，`issue` 显示模型原有绑定的解析问题。

## 物理与动画

```powershell
nijirank --instance rig animation set --playing false --time 0 --clip -1
nijirank --instance rig physics set --enabled true --paused true
nijirank --instance rig param set --name HeadYaw --value 0
nijirank --instance rig physics reset
nijirank --instance rig param set --name HeadYaw --value 0.75
nijirank --instance rig physics step --seconds 0.0166667
nijirank --instance rig physics get
nijirank --instance rig physics set --paused false
```

`physics get` 返回开关、暂停状态和物理输出轴 `outputs`。`--enabled false` 关闭模拟并重置弹簧。`--paused true` 仅暂停物理积分，仍可调整输入。`physics reset` 在当前姿态重置弹簧。`physics step` 要求已启用且暂停，每次推进大于 0、至多 0.25 秒，默认 1/60 秒。物理暂停只在当前运行期间生效，面捕和片段可独立改变输入。

`animation list` 展示时钟、片段名称、编号和时长。`animation set` 的 `--playing` 和 `--time` 控制模型表达式时钟，`--speed` 为 0.1–3 倍。若模型包含片段，可使用 `--clip 0 --clip-playing false --clip-time 0 --loop true` 检查第一帧。指定编号会从片头开始播放，除非同时指定播放位置或暂停。位置以秒计。`--clip -1` 停止片段并解除对轴值的影响。

完成测试后运行 `nijirank --instance rig app stop`。
