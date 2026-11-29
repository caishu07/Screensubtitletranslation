# PaddleOCR ONNX 引擎（阶段一 / P1）

本目录是「把 PaddleOCR 3.x 的 PP-OCRv5 模型直接内嵌进桌面翻译软件」的第一阶段产物：
**纯 C# + ONNX Runtime 的 OCR 引擎 + 命令行测试工具**，不依赖 Python、不需要联网、不需要安装。

阶段二（P2）才会在此基础上重建应用外壳（区域选择、悬浮字幕、翻译调用、托盘热键等）。

---

## 1. 目录结构

```
ScreenSubtitlePaddle\
  src\Ort\OrtSession.cs          ONNX Runtime 会话封装（单输入单输出 float 张量）
  src\Ocr\InferenceConfig.cs     PaddleOCR 的 inference.yml 解析（YmlReader / DetConfig / RecConfig）
  src\Ocr\ImageOps.cs            BgrImage、双线性缩放、HWC→CHW 归一化
  src\Ocr\Geometry.cs            DB 后处理所需几何：凸包、最小外接矩形、点在多边形内、外扩(unclip)、透视裁切
  src\Ocr\TextDetector.cs        PP-OCRv5 det：预处理 → 推理 → DB 后处理 → 文本行框
  src\Ocr\TextRecognizer.cs      PP-OCRv5 rec：行裁切 → 批量归一化 → CTC 贪心解码
  src\Ocr\PaddleOcrEngine.cs     门面：det+rec 常驻内存，Recognize(BgrImage, region)
  src\Tools\ocrtest.cs           命令行工具
  models\det\                    PP-OCRv5_mobile_det（inference.onnx 4.6MB + inference.yml）
  models\rec\                    PP-OCRv5_mobile_rec（inference.onnx 15.8MB + inference.yml）
  vendor\                        ONNX Runtime 1.20.1 托管 DLL + native DLL + 5 个 System.* 依赖 + app.config
  bin\                           编译产物（ocrtest.exe + 运行时 DLL）
  build.ps1                      构建脚本（调用系统自带 csc.exe，无需 dotnet SDK）
  demo.ps1                       实时演示：截屏区域 → 连续识别 → 打印文本
```

## 2. 模型来源

官方直接提供的 **ONNX** 推理包（不是 Paddle 格式，无需 paddle2onnx 转换）：

```
https://paddle-model-ecology.bj.bcebos.com/paddlex/official_inference_model/paddle3.0.0/PP-OCRv5_mobile_det_onnx_infer.tar
https://paddle-model-ecology.bj.bcebos.com/paddlex/official_inference_model/paddle3.0.0/PP-OCRv5_mobile_rec_onnx_infer.tar
```

- det：`PP-OCRv5_mobile_det`，输入 `x[1,3,H,W]`，输出概率图 `[1,1,H,W]`。
- rec：`PP-OCRv5_mobile_rec`，输入 `x[1,3,48,W]`，输出 `[N,T,18385]`。
- **一份 rec 就覆盖 简体中文 / 繁体中文 / 英文 / 日文 / 中文拼音**（字符表 18384 项 + 1 个 blank）。
- 其它语种（韩、法、德、俄、阿拉伯……）另有按脚本划分的 rec 包，换模型即可，引擎代码不用改。

## 3. 构建

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -Clean
```

- 只用系统自带 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，**不需要** dotnet SDK / MSBuild / NuGet / Python。
- 源文件与脚本必须是 **UTF-8 with BOM**（PowerShell 5.1 与老 csc 才会正确按 UTF-8 读取中文）。
- 编译期约束：语言级别 C# 5（不能用 `$"..."`、`?.`、`nameof`、`out var`），
  也不能直接索引 `ReadOnlySpan<T>`（`Dimensions.ToArray()` 代替）。

## 4. 使用

```powershell
# 整图识别
.\bin\ocrtest.exe D:\shots\a.png

# 只识别一块区域（x,y,w,h）
.\bin\ocrtest.exe D:\shots\a.png --region 425,988,1053,133

# JSON 输出、限定模型目录、重复测速、只保留高置信行
.\bin\ocrtest.exe a.png --json --repeat 5 --min-score 0.6 --models models --threads 5

