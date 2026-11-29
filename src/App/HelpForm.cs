using System;
using System.Drawing;
using System.Windows.Forms;

namespace ScreenSubtitlePaddle
{
    /// <summary>使用帮助：一页说明，照原软件的"使用帮助"按钮。随界面语言切换中/英两套正文。</summary>
    public sealed class HelpForm : Form
    {
        private static readonly string[] ChineseLines = new string[]
        {
            "屏幕字幕翻译 · PaddleOCR 版",
            "",
            "一、三步开始",
            "  1) 点『框选字幕区』，把要翻译的字幕框进去（例如播放器底部那一行）。",
            "     可以反复点，框出多个区域（最多 8 个）：每个区域的译文会各自叠在它自己上方。",
            "     框错了点『清除区域』清空重来。",
            "  2) 选『识别方式』：默认是本机 OCR（PaddleOCR），不联网、不上传图片；",
            "     也可以选视觉模式，直接把截图发给看图的模型。",
            "  3) 填好 API 地址 / 模型 ID / 密钥，点『开始翻译』。",
            "",
            "二、API 地址怎么写",
            "  · LM Studio：http://127.0.0.1:1234/v1",
            "  · Ollama：http://127.0.0.1:11434 （软件会自动补 /v1/chat/completions）",
            "  · 在线服务：https://你的域名/v1 ，并在『API 密钥』里填 key。",
            "  · 填好后可以先点『刷新模型』看通不通，再点『测试翻译』确认能出译文。",
            "",
            "三、识别方式怎么选",
            "  · 本机 OCR · PaddleOCR：先把字幕读成文字，只把文字发给翻译模型。",
            "    离线可用、速度快（字幕条约 50–150 毫秒/帧），一份模型覆盖",
            "    简体中文 / 繁体中文 / 英文 / 日文，字符错得少，译文不乱。",
            "  · 视觉模式：整块截图发给视觉模型，模型自己识别再翻译。",
            "    模型更强但更慢、更费 token；本地视觉模型对日文小字容易看错。",
            "",
            "四、常用参数",
            "  · 请求间隔：多久抓一次屏。400 毫秒适合追字幕；卡顿就调大。",
            "  · 字幕字号：覆盖层上译文的字号（像素）。",
            "  · 遮罩不透明度：译文背后的黑色底有多黑，0 表示完全透明。",
            "  · 跟随选区所在窗口：勾上后，选区跟着播放器窗口走；切到别的窗口自动暂停。",
            "",
            "五、快捷键",
            "  · 触发模式选『自动翻译』时，快捷键 = 开始/停止。",
            "  · 选『按快捷键』时，只在按下快捷键的那一下翻译一次，适合手动追字幕。",
            "  · 默认 F1；如果被别的程序占用，换一个组合即可。",
            "",
            "六、折叠到托盘",
            "  关闭窗口不会退出，程序留在托盘继续工作；右键托盘图标可以开始/停止/退出。",
            "  如果系统托盘不可用（本机外壳拒绝登记图标），关闭窗口会最小化到任务栏，再点一次关闭即退出。",
            "",
            "七、内置模型",
            "  · 翻译方式选『内置模型』时，OCR 与翻译全部在本机完成，不需要任何外部服务。",
            "  · 第一次点『开始翻译』会自动下载模型（文字 1.78 GB / 视觉 2.6 GB），之后离线可用。",
            "  · 『推理设备』可选手动 GPU 或 CPU；下载的模型放在程序目录的 models\\llm 或 models\\vl。",
            "",
            "八、界面语言",
            "  主页面右上角可以切换 中文 / English，切换立即生效并记住。",
            "",
            "九、没有译文怎么办",
            "  · 先点『测试翻译』：如果报连不上，就是地址/端口/服务没起来。",
            "  · 如果测试能过但字幕没反应，检查框选区域是否真的盖住了字幕。",
            "  · 本机 OCR 只认字幕文字，画面太糊、字太小（低于约 14px）会读不全。"
        };

