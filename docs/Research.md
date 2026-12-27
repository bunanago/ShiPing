# 拾屏的交互与技术调研

**目标场景** 是在整理一组材料时，连续截下几处内容，先给第一张加箭头，再从第二张复制两行文字，最后只把指定的图按顺序发给同事。这里有三个容易混淆的动作，分别是切换当前图、修改图像和选定发送内容。拾屏为三者提供了各自的操作入口。

截图方面阅读了四个工具的使用文档与源代码，具体源码链接固定到阅读时的提交。录屏方面对照了两个 Windows 录屏项目、OBS 的声音设置及 Windows 的原生媒体接口。拾屏独立实现，示例、图标与界面插图均由项目自身生成。

## 1. 一次截取之后做什么

[ShareX 的功能概览](https://getsharex.com/) 展示了多种截取方式和后续处理任务。在 [AfterCaptureGoals.cs](https://github.com/ShareX/ShareX/blob/67159da8f71ad87fa996643822c0b87d5fdb5127/ShareX/Presentation/AfterCapture/AfterCaptureGoals.cs#L35-L103) 中，复制图像、复制文件、复制路径和上传到托管服务分别对应不同的任务。连续执行多个剪贴板动作会改变最后保留的内容。

**拾屏的选择** 是在松开框选后保存一个本机条目。下一次截图不修改之前复制的文字，也不改变已勾选的顺序。一个“再截一张”按钮负责重复操作，菜单收起低频的延时、全屏和复用上次区域。单张的“复制当前”与批量“发送所选”分开，发送窗口每次根据勾选的条目重新生成图片。

## 2. 多图同时保留，逐张继续编辑

[ksnip 的项目说明](https://github.com/ksnip/ksnip) 与 [MultiCaptureHandler](https://github.com/ksnip/ksnip/blob/4af9768ea5f374e12989d0d8f48c29b1a582c792/src/gui/captureHandler/MultiCaptureHandler.cpp#L52-L114) 展示了多次截图和标签页的组织方式。[CaptureTabStateHandler](https://github.com/ksnip/ksnip/blob/4af9768ea5f374e12989d0d8f48c29b1a582c792/src/gui/captureHandler/CaptureTabStateHandler.cpp) 管理标签页的状态。ShareX 的 [EditorHistory](https://github.com/ShareX/ShareX/blob/67159da8f71ad87fa996643822c0b87d5fdb5127/ShareX.ImageEditor/Core/History/EditorHistory.cs#L33-L67) 区分编辑状态与占用较大的画布快照，并限制后者的数量。

**拾屏的选择** 是让可滚动的缩略图栏同时承担切换图片和浏览本机历史的功能。高亮表示正在编辑，勾选表示加入发送列表。每个条目单独存储原图、操作序列和撤销位置。原图坐标始终使用物理像素，裁剪只改变可见范围，缩放只改变显示。重新打开时重放操作，撤销位置也会保留。避免为每个笔画永久保存全尺寸位图，代价是极长的标注序列重绘时需要更长时间。参见 [Scene.cs](../src/Scene.cs) 和 [Editor.cs](../src/Editor.cs)。

## 3. 历史列表如何保持轻量

[Flameshot 的快捷键与交互说明](https://flameshot.org/docs/guide/key-bindings/) 和 [capturewidget.cpp](https://github.com/flameshot-org/flameshot/blob/36a6cd27128ac23fdc58b96e7172e460b9682b82/src/widgets/capture/capturewidget.cpp) 展示了截取期间的工具与撤销操作。[history.cpp](https://github.com/flameshot-org/flameshot/blob/36a6cd27128ac23fdc58b96e7172e460b9682b82/src/utils/history.cpp#L33-L75) 将缩略图写成 PNG 并管理缓存数量。ShareX 的 [SQLite 历史管理](https://github.com/ShareX/ShareX/blob/67159da8f71ad87fa996643822c0b87d5fdb5127/ShareX.HistoryLib/Managers/HistoryManagerSQLite.cs) 与 [图片历史窗口](https://github.com/ShareX/ShareX/blob/67159da8f71ad87fa996643822c0b87d5fdb5127/ShareX.HistoryLib/Views/ImageHistoryWindow.axaml.cs) 把持久化、筛选和缩略图显示分开。

**拾屏的选择** 是让托盘冷启动只初始化托盘和快捷键，首次进入工作区才枚举历史。列表只读取尺寸、时间和编辑标志，按需读取缩略图，当前编辑的单张图才需要完整像素。历史按截图分目录保存便于独立恢复。原图会保留到用户主动删除，长期使用需要关注磁盘空间。分享缓存有独立的清理周期。详见 [Library.cs](../src/Library.cs)。

## 4. 框选识别与常用标注

[Greenshot 的使用指南](https://getgreenshot.org/help/) 涵盖区域截图、编辑与输出。其 [RegionCaptureTool](https://github.com/greenshot/greenshot/blob/c51715c05ec7c0496ef89347b86664a077272f25/src/Greenshot/Capturing/Tools/RegionCaptureTool.cs#L44-L52) 为拖动设置阈值以区分点击和区域操作。[Win10OcrProvider](https://github.com/greenshot/greenshot/blob/c51715c05ec7c0496ef89347b86664a077272f25/src/Greenshot/Native/Win10OcrProvider.cs#L131-L217) 处理系统识别引擎、图像尺寸和多语言文字组合。

**拾屏的选择** 是把“提取文字”放在标注工具栏末端，用户可以在任意历史截图上框选。只取当前编辑效果中被框选的区域，按 [Windows OCR 引擎](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrengine?view=winrt-26100) 支持的尺寸进行缩放和留白处理，在后台线程识别。结果面板显示选区预览，允许修改、切换已安装语言并仅复制选中的部分。分行保留，尽量减少相邻中文字符的多余空格。识别效果受分辨率、对比度和语言包影响，过大的选区缩小后可能遗漏小字。

## 5. Windows 集成和误操作保护

- **热键**　[RegisterHotKey](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) 负责系统级组合键，启用 `MOD_NOREPEAT`。默认 Shift + Q 截图、Shift + W 开始或停止录屏。二者独立启停，拒绝重复分配。更换时先尝试注册新键并保存配置，成功后才释放原键。Shift + W 和游戏冲刺、大写输入可能冲突，所以快捷键直接显示在窗口顶部，单击就能改。
- **后台启动**　使用当前用户的 [Run 登录启动项](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys)，通过 `--background` 隐藏主界面。关闭自动启动会移除拾屏的注册值。可以从托盘彻底退出。
- **分享**　通过 [桌面窗口互操作](https://learn.microsoft.com/en-us/windows/apps/develop/ui/display-ui-objects) 接入 [Windows 分享面板](https://learn.microsoft.com/en-us/windows/apps/develop/windows-integration/integrate-sharesheet-send)。分享只提供确认列表生成的 PNG。目标应用支持的格式和多图顺序有差异，因此还提供带顺序编号的文件、拼接长图和单独导出。
- **原图保护**　导出时从原图和标注操作重新渲染，裁剪、纯色遮盖与马赛克都变成最终像素。切到原图要额外确认，损坏的编辑记录会阻止正常输出。橡皮擦能露出其下内容，马赛克也可能保留可猜测的线索。请用遮盖工具处理敏感资料，检查发送版本，并妥善管理本机原图。

## 6. 游戏画面与系统声音

[Win32CaptureSample](https://github.com/robmikh/Win32CaptureSample) 示范在桌面程序中使用 Windows.Graphics.Capture。[ScreenRecorderLib](https://github.com/sskodje/ScreenRecorderLib) 通过 Windows Media Foundation 实时编码 H.264，也提供许多细分录制选项。[微软的屏幕录制示例](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture-video) 将显存中的帧复制到独立纹理，使用 MediaStreamSource 按需提供样本，通过 MediaTranscoder 写入文件。

拾屏利用 [CreateForMonitor](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createformonitor) 取得开始时鼠标所在的屏幕。帧池独立于编辑器 UI，以 D3D11 纹理交给编码器。编码器先尝试硬件加速，媒体类型协商失败时再尝试软件路径。输出限制在横向 1920 × 1080 或竖向 1080 × 1920 内，超宽画面按比例缩放。默认 30 帧降低游戏时的资源占用，也可选 60 帧。录制时悬浮条保留计时和停止按钮，通过 [显示亲和性](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity) 请求 Windows 在录制画面中排除该窗口。此接口无法保证所有显示驱动和捕获方式都有相同表现。

[OBS 的音频源说明](https://obsproject.com/kb/audio-sources) 区分播放设备与录音设备，并指出同一设备被重复采集可能产生回声。这里的核心需求是把电脑正在播放的声音录进 MP4，所以只连接一次默认输出设备，使用 [WASAPI 回环采集](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording)。系统混音会包含其他应用和通知。默认不需要麦克风，程序也没有打开麦克风的逻辑。

音频与画面共用单调时钟。利用 [IAudioCaptureClient.GetBuffer](https://learn.microsoft.com/en-us/windows/win32/api/audioclient/nf-audioclient-iaudiocaptureclient-getbuffer) 提供的高精度时间定位音频块，在无播放数据的时段填充静音。重采样为 48 kHz 双声道后编码 AAC。音轨以 20 毫秒为一块，在 60 帧模式下视频帧间隔只有约 16.7 毫秒。在测试中同步等待下一块音频会拖慢视频，改用异步完成音频请求后恢复了帧率。编码器跟不上时允许丢弃过期视频帧，以录制时钟为准。参见 [DesktopFrames.cs](../src/DesktopFrames.cs)、[Loopback.cs](../src/Loopback.cs) 和 [ScreenRecorder.cs](../src/ScreenRecorder.cs)。

## 7. 改名、自动保存与切换硬盘

原图和编辑记录用稳定的内部标识索引，能直接发给别人的 PNG 在“截图”目录。名称默认精确到毫秒。改名时会检查 Windows 保留名、扩展名、路径字符和同名冲突。清空后恢复按截图时间生成的名称。为避免快速绘制时排队写出每一帧，同一张图只保留最新的待写版本。切换文件夹、改名和退出前完成待写操作。

程序记录输出文件的名称、大小和最后写入时间，检测到外部文件变化时提示用户改名。该检查只用于减少误覆盖，不能识别所有文件替换。更改保存位置时，先检查目标能否写入、同名冲突及空间。默认复制管理中的历史、PNG 和 MP4，保留原文件。分享缓存和无关文件不参与复制，取消时只清理本次新建的文件。参见 [Pictures.cs](../src/Pictures.cs)、[Library.cs](../src/Library.cs) 和 [Location.cs](../src/Location.cs)。

## 8. 一次横划如何同时完成截图和取字

[PowerToys Text Extractor](https://learn.microsoft.com/en-us/windows/powertoys/text-extractor) 通过全屏覆盖层接受鼠标拖动，完成识别后自动复制到剪贴板。[Text Grab](https://github.com/TheJoeFin/Text-Grab) 提供快速取字和可编辑的文字窗口。拾屏复用已有截图入口，在松手后同时保留图片和可修订的识别结果，等用户明确点击复制再改变剪贴板。

在智能模式下，接近水平的手势触发局部像素分析。[TextSwipe.cs](../src/TextSwipe.cs) 在指针附近的小范围内逐行统计颜色变化，寻找离指针最近的文字行。左右端点若落在字内，会向外寻找最近的空白列，限制扩展距离。拖动时高亮显示最终边界。只有鼠标松开后才把选区截图交给本机 OCR，不对整张桌面持续执行识别。编辑器沿用同一算法，在渲染后的图像上计算，并处理裁剪偏移。

低对比度或复杂底色可能让行边界不明显。浮条提供“提取文字”用于多行或手动框选，也提供“只截图”来保留精确的细长选区。识别失败仍保留原截图，便于重试或改用另一种识别语言。

实现和测试入口可见 [构建说明](../README.md#构建与验证) 及 [验证记录](Testing.md)。
