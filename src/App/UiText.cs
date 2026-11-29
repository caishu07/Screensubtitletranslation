using System.Collections.Generic;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 界面语言层：中文为基准文案，英文查词典；查不到就原样返回中文。
    /// 语言选择在 Settings.UiLang（"zh" / "en"），切换后立即生效并持久化。
    /// </summary>
    public static class UiText
    {
        /// <summary>当前界面语言："zh"（默认）或 "en"。</summary>
        public static string Lang = "zh";

        /// <summary>按当前语言取文案；英文缺词条时回落中文，保证不空白。</summary>
        public static string T(string zh)
        {
            if (Lang != "en" || zh == null)
            {
                return zh;
            }
            string en;
            if (Map.TryGetValue(zh, out en))
            {
                return en;
            }
            return zh;
        }

        private static readonly Dictionary<string, string> Map = BuildMap();

        private static Dictionary<string, string> BuildMap()
        {
            Dictionary<string, string> m = new Dictionary<string, string>();

            // ---- 窗体 / 标题 ----
            m["屏幕字幕翻译 · PaddleOCR"] = "Screen Subtitle Translator · PaddleOCR";
            m["屏幕字幕翻译"] = "Screen Subtitle Translator";
            m["用 PaddleOCR 识别字幕区域，只把文字交给翻译模型，原位显示译文。"] =
                "Read subtitles with PaddleOCR; only the text goes to the model; the result is shown in place.";

            // ---- 行标签 ----
            m["翻译方式"] = "Translate via";
            m["API 地址"] = "API URL";
            m["模型 ID"] = "Model ID";
            m["API 密钥"] = "API key";
            m["译文语言"] = "Target lang";
            m["请求间隔"] = "Interval";
            m["毫秒"] = "ms";
            m["字幕字号"] = "Font size";
            m["遮罩不透明度 %"] = "Mask opacity %";
            m["触发模式"] = "Trigger";
            m["识别方式"] = "Recognition";
            m["推理设备"] = "Device";
            m["语言"] = "Language";

            // ---- 下拉项 ----
            m["内置模型 · 随包推理（GPU / CPU）"] = "Built-in model (GPU / CPU)";
            m["本地服务 · LM Studio / Ollama"] = "Local service · LM Studio / Ollama";
            m["在线服务 · OpenAI 兼容"] = "Online service · OpenAI compatible";
            m["自动翻译"] = "Auto translate";
            m["按快捷键"] = "Hotkey only";
            m["无修饰键"] = "No modifier";
            m["本机 OCR · PaddleOCR（中英日繁）"] = "Local OCR · PaddleOCR (4 langs)";
            m["视觉模式 · 直接发截图给模型"] = "Vision mode · send screenshot";
            m["自动（有显卡用显卡）"] = "Auto (GPU first)";
            m["GPU · 显存推理"] = "GPU · VRAM";
            m["CPU · 内存推理"] = "CPU · RAM";

            // ---- 译文语言（仅显示；设置里仍存中文名） ----
            m["简体中文"] = "Simplified Chinese";
            m["繁体中文"] = "Traditional Chinese";
            m["英语"] = "English";
            m["日语"] = "Japanese";
            m["韩语"] = "Korean";
            m["法语"] = "French";
            m["德语"] = "German";
            m["俄语"] = "Russian";
            m["西班牙语"] = "Spanish";
            m["葡萄牙语"] = "Portuguese";
            m["意大利语"] = "Italian";
            m["阿拉伯语"] = "Arabic";

            // ---- 复选框 / 按钮 ----
            m["跟随选区所在窗口，切到其他窗口时暂停"] = "Follow the window; pause on focus loss";
            m["禁止思考，直接出译文"] = "No thinking (direct output)";
            m["刷新模型"] = "Refresh";
            m["下载模型"] = "Download";
            m["读取模型"] = "Read models";
            m["测试翻译"] = "Test";
            m["框选字幕区"] = "Select area";
            m["清除区域"] = "Clear areas";
            m["开始翻译"] = "Start";
            m["停止"] = "Stop";
            m["停止翻译"] = "Stop";
            m["使用帮助"] = "Help";

            // ---- 托盘菜单 ----
            m["显示面板"] = "Show panel";
            m["关闭窗口时缩到托盘"] = "Minimize to tray on close";
            m["退出"] = "Exit";

            // ---- 对话框 / 提示框 ----
            m["知道了"] = "Got it";
            m["拖动鼠标框选字幕区域，回车确认，Esc 取消"] =
                "Drag to select the subtitle area; Enter to confirm, Esc to cancel";
            m["屏幕字幕翻译已经在运行了（看任务栏托盘）。"] =
                "Screen Subtitle Translator is already running (check the taskbar tray).";
            m["出错了"] = "Error";
            m["⬇ 未下载："] = "⬇ Not downloaded: ";

            // ---- 底部提示 ----
            m["内置模型：OCR 在本机用 PaddleOCR，翻译也在本机用内置小模型，不上传任何内容。"] =
                "Built-in model: OCR and translation both run on this PC. Nothing is uploaded.";
            m["内置模型 · 视觉模式：截图直接交给内置视觉模型，全程本机完成。"] =
                "Built-in model · vision mode: screenshots go straight to the local vision model. Everything stays on this PC.";
            m["本机 OCR 识别选区，只把字幕文字发给所选服务；OCR 模型覆盖中/英/日/繁，自动判断语种。"] =
                "Local OCR reads the area and only subtitle text is sent to the service; OCR covers zh/en/ja/zh-Hant with auto language detection.";
            m["视觉模式：把字幕截图直接发给视觉模型，由模型一边识别一边翻译。"] =
                "Vision mode: subtitle screenshots are sent to a vision model that reads and translates them in one step.";

            // ---- 状态栏 ----
            m["字幕区  尚未框选"] = "Subtitle area  not selected yet";
            m["字幕区  {0} × {1} px     位置 {2}, {3}"] = "Area  {0} × {1} px     at {2}, {3}";
            m["字幕区  共 {0} 个：{1}"] = "Areas  {0} total: {1}";

            // ---- 模式切换提示 ----
            m["已切到内置模型：首次使用会自动下载模型并在本机推理，不需要任何外部服务。"] =
                "Switched to built-in model: it downloads on first use and runs locally. No external service needed.";
            m["已切到本地服务：请填本机回环地址，例如 http://127.0.0.1:1234/v1"] =
                "Switched to local service: enter a loopback URL, e.g. http://127.0.0.1:1234/v1";
            m["已切到在线服务：请填写可公网访问的 /v1 地址与密钥"] =
                "Switched to online service: enter a public /v1 URL and API key.";
            m["翻译方式已改变，已停止。请重新点『开始翻译』。"] =
                "Translation mode changed; stopped. Click Start to run again.";
            m["识别方式已切换，重新加载内置模型…"] = "Recognition mode switched; reloading built-in model…";
            m["识别方式已改变，已停止。请重新点『开始翻译』。"] =
                "Recognition mode changed; stopped. Click Start to run again.";
            m["推理设备已改变，重新加载内置模型…"] = "Inference device changed; reloading built-in model…";

            // ---- 刷新 / 下载 ----
            m["正在刷新模型列表…"] = "Refreshing model list…";
            m["服务没有返回任何模型，请确认地址与密钥。"] = "The service returned no models. Check the URL and API key.";
            m["本地/在线服务无需下载模型：点左边的『刷新模型』可重新读取服务端的模型列表。"] =
                "Local/online services need no model download. Use Refresh on the left to re-read the server's model list.";
            m["没能读到模型列表，可手动填写模型名。"] = "Could not read the model list; you can type a model name manually.";
            m["正在读取模型列表…"] = "Reading model list…";
            m["这个模型已经在本地："] = "This model is already local: ";
            m["。要换别的，请在下拉框里选带 ⬇ 的那一项。"] = ". To get another one, pick an item marked ⬇ in the dropdown.";

            // ---- 测试翻译 ----
            m["正在测试翻译…"] = "Testing translation…";
            m["测试通过 → "] = "Test passed → ";

            // ---- 会话启停 ----
            m["正在准备内置模型（首次使用会先下载）…"] = "Preparing built-in model (downloads on first use)…";
            m["内置模型启动失败："] = "Built-in model failed to start: ";
            m["还没有选择字幕区，请先点『框选字幕区』。"] = "No subtitle area yet. Click Select area first.";
            m["正在加载 PaddleOCR 模型…"] = "Loading PaddleOCR models…";
            m["OCR 模型加载失败: "] = "Failed to load OCR models: ";
            m["本机 OCR → 翻译服务"] = "local OCR → translation service";
            m["截图直接发给视觉模型"] = "screenshots sent directly to the vision model";
            m["已停止。"] = "Stopped.";
            m["已停止（快捷键）。"] = "Stopped (hotkey).";
            m["已翻译："] = "Translated: ";

            // ---- 选区 ----
            m["已暂停，正在框选新区域…"] = "Paused; selecting a new area…";
            m["还没有字幕区。"] = "No subtitle areas yet.";
            m["已清除全部字幕区，重新点『框选字幕区』即可再框。"] =
                "All subtitle areas cleared. Click Select area to draw again.";

            // ---- 托盘 / 关闭 ----
            m["关闭窗口时会缩到托盘；要退出请用托盘菜单的『退出』。"] =
                "Closing hides to tray; use Exit in the tray menu to quit.";
            m["关闭窗口时不再隐藏，直接退出程序。"] = "Closing now quits the app instead of hiding.";
            m["系统托盘不可用（被系统拒绝登记图标），关闭窗口会最小化到任务栏。"] =
                "System tray unavailable (icon registration denied). Closing minimizes to the taskbar.";
            m["已缩到托盘，仍在后台运行；托盘菜单里可以停止或退出。"] =
                "Hidden to tray, still running in background; use the tray menu to stop or exit.";
            m["仍在后台运行：双击托盘图标可恢复，右键可退出。"] =
                "Still running in background: double-click the tray icon to restore, right-click to exit.";
            m["已最小化到任务栏；再关闭一次即退出程序。"] =
                "Minimized to taskbar; close once more to quit.";
            m["系统托盘不可用，已最小化到任务栏；再关闭一次即退出程序。"] =
                "Tray unavailable; minimized to taskbar. Close once more to quit.";

            // ---- 错误 ----
            m["请求已取消。"] = "Request cancelled.";
            m["快捷键被其它程序占用，请换一个组合。"] = "Hotkey is taken by another app; pick a different combination.";
            m["连不上翻译服务（{0}）。请检查地址、端口，以及服务是否已启动。"] =
                "Cannot reach the translation service ({0}). Check the URL, port, and whether the service is running.";

            // ---- 格式化提示 ----
            m["最多支持 {0} 个字幕区，想再加请先点『清除区域』。"] =
                "At most {0} subtitle areas. Click Clear areas before adding more.";
            m["已添加字幕区，共 {0} 个；每个区域的译文会叠在它自己上方。点『开始翻译』开始。"] =
                "Area added, {0} in total; each area shows its own translation. Click Start to begin.";
            m["已刷新本地模型列表：共 {0} 项可选。"] = "Local model list refreshed: {0} item(s) available.";
            m["已刷新：读取到 {0} 个模型，可在下拉框里选。"] = "Refreshed: {0} model(s) loaded; pick one in the dropdown.";
            m["开始下载 {0}（{1}）…"] = "Downloading {0} ({1})…";
            m["下载失败："] = "Download failed: ";
            m["模型已就绪：{0}。点『开始翻译』即可用内置模型。"] = "Model ready: {0}. Click Start to use the built-in model.";
            m["已从本地服务读到 {0} 个模型，可在下拉框里选。"] = "Read {0} model(s) from the local service; pick one in the dropdown.";
            m["已从在线服务读到 {0} 个模型，可在下拉框里选。"] = "Read {0} model(s) from the online service; pick one in the dropdown.";
            m["模型返回了空译文（{0}），请检查模型是否正常。"] = "The model returned an empty translation ({0}). Check that the model works.";
            m["运行中（{0} 个字幕区）：{1}。"] = "Running ({0} area(s)): {1}.";

            return m;
        }
    }
}