# 实时演示（截取屏幕区域，连续识别）
powershell -ExecutionPolicy Bypass -File demo.ps1 -X 400 -Y 800 -W 900 -H 120 -Seconds 20
```

退出码：`0` 成功且有文本，`3` 成功但无文本，`2` 参数错误，`1` 运行时错误。

## 5. 实测数据（本机 16 逻辑核）

| 场景 | 区域尺寸 | det | rec | 合计 |
|---|---|---|---|---|
| 实时字幕条 | 1053×133 | ~30 ms | ~26 ms | **~56 ms** |
| 单行中文 | 700×45 | ~12 ms | ~24 ms | ~36 ms |
| 900×120 三语合成图 | 900×120 | ~50 ms | ~55 ms | ~105 ms |
| 整屏（63 行，极端） | 1707×960 | ~185 ms | ~3000 ms | ~3.2 s |

结论：字幕条级别 **50–150 ms/帧**，按 400 ms 间隔扫描完全够用（≈2.5 帧/秒以上）。
线程数取 `min(5, 核数/2)` 最优；给到 15 线程反而慢 2–3 倍（小张量同步开销）。

### 识别质量对比（与软件原带的 Tesseract 5 对比，图上文字为 20px、白字黑边、JPEG q45 压缩）

| 素材 | Tesseract（原软件用的） | PaddleOCR（本引擎） |
|---|---|---|
| 日文 `そんなこと、本当に言ったのか？` | `そんなごと本当に言つだのか2` ❌ | `そんなこと、本当に言ったのか？` ✅ |
| 日文 `僕は絶対に諦めない。` | 正确 | 正确 |
| 繁体 `你這樣做，我真的沒辦法接受。` | `你這樣做 , 我真的沒辦法接受`（标点变半角、句号丢失） | `你這樣做，我真的沒辦法接受。` ✅ |
| 英文两句 | 正确 | 正确 |
| 中/日/英混排 `第1集：システム起動 OK` / `GPU 温度 65°C，功耗 120W` | `第1集: システム起動 OK` / `GPU 温度 65*C, 功耗 120W` | `第1集：システム起動 OK` / `GPU温度 65°C，功耗120W` ✅ |

也就是说：**同样清晰的素材，PaddleOCR 把日文假名、全角标点、符号基本都读对了**，
而 Tesseract 在这些地方出现「浊音点错、促音变、问号变数字」——这些错字再喂给翻译模型，
就产生了原软件 OCR 模式下「文字乱、翻译乱码」的现象。

另外，本引擎的行序由 DB 检测框按「先上后下、同一行先左后右」+ 二次纠正排序输出，
不再是原软件 `LocalReader.Panels()` 把区域切成多条横向条带再拼接的做法。

## 6. 已知限制

- `PP-OCRv5_mobile_rec` 对**竖排文字**和**手写体**较弱（官方 server 模型更强，但体积 81MB）。
- 极长行（>1200px）会被压到 3200 宽度上限内，字太小时可能掉字；实时字幕条不会遇到。
- 首次加载模型约 250 ms（一次），之后常驻内存。
- 未做 GPU/OpenVINO 加速；当前 CPU 已满足实时。

## 7. P2 应用外壳（已完成）

主程序 `ScreenSubtitlePaddle.exe`（WinForms，.NET Framework 4.8，单文件无外部依赖）在
P1 引擎之上重建了原软件的全部功能：

| 原软件功能 | 本实现 | 说明 |
|---|---|---|
| 框选字幕区 | 「框选字幕区」按钮 + `RegionPicker` | 全屏遮罩拖选，Esc 取消 |
| 跟随窗口/切走暂停 | `TrackedRegion` + `FollowWindow` | 记录窗口相对偏移，最小化/失焦自动跳过 |
| 定时抓帧 + 变化判定 | `SubtitleMask.FrameMask` + `SubtitleHistory` | 48 列墨迹网格，FNV 哈希比对，未变化不重复请求 |
| 本机 OCR（原来 Tesseract） | **PaddleOcrEngine（PP-OCRv5 ONNX）** | 中/英/日/繁共用一份 rec，自动判语种 |
| 视觉模式（图直接给模型） | `ImageInput.Encode` → data URL | 与 OCR 模式互斥，可切换 |
| 原位显示译文 | `SubtitleOverlay`（分层窗口 + UpdateLayeredWindow） | 黑底半透明遮罩 + 白字居中，字号自适应 |
| 遮罩不透明度 / 字号 / 请求间隔 | 面板第 6 行三个数字框 | 与原版同名字段（MaskPercent/FontSize/OcrInterval） |
| 触发模式（自动/手动 + 快捷键） | `RegisterHotKey` + 修饰键/功能键下拉 | 支持 F1–F12 |
| 托盘、单实例、配置文件 | `NotifyIcon`、Mutex、`settings.json` | 字段与原版兼容，Token 用 DPAPI 加密 |

命令行走廊（调试用）：

```
ScreenSubtitlePaddle.exe            正常启动
ScreenSubtitlePaddle.exe --auto     启动后直接开始翻译
ScreenSubtitlePaddle.exe --capturable  允许被截屏（默认对其它截屏软件隐藏、防自拍）
ScreenSubtitlePaddle.exe --debug    写 debug.log（每帧耗时、OCR 文本、译文、ticket）
ScreenSubtitlePaddle.exe --once     抓一帧→OCR→翻译→存 once-overlay.png→写 once.log，不进界面
```

绿色包：`build.ps1 -Dist` → `dist\屏幕字幕翻译\`（32.2 MB，含模型与运行时）。