        private static readonly string[] EnglishLines = new string[]
        {
            "Screen Subtitle Translator · PaddleOCR edition",
            "",
            "1. Get started in three steps",
            "  1) Click \"Select area\" and drag a box over the subtitle (e.g. the bottom line of a player).",
            "     Click again to add more areas (up to 8); each area shows its own translation on top of itself.",
            "     If you framed it wrong, click \"Clear areas\" and start over.",
            "  2) Pick \"Recognition\": the default is local OCR (PaddleOCR). It works offline and never uploads images.",
            "     You can also pick vision mode and send the screenshot straight to a vision model.",
            "  3) Fill in the API URL / Model ID / API key, then click \"Start\".",
            "",
            "2. How to write the API URL",
            "  · LM Studio: http://127.0.0.1:1234/v1",
            "  · Ollama: http://127.0.0.1:11434 (the app appends /v1/chat/completions automatically)",
            "  · Online service: https://your-host/v1, and put the key in \"API key\".",
            "  · After filling it in, click \"Refresh\" to check connectivity, then \"Test\" to confirm a translation comes back.",
            "",
            "3. Which recognition mode to use",
            "  · Local OCR · PaddleOCR: reads the subtitle into text first and only sends the text to the model.",
            "    Offline, fast (about 50–150 ms per frame for a subtitle strip); one model covers",
            "    Simplified Chinese / Traditional Chinese / English / Japanese with few character errors.",
            "  · Vision mode: sends the whole screenshot to a vision model that reads and translates in one step.",
            "    Stronger but slower and more token-hungry; local vision models misread small Japanese text.",
            "",
            "4. Common settings",
            "  · Interval: how often the screen is captured. 400 ms suits live subtitles; raise it if it stutters.",
            "  · Font size: pixel size of the translated text on the overlay.",
            "  · Mask opacity: how dark the background behind the translation is; 0 means fully transparent.",
            "  · Follow the region's window: the area follows the player window and pauses when it loses focus.",
            "",
            "5. Hotkeys",
            "  · With trigger \"Auto translate\", the hotkey starts/stops translation.",
            "  · With trigger \"Hotkey only\", each press translates once – handy for manual subtitle chasing.",
            "  · Default is F1; if another app owns it, pick a different combination.",
            "",
            "6. Minimizing to the tray",
            "  Closing the window does not quit: the app keeps working in the tray. Right-click the tray icon to start/stop/exit.",
            "  If the system tray is unavailable (this shell refuses icon registration), closing minimizes to the taskbar; close again to quit.",
            "",
            "7. Built-in model",
            "  · With \"Translate via\" set to the built-in model, both OCR and translation run on this PC with no external service.",
            "  · The first Start downloads the model (text 1.78 GB / vision 2.6 GB); afterwards it works offline.",
            "  · \"Device\" lets you force GPU or CPU; downloaded models live in models\\llm or models\\vl next to the app.",
            "",
            "8. Interface language",
            "  Switch 中文 / English at the top right of the main window; it applies immediately and is remembered.",
            "",
            "9. No translation showing?",
            "  · Click \"Test\" first: a connection error means the URL, port or service is wrong.",
            "  · If the test passes but subtitles do nothing, check that the selected area really covers the subtitle.",
            "  · Local OCR only reads subtitle text; blurry frames or text smaller than ~14 px will be missed."
        };

        public HelpForm()
        {
            this.Text = UiText.T("使用帮助");
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.CenterParent;
            this.ClientSize = new Size(660, 540);
            this.BackColor = Color.FromArgb(255, 247, 249, 251);
            this.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

            TextBox text = new TextBox();
            text.Multiline = true;
            text.ReadOnly = true;
            text.ScrollBars = ScrollBars.Vertical;
            text.BorderStyle = BorderStyle.None;
            text.BackColor = Color.White;
            text.Dock = DockStyle.Fill;
            text.Font = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Regular, GraphicsUnit.Point);
            text.Text = string.Join("\r\n", UiText.Lang == "en" ? EnglishLines : ChineseLines);
            // 只读文本框默认会全选并高亮，看着像出错；明确清掉选区
            text.SelectionStart = 0;
            text.SelectionLength = 0;

            Panel host = new Panel();
            host.Dock = DockStyle.Fill;
            host.Padding = new Padding(16);
            host.Controls.Add(text);
            this.Controls.Add(host);

            Button close = new Button();
            close.Text = UiText.T("知道了");
            close.DialogResult = DialogResult.OK;
            close.FlatStyle = FlatStyle.Flat;
            close.FlatAppearance.BorderSize = 0;
            close.BackColor = Color.FromArgb(255, 14, 87, 68);
            close.ForeColor = Color.White;
            close.SetBounds(0, 0, 110, 34);
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 58;
            bottom.Controls.Add(close);
            close.Location = new Point(this.ClientSize.Width - 140, 12);
            this.Controls.Add(bottom);
            this.AcceptButton = close;
            // 打开时把焦点放在按钮上，避免正文一进来就被框成蓝色选中态
            this.Shown += delegate { this.ActiveControl = close; };
        }
    }
}
