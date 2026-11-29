using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using PaddleOcr;

namespace ScreenSubtitlePaddle
{
    /// <summary>主面板：设置、选区、启停，以及"抓图 → OCR → 翻译 → 覆盖层"的主循环。</summary>
    public sealed class ControlPanel : Form
    {
        // ---- 配色 ----
        private static readonly Color PageColor = Color.FromArgb(255, 242, 245, 248);
        private static readonly Color CardColor = Color.FromArgb(255, 255, 255, 255);
        private static readonly Color InkColor = Color.FromArgb(255, 16, 32, 52);
        private static readonly Color MutedColor = Color.FromArgb(255, 92, 107, 122);
        private static readonly Color AccentColor = Color.FromArgb(255, 14, 87, 68);
        private static readonly Color AccentText = Color.FromArgb(255, 255, 255, 255);
        private static readonly Color SoftColor = Color.FromArgb(255, 232, 238, 243);
        private static readonly Color LinkColor = Color.FromArgb(255, 17, 110, 88);

        // ---- 状态 ----
        /// <summary>最多允许多少个字幕区。每个区域一个覆盖层，太多会拖慢整机。</summary>
        private const int MaxAreas = 8;
        private readonly Settings settings;
        private readonly float scale;
        private readonly List<SubtitleOverlay> overlays = new List<SubtitleOverlay>();
        private readonly List<Label> rowLabels = new List<Label>();
        private readonly List<string> rowKeys = new List<string>();
        private readonly NotifyIcon tray;
        private readonly System.Windows.Forms.Timer timer;
        private PaddleOcrEngine engine;
        private Session session;
        private bool busy;
        private bool exiting;
        private bool hotkeyRegistered;
        private bool initializing = true;
        private int translating;

        // 界面上“地址/模型/密钥”这三格同时只为一种方式服务，shownLocal 记录这三格当前代表哪一边
        // （本地或在线），切换方式时先把内容存回旧的一边。route 是三态：builtin / local / online。
        private bool shownLocal = true;
        // 界面上那三格当前属于哪条路线（切换过程中会和 this.route 短暂不同）
        private string shownRoute = "local";
        private string route = "local";
        private BuiltInModelService builtin;
        private string builtinUrl = "";
        private bool trayAvailable;
        private bool closeArmed;
        private System.Windows.Forms.Timer modelTimer;
        private bool modelLoading;
        private string lastModelQuery = "";
        private bool startupRefreshPending = true;
        private readonly List<string> localModelIds = new List<string>();
        private readonly List<string> onlineModelIds = new List<string>();

        // ---- 控件 ----
        private ComboBox modeBox;
        private TextBox addressBox;
        private ComboBox modelBox;
        private Button modelsButton;
        private Button refreshButton;
        private TextBox keyBox;
        private Button testButton;
        private ComboBox targetBox;
        private NumericUpDown intervalBox;
        private NumericUpDown fontBox;
        private NumericUpDown maskBox;
        private CheckBox followCheck;
        private ComboBox triggerBox;
        private ComboBox modifierBox;
        private ComboBox shortcutBox;
        private ComboBox engineBox;
        private ComboBox deviceBox;
        private CheckBox thinkCheck;
        private Label hintLabel;
        private Label statusLabel;
        private Label messageLabel;
        private Button pickButton;
        private Button clearButton;
        private Button startButton;
        private Button stopButton;
        private Button helpButton;
        private ToolStripMenuItem trayToggle;
        private ToolStripMenuItem trayCloseToTray;
        private ComboBox langBox;
        private Label titleLabel;
        private Label subtitleLabel;
        private Label msLabel;
        private Label fontLabel;
        private Label maskLabel;
        private Label langLabel;
        private ToolStripMenuItem trayShow;
        private ToolStripMenuItem trayPick;
        private ToolStripMenuItem trayExit;
        private bool applyingLanguage;
        private string reportedLang = "zh";

        /// <summary>每个字幕区一份独立状态：跟踪区域、判变历史、当前译文、自己的覆盖层。</summary>
        private sealed class Slot
        {
            public TrackedRegion Region;
            public SubtitleHistory History = new SubtitleHistory();
            public string Shown = "";
            public SubtitleOverlay Overlay;
        }

        private sealed class Session
        {
            public List<Slot> Slots = new List<Slot>();
            public CancellationTokenSource Cancellation = new CancellationTokenSource();
        }

        public ControlPanel()
        {
            this.settings = Settings.Load();
            UiText.Lang = this.settings.UiLang;
            this.reportedLang = UiText.Lang;
            this.scale = Math.Max(1F, Native.GetSystemDpi() / 96F);

            this.Text = UiText.T("屏幕字幕翻译 · PaddleOCR");
            this.Icon = AppIcon.Get();
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = PageColor;
            this.Font = this.MakeFont(13F, FontStyle.Regular);
            this.ClientSize = new Size(this.Scale(699), this.Scale(716));
            this.AutoScaleMode = AutoScaleMode.None;
            this.KeyPreview = true;

            this.timer = new System.Windows.Forms.Timer();
            this.timer.Interval = this.settings.UseOcr ? this.settings.OcrInterval : this.settings.ImageInterval;
            this.timer.Tick += this.OnTick;

            // 地址填完 0.9 秒没有继续输入，就自动去服务端把模型列表读回来。
            this.modelTimer = new System.Windows.Forms.Timer();
            this.modelTimer.Interval = 900;
            this.modelTimer.Tick += this.OnModelTimerTick;

            this.BuildUi();
            this.ApplySettingsToUi();
            this.UpdateRouteHint();
            this.UpdateStatus();
            this.UpdateButtons();
            this.FitLabel(this.subtitleLabel, 13F);
            this.FitLabel(this.messageLabel, 13F);
            // 首屏也要按语言刷一遍下拉项与复选框（BuildUi 里塞的是中文基准文案）
            this.ApplyUiLanguage();

            this.tray = this.BuildTray();
            this.initializing = false;
        }

        // ================= UI =================

        private int Scale(int value)
        {
            return (int)Math.Round(value * this.scale);
        }

        private Font MakeFont(float pixels, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", pixels * this.scale, style, GraphicsUnit.Pixel);
        }

        private void BuildUi()
        {
            this.SuspendLayout();

            this.titleLabel = this.MakeLabel("屏幕字幕翻译", 30F, FontStyle.Bold, InkColor);
            this.titleLabel.SetBounds(this.Scale(40), this.Scale(24), this.Scale(420), this.Scale(40));
            this.Controls.Add(this.titleLabel);

            // 右上角：界面语言选择（中文 / English），切换立即生效并记住
            this.langLabel = this.MakeLabel("语言", 13F, FontStyle.Regular, MutedColor);
            this.langLabel.SetBounds(this.Scale(468), this.Scale(28), this.Scale(64), this.Scale(24));
            this.langLabel.TextAlign = ContentAlignment.MiddleRight;
            this.Controls.Add(this.langLabel);
            this.langBox = this.MakeCombo(this.Scale(538), this.Scale(26), this.Scale(122), this.Scale(26), true);
            this.langBox.Items.AddRange(new object[] { "中文", "English" });
            this.langBox.SelectedIndex = UiText.Lang == "en" ? 1 : 0;
            this.langBox.SelectedIndexChanged += this.OnLanguageChanged;
            this.Controls.Add(this.langBox);

            this.subtitleLabel = this.MakeLabel("用 PaddleOCR 识别字幕区域，只把文字交给翻译模型，原位显示译文。", 13F, FontStyle.Regular, MutedColor);
            this.subtitleLabel.SetBounds(this.Scale(40), this.Scale(68), this.Scale(620), this.Scale(22));
            this.Controls.Add(this.subtitleLabel);

            Panel card = new Panel();
            card.SetBounds(this.Scale(32), this.Scale(100), this.Scale(635), this.Scale(424));
            card.BackColor = CardColor;
            this.Controls.Add(card);

            int labelX = this.Scale(16);
            int fieldX = this.Scale(120);
            int fieldW = this.Scale(380);
            int rowH = this.Scale(30);

            // 1 翻译方式
            int y = this.Scale(20);
            card.Controls.Add(this.RowLabel("翻译方式", labelX, y, rowH));
            this.modeBox = this.MakeCombo(fieldX, y, fieldW, rowH, true);
            this.modeBox.Items.AddRange(new object[]
            {
                "内置模型 · 随包推理（GPU / CPU）",
                "本地服务 · LM Studio / Ollama",
                "在线服务 · OpenAI 兼容"
            });
            this.modeBox.SelectedIndexChanged += this.OnModeChanged;
            card.Controls.Add(this.modeBox);

            // 2 API 地址
            y += this.Scale(40);
            card.Controls.Add(this.RowLabel("API 地址", labelX, y, rowH));
            this.addressBox = this.MakeText(fieldX, y, fieldW, rowH);
            this.addressBox.Leave += this.OnAddressLeave;
            this.addressBox.TextChanged += this.OnAddressChanged;
            card.Controls.Add(this.addressBox);

            // 3 模型 ID
            y += this.Scale(40);
            card.Controls.Add(this.RowLabel("模型 ID", labelX, y, rowH));
            this.modelBox = this.MakeCombo(fieldX, y, fieldW - this.Scale(96), rowH, false);
            card.Controls.Add(this.modelBox);
            // 刷新按钮占原来「读取/下载模型」的位置；下载/读取按钮右移一个身位（88 宽 + 8 间距）
            this.refreshButton = this.MakeButton("刷新模型", fieldX + fieldW - this.Scale(88), y, this.Scale(88), rowH, false);
            this.refreshButton.Click += this.OnRefreshModels;
            card.Controls.Add(this.refreshButton);
            this.modelsButton = this.MakeButton("下载模型", fieldX + fieldW + this.Scale(8), y, this.Scale(88), rowH, false);
            this.modelsButton.Click += this.OnReadModels;
            card.Controls.Add(this.modelsButton);

            // 4 API 密钥
            y += this.Scale(40);
            card.Controls.Add(this.RowLabel("API 密钥", labelX, y, rowH));
            this.keyBox = this.MakeText(fieldX, y, fieldW - this.Scale(96), rowH);
            this.keyBox.UseSystemPasswordChar = true;
            card.Controls.Add(this.keyBox);
            this.testButton = this.MakeButton("测试翻译", fieldX + fieldW - this.Scale(88), y, this.Scale(88), rowH, false);
            this.testButton.Click += this.OnTestApi;
            card.Controls.Add(this.testButton);

            // 5 译文语言
            y += this.Scale(40);
            card.Controls.Add(this.RowLabel("译文语言", labelX, y, rowH));
            this.targetBox = this.MakeCombo(fieldX, y, fieldW, rowH, true);
            foreach (string target in TargetNames)
            {
                this.targetBox.Items.Add(UiText.T(target));
            }
            card.Controls.Add(this.targetBox);

            // 6 请求间隔 / 字号 / 遮罩
            y += this.Scale(40);
            card.Controls.Add(this.RowLabel("请求间隔", labelX, y, rowH));
            this.intervalBox = this.MakeNumber(fieldX, y, this.Scale(88), rowH, 100, 10000, 50);
            card.Controls.Add(this.intervalBox);

            this.msLabel = this.MakeLabel("毫秒", 13F, FontStyle.Regular, MutedColor);
            this.msLabel.SetBounds(fieldX + this.Scale(94), y, this.Scale(36), rowH);
            this.msLabel.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(this.msLabel);

            this.fontLabel = this.MakeLabel("字幕字号", 13F, FontStyle.Regular, MutedColor);
            this.fontLabel.SetBounds(fieldX + this.Scale(132), y, this.Scale(68), rowH);
            this.fontLabel.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(this.fontLabel);

            this.fontBox = this.MakeNumber(fieldX + this.Scale(202), y, this.Scale(56), rowH, 8, 72, 1);
            card.Controls.Add(this.fontBox);

            this.maskLabel = this.MakeLabel("遮罩不透明度 %", 13F, FontStyle.Regular, MutedColor);
            this.maskLabel.SetBounds(fieldX + this.Scale(264), y, this.Scale(122), rowH);
            this.maskLabel.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.Add(this.maskLabel);

            this.maskBox = this.MakeNumber(fieldX + this.Scale(388), y, this.Scale(56), rowH, 0, 95, 5);
            card.Controls.Add(this.maskBox);

            // 7 跟随窗口
            y += this.Scale(40);
            this.followCheck = new CheckBox();
            this.followCheck.Text = "跟随选区所在窗口，切到其他窗口时暂停";
            this.followCheck.SetBounds(fieldX - this.Scale(12), y, this.Scale(420), rowH);
            this.followCheck.FlatStyle = FlatStyle.System;
            this.followCheck.ForeColor = InkColor;
            this.followCheck.Font = this.MakeFont(13F, FontStyle.Regular);
            this.followCheck.CheckedChanged += this.OnSettingChanged;
            card.Controls.Add(this.followCheck);

            // 8 触发模式
            y += this.Scale(40);
            card.Controls.Add(this.RowLabel("触发模式", labelX, y, rowH));
            this.triggerBox = this.MakeCombo(fieldX, y, this.Scale(150), rowH, true);
            this.triggerBox.Items.AddRange(new object[] { "自动翻译", "按快捷键" });
            this.triggerBox.SelectedIndexChanged += this.OnTriggerChanged;
            card.Controls.Add(this.triggerBox);

            this.modifierBox = this.MakeCombo(fieldX + this.Scale(158), y, this.Scale(130), rowH, true);
            this.modifierBox.Items.AddRange(new object[] { "无修饰键", "Ctrl", "Alt", "Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift" });
            this.modifierBox.SelectedIndexChanged += this.OnHotkeyChanged;
            card.Controls.Add(this.modifierBox);

            this.shortcutBox = this.MakeCombo(fieldX + this.Scale(296), y, this.Scale(84), rowH, true);
            for (int i = 1; i <= 12; i++)
            {
                this.shortcutBox.Items.Add("F" + i.ToString(CultureInfo.InvariantCulture));
            }
            this.shortcutBox.SelectedIndexChanged += this.OnHotkeyChanged;
            card.Controls.Add(this.shortcutBox);

            // 9 识别方式
            y += this.Scale(40);
            card.Controls.Add(this.RowLabel("识别方式", labelX, y, rowH));
            this.engineBox = this.MakeCombo(fieldX, y, this.Scale(300), rowH, true);
            this.engineBox.Items.AddRange(new object[] { "本机 OCR · PaddleOCR（中英日繁）", "视觉模式 · 直接发截图给模型" });
            this.engineBox.SelectedIndexChanged += this.OnEngineChanged;
            card.Controls.Add(this.engineBox);

            // 10 推理设备 / 禁止思考
            y += this.Scale(40);
            card.Controls.Add(this.RowLabel("推理设备", labelX, y, rowH));
            this.deviceBox = this.MakeCombo(fieldX, y, this.Scale(160), rowH, true);
            this.deviceBox.Items.AddRange(new object[] { "自动（有显卡用显卡）", "GPU · 显存推理", "CPU · 内存推理" });
            this.deviceBox.SelectedIndexChanged += this.OnDeviceChanged;
            card.Controls.Add(this.deviceBox);

            this.thinkCheck = new CheckBox();
            this.thinkCheck.Text = "禁止思考，直接出译文";
            this.thinkCheck.SetBounds(fieldX + this.Scale(172), y, this.Scale(300), rowH);
            this.thinkCheck.FlatStyle = FlatStyle.System;
            this.thinkCheck.ForeColor = InkColor;
            this.thinkCheck.Font = this.MakeFont(13F, FontStyle.Regular);
            this.thinkCheck.CheckedChanged += this.OnThinkChanged;
            card.Controls.Add(this.thinkCheck);

            this.hintLabel = this.MakeLabel("", 13F, FontStyle.Regular, MutedColor);
            this.hintLabel.SetBounds(this.Scale(40), this.Scale(536), this.Scale(620), this.Scale(24));
            this.Controls.Add(this.hintLabel);

            int buttonY = this.Scale(568);
            int buttonW = this.Scale(116);
            int buttonH = this.Scale(38);
            this.pickButton = this.MakeButton("框选字幕区", this.Scale(38), buttonY, buttonW, buttonH, false);
            this.pickButton.Click += this.OnPick;
            this.Controls.Add(this.pickButton);

            this.clearButton = this.MakeButton("清除区域", this.Scale(164), buttonY, buttonW, buttonH, false);
            this.clearButton.Click += this.OnClearAreas;
            this.Controls.Add(this.clearButton);

            this.startButton = this.MakeButton("开始翻译", this.Scale(290), buttonY, buttonW, buttonH, true);
            this.startButton.Click += this.OnStartClick;
            this.Controls.Add(this.startButton);

            this.stopButton = this.MakeButton("停止", this.Scale(416), buttonY, buttonW, buttonH, false);
            this.stopButton.Click += this.OnStopClick;
            this.Controls.Add(this.stopButton);

            this.helpButton = this.MakeButton("使用帮助", this.Scale(542), buttonY, buttonW, buttonH, false);
            this.helpButton.Click += this.OnHelp;
            this.Controls.Add(this.helpButton);

            this.statusLabel = this.MakeLabel("", 13F, FontStyle.Regular, InkColor);
            this.statusLabel.SetBounds(this.Scale(40), this.Scale(618), this.Scale(620), this.Scale(22));
            this.Controls.Add(this.statusLabel);

            this.messageLabel = this.MakeLabel("", 13F, FontStyle.Regular, LinkColor);
            this.messageLabel.SetBounds(this.Scale(40), this.Scale(646), this.Scale(620), this.Scale(44));
            this.Controls.Add(this.messageLabel);

            this.ResumeLayout(false);
        }

        private void OnLanguageChanged(object sender, EventArgs e)
        {
            if (this.applyingLanguage || this.initializing)
            {
                return;
            }
            string lang = this.langBox.SelectedIndex == 1 ? "en" : "zh";
            if (lang == this.reportedLang)
            {
                // 句柄创建时 ComboBox 会再抛一次 SelectedIndexChanged，这里按「已生效的语言」判重，
                // 免得启动时平白弹一句「界面语言已切换」
                return;
            }
            // 先把当前界面上的设置收回来（译文语言等仍是中文基准），再换语言重刷文案
            this.CollectSettings();
            UiText.Lang = lang;
            this.reportedLang = lang;
            this.settings.UiLang = lang;
            this.settings.Save();
            this.ApplyUiLanguage();
            this.Say(lang == "en" ? "Interface language: English." : "界面语言已切换为中文。", false);
        }

        /// <summary>把全部界面文案按当前语言重刷一遍；下拉项按索引保留用户选择。</summary>
        private void ApplyUiLanguage()
        {
            this.applyingLanguage = true;
            try
            {
                this.Text = UiText.T("屏幕字幕翻译 · PaddleOCR");
                this.titleLabel.Text = UiText.T("屏幕字幕翻译");
                this.subtitleLabel.Text = UiText.T("用 PaddleOCR 识别字幕区域，只把文字交给翻译模型，原位显示译文。");
                this.langLabel.Text = UiText.T("语言");
                this.msLabel.Text = UiText.T("毫秒");
                this.fontLabel.Text = UiText.T("字幕字号");
                this.maskLabel.Text = UiText.T("遮罩不透明度 %");
                for (int i = 0; i < this.rowLabels.Count && i < this.rowKeys.Count; i++)
                {
                    this.rowLabels[i].Text = UiText.T(this.rowKeys[i]);
                }

                this.RefreshComboItems(this.modeBox, new string[]
                {
                    "内置模型 · 随包推理（GPU / CPU）",
                    "本地服务 · LM Studio / Ollama",
                    "在线服务 · OpenAI 兼容"
                });
                this.RefreshComboItems(this.triggerBox, new string[] { "自动翻译", "按快捷键" });
                this.RefreshComboItems(this.modifierBox, new string[] { "无修饰键", "Ctrl", "Alt", "Shift", "Ctrl+Alt", "Ctrl+Shift", "Alt+Shift" });
                this.RefreshComboItems(this.engineBox, new string[] { "本机 OCR · PaddleOCR（中英日繁）", "视觉模式 · 直接发截图给模型" });
                this.RefreshComboItems(this.deviceBox, new string[] { "自动（有显卡用显卡）", "GPU · 显存推理", "CPU · 内存推理" });

                // 译文语言下拉：显示随界面语言，设置值仍是中文基准
                int targetIndex = this.targetBox.SelectedIndex;
                this.targetBox.Items.Clear();
                foreach (string target in TargetNames)
                {
                    this.targetBox.Items.Add(UiText.T(target));
                }
                this.targetBox.SelectedIndex = targetIndex >= 0 && targetIndex < TargetNames.Length ? targetIndex : 0;

                this.followCheck.Text = UiText.T("跟随选区所在窗口，切到其他窗口时暂停");
                this.thinkCheck.Text = UiText.T("禁止思考，直接出译文");
                this.refreshButton.Text = UiText.T("刷新模型");
                this.modelsButton.Text = UiText.T("下载模型");
                this.testButton.Text = UiText.T("测试翻译");
                this.pickButton.Text = UiText.T("框选字幕区");
                this.clearButton.Text = UiText.T("清除区域");
                this.startButton.Text = UiText.T("开始翻译");
                this.stopButton.Text = UiText.T("停止");
                this.helpButton.Text = UiText.T("使用帮助");

                if (this.tray != null)
                {
                    this.tray.Text = UiText.T("屏幕字幕翻译 · PaddleOCR");
                }
                if (this.trayShow != null)
                {
                    this.trayShow.Text = UiText.T("显示面板");
                }
                if (this.trayPick != null)
                {
                    this.trayPick.Text = UiText.T("框选字幕区");
                }
                if (this.trayCloseToTray != null)
                {
                    this.trayCloseToTray.Text = UiText.T("关闭窗口时缩到托盘");
                }
                if (this.trayExit != null)
                {
                    this.trayExit.Text = UiText.T("退出");
                }
                this.UpdateButtons();
                this.UpdateRouteHint();
                this.UpdateStatus();
                this.FitLabel(this.subtitleLabel, 13F);
                this.FitLabel(this.hintLabel, 13F);
                this.FitLabel(this.statusLabel, 13F);
                this.FitLabel(this.messageLabel, 13F);
            }
            finally
            {
                this.applyingLanguage = false;
            }
        }

        /// <summary>重填下拉项文案但保留当前选中索引，避免触发模式切换逻辑。</summary>
        private void RefreshComboItems(ComboBox box, string[] zhItems)
        {
            int index = box.SelectedIndex;
            box.Items.Clear();
            foreach (string item in zhItems)
            {
                box.Items.Add(UiText.T(item));
            }
            if (index >= 0 && index < zhItems.Length)
            {
                box.SelectedIndex = index;
            }
        }

        private Label RowLabel(string text, int x, int y, int height)
        {
            Label label = this.MakeLabel(text, 13F, FontStyle.Regular, MutedColor);
            label.SetBounds(x, y, this.Scale(96), height);
            label.TextAlign = ContentAlignment.MiddleLeft;
            // 记下中文基准文案，切换界面语言时按同一顺序重刷
            this.rowLabels.Add(label);
            this.rowKeys.Add(text);
            return label;
        }

        private Label MakeLabel(string text, float pixels, FontStyle style, Color color)
        {
            Label label = new Label();
            label.Text = UiText.T(text);
            label.Font = this.MakeFont(pixels, style);
            label.ForeColor = color;
            label.BackColor = Color.Transparent;
            label.AutoSize = false;
            return label;
        }

        private ComboBox MakeCombo(int x, int y, int w, int h, bool listOnly)
        {
            ComboBox box = new ComboBox();
            box.SetBounds(x, y, w, h);
            box.Font = this.MakeFont(13F, FontStyle.Regular);
            box.FlatStyle = FlatStyle.System;
            box.DropDownStyle = listOnly ? ComboBoxStyle.DropDownList : ComboBoxStyle.DropDown;
            return box;
        }

        private TextBox MakeText(int x, int y, int w, int h)
        {
            TextBox box = new TextBox();
            box.SetBounds(x, y, w, h);
            box.Font = this.MakeFont(13F, FontStyle.Regular);
            box.BorderStyle = BorderStyle.FixedSingle;
            box.BackColor = Color.White;
            return box;
        }

        private NumericUpDown MakeNumber(int x, int y, int w, int h, int min, int max, int step)
        {
            NumericUpDown box = new NumericUpDown();
            box.SetBounds(x, y, w, h + this.Scale(2));
            box.Font = this.MakeFont(13F, FontStyle.Regular);
            box.Minimum = min;
            box.Maximum = max;
            box.Increment = step;
            box.BorderStyle = BorderStyle.FixedSingle;
            box.ValueChanged += this.OnSettingChanged;
            return box;
        }

        private Button MakeButton(string text, int x, int y, int w, int h, bool primary)
        {
            Button button = new Button();
            button.Text = UiText.T(text);
            button.SetBounds(x, y, w, h);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Font = this.MakeFont(13F, FontStyle.Regular);
            button.BackColor = primary ? AccentColor : SoftColor;
            button.ForeColor = primary ? AccentText : InkColor;
            button.UseVisualStyleBackColor = false;
            return button;
        }

        private NotifyIcon BuildTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            this.trayToggle = new ToolStripMenuItem(UiText.T("开始翻译"));
            this.trayToggle.Click += this.OnTrayToggle;
            menu.Items.Add(this.trayToggle);
            this.trayShow = new ToolStripMenuItem(UiText.T("显示面板"));
            this.trayShow.Click += this.OnTrayShow;
            menu.Items.Add(this.trayShow);
            this.trayPick = new ToolStripMenuItem(UiText.T("框选字幕区"));
            this.trayPick.Click += this.OnPick;
            menu.Items.Add(this.trayPick);
            this.trayCloseToTray = new ToolStripMenuItem(UiText.T("关闭窗口时缩到托盘"));
            this.trayCloseToTray.CheckOnClick = true;
            this.trayCloseToTray.Checked = this.settings.CloseToTray;
            this.trayCloseToTray.Click += this.OnTrayCloseToTrayToggled;
            menu.Items.Add(this.trayCloseToTray);
            menu.Items.Add(new ToolStripSeparator());
            this.trayExit = new ToolStripMenuItem(UiText.T("退出"));
            this.trayExit.Click += this.OnTrayExit;
            menu.Items.Add(this.trayExit);

            NotifyIcon icon = new NotifyIcon();
            icon.Text = UiText.T("屏幕字幕翻译 · PaddleOCR");
            icon.Icon = AppIcon.Get();
            icon.ContextMenuStrip = menu;
            icon.Visible = true;
            icon.DoubleClick += this.OnTrayShow;
            return icon;
        }

        // ================= 设置同步 =================

        private void ApplySettingsToUi()
        {
            this.route = this.settings.Route;
            this.shownLocal = this.route == "local";
            this.modeBox.SelectedIndex = RouteIndex(this.route);
            this.PopulateRouteFields();
            this.deviceBox.SelectedIndex = DeviceIndex(this.settings.BuiltinDevice);
            this.thinkCheck.Checked = this.settings.NoThink;
            this.targetBox.SelectedIndex = TargetIndexOf(this.settings.Target);
            this.intervalBox.Value = Clamp(this.settings.OcrInterval, 100, 10000);
            this.fontBox.Value = Clamp(this.settings.FontSize, 8, 72);
            this.maskBox.Value = Clamp(this.settings.MaskPercent, 0, 95);
            this.followCheck.Checked = this.settings.FollowWindow;
            this.triggerBox.SelectedIndex = this.settings.Manual ? 1 : 0;
            this.modifierBox.SelectedIndex = Clamp(this.settings.ModifierIndex, 0, 6);
            this.shortcutBox.SelectedIndex = Clamp(this.settings.ShortcutKey - 0x70, 0, 11);
            this.engineBox.SelectedIndex = this.settings.UseOcr ? 0 : 1;
            this.ApplyTriggerEnabled();
            this.ApplyRouteEnabled();
        }

        /// <summary>译文语言的中文基准名列表：设置里始终存中文，界面显示随语言切换。</summary>
        private static readonly string[] TargetNames = new string[]
        {
            "简体中文", "繁体中文", "英语", "日语", "韩语", "法语",
            "德语", "俄语", "西班牙语", "葡萄牙语", "意大利语", "阿拉伯语"
        };

        private static string TargetNameOf(int index)
        {
            return index >= 0 && index < TargetNames.Length ? TargetNames[index] : TargetNames[0];
        }

        private static int TargetIndexOf(string name)
        {
            for (int i = 0; i < TargetNames.Length; i++)
            {
                if (TargetNames[i] == name)
                {
                    return i;
                }
            }
            return 0;
        }

        private static int RouteIndex(string route)
        {
            if (route == "builtin")
            {
                return 0;
            }
            return route == "online" ? 2 : 1;
        }

        private static string RouteOf(int index)
        {
            if (index == 0)
            {
                return "builtin";
            }
            return index == 2 ? "online" : "local";
        }

        private static int DeviceIndex(string device)
        {
            if (device == "gpu")
            {
                return 1;
            }
            return device == "cpu" ? 2 : 0;
        }

        private static string DeviceOf(int index)
        {
            if (index == 1)
            {
                return "gpu";
            }
            return index == 2 ? "cpu" : "auto";
        }

        /// <summary>内置模式下地址/密钥用不上，控件置灰避免误填。</summary>
        private void ApplyRouteEnabled()
        {
            bool builtin = this.route == "builtin";
            this.addressBox.Enabled = !builtin;
            this.keyBox.Enabled = !builtin;
            // 「下载模型」只对内置模型有意义；本地/在线用左边的『刷新模型』
            this.modelsButton.Visible = builtin;
            this.modelsButton.Text = UiText.T("下载模型");
            this.deviceBox.Enabled = builtin;
            this.thinkCheck.Enabled = true;
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }
            if (value > max)
            {
                return max;
            }
            return value;
        }

        private void CollectSettings()
        {
            if (this.initializing)
            {
                // 构建界面时控件会陆续触发 ValueChanged/SelectedIndexChanged，
                // 此时还没把用户配置写进控件，若回写就会把默认值当成用户设置。
                return;
            }
            this.route = RouteOf(this.modeBox.SelectedIndex);
            this.settings.Route = this.route;
            this.settings.Local = this.route == "local";
            this.SaveRouteFields(this.shownRoute);
            this.settings.BuiltinDevice = DeviceOf(this.deviceBox.SelectedIndex);
            this.settings.NoThink = this.thinkCheck.Checked;
            this.settings.Target = TargetNameOf(this.targetBox.SelectedIndex);
            this.settings.OcrInterval = (int)this.intervalBox.Value;
            this.settings.ImageInterval = Math.Max(60, (int)this.intervalBox.Value / 2);
            this.settings.FontSize = (int)this.fontBox.Value;
            this.settings.MaskPercent = (int)this.maskBox.Value;
            this.settings.FollowWindow = this.followCheck.Checked;
            this.settings.Manual = this.triggerBox.SelectedIndex == 1;
            this.settings.ModifierIndex = this.modifierBox.SelectedIndex;
            this.settings.ShortcutKey = 0x70 + this.shortcutBox.SelectedIndex;
            this.settings.UseOcr = this.engineBox.SelectedIndex == 0;
        }

        /// <summary>把界面上的地址/模型/密钥写回指定的一条路线。</summary>
        private void SaveRouteFields(string route)
        {
            string url = this.addressBox.Text == null ? "" : this.addressBox.Text.Trim();
            string model = this.modelBox.Text == null ? "" : this.modelBox.Text.Trim();
            string token = this.keyBox.Text == null ? "" : this.keyBox.Text;
            if (model.StartsWith("⬇", StringComparison.Ordinal))
            {
                // 下拉框里带 ⬇ 的是“还没下载”的占位项，不能当模型名存下来
                model = "";
            }
            if (route == "builtin")
            {
                this.settings.BuiltinModel = model;
                return;
            }
            if (route == "online")
            {
                this.settings.OnlineUrl = url;
                this.settings.OnlineModel = model;
                this.settings.OnlineToken = token;
                return;
            }
            this.settings.LocalUrl = url;
            this.settings.LocalModel = model;
            this.settings.LocalToken = token;
        }

        /// <summary>把当前方式的地址/模型/密钥装进界面，并带上该方式上次读取到的模型列表。</summary>
        private void PopulateRouteFields()
        {
            this.shownRoute = this.route;
            if (this.route == "builtin")
            {
                this.addressBox.Text = "";
                this.keyBox.Text = "";
                this.FillBuiltinModelBox(this.settings.BuiltinModel);
                return;
            }
            string url = this.settings.Url;
            if (url == null || url.Trim().Length == 0)
            {
                // 这一边还没填过地址：给个能直接用的默认值，别留空让人以为丢了配置
                url = this.route == "online" ? "https://api.openai.com/v1" : "http://127.0.0.1:1234/v1";
            }
            this.addressBox.Text = url;
            this.keyBox.Text = this.settings.Token;
            this.FillModelBox(this.settings.Model);
        }

        /// <summary>内置模型下拉：已下载的 gguf + 未下载预设（点了就下）。</summary>
        private void FillBuiltinModelBox(string model)
        {
            this.modelBox.Items.Clear();
            bool vision = !this.settings.UseOcr;
            List<string> files = vision ? ModelStore.ListVisionModels() : ModelStore.ListTextModels();
            foreach (string file in files)
            {
                this.modelBox.Items.Add(Path.GetFileName(file));
            }
            foreach (ModelPreset preset in ModelStore.Presets)
            {
                bool isVision = preset.Kind == ModelStore.KindVision;
                if (isVision != vision)
                {
                    continue;
                }
                if (!ModelStore.IsPresent(preset))
                {
                    this.modelBox.Items.Add("⬇ " + preset.DisplayName + "（" + preset.TotalText + "）");
                }
            }
            string text = model == null ? "" : model.Trim();
            if (text.Length > 0 && files.Count > 0)
            {
                // 配置里记的模型如果已经不在本地（换过文件/删掉了），就自动改用第一个真实存在的模型，
                // 免得界面显示一个不存在的文件名、实际却加载的是别的模型。
                bool exists = false;
                foreach (string file in files)
                {
                    if (string.Equals(Path.GetFileName(file), Path.GetFileName(text), StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    text = Path.GetFileName(files[0]);
                }
            }
            if (text.Length == 0 && files.Count > 0)
            {
                text = Path.GetFileName(files[0]);
            }
            this.modelBox.Text = text;
            if (text.Length == 0 && this.modelBox.Items.Count > 0)
            {
                // 本地一个模型都没有：默认选中第一行「⬇ 未下载预设」，让人一眼看到要下什么
                this.modelBox.SelectedIndex = 0;
            }
        }

        private void FillModelBox(string model)
        {
            List<string> ids = this.shownLocal ? this.localModelIds : this.onlineModelIds;
            this.modelBox.Items.Clear();
            foreach (string id in ids)
            {
                this.modelBox.Items.Add(id);
            }
            this.modelBox.Text = model == null ? "" : model;
        }

        private void UpdateRouteHint()
        {
            if (this.route == "builtin")
            {
                this.hintLabel.Text = this.settings.UseOcr
                    ? UiText.T("内置模型：OCR 在本机用 PaddleOCR，翻译也在本机用内置小模型，不上传任何内容。")
                    : UiText.T("内置模型 · 视觉模式：截图直接交给内置视觉模型，全程本机完成。");
                this.FitLabel(this.hintLabel, 13F);
                return;
            }
            if (this.settings.UseOcr)
            {
                this.hintLabel.Text = UiText.T("本机 OCR 识别选区，只把字幕文字发给所选服务；OCR 模型覆盖中/英/日/繁，自动判断语种。");
            }
            else
            {
                this.hintLabel.Text = UiText.T("视觉模式：把字幕截图直接发给视觉模型，由模型一边识别一边翻译。");
            }
            this.FitLabel(this.hintLabel, 13F);
        }

        private void UpdateStatus()
        {
            List<Rectangle> regions = this.settings.RegionList;
            if (regions.Count == 0)
            {
                this.statusLabel.Text = UiText.T("字幕区  尚未框选");
                this.FitLabel(this.statusLabel, 13F);
                return;
            }
            if (regions.Count == 1)
            {
                Rectangle r = regions[0];
                this.statusLabel.Text = string.Format(CultureInfo.InvariantCulture,
                    UiText.T("字幕区  {0} × {1} px     位置 {2}, {3}"), r.Width, r.Height, r.X, r.Y);
                this.FitLabel(this.statusLabel, 13F);
                return;
            }
            List<string> parts = new List<string>();
            foreach (Rectangle r in regions)
            {
                parts.Add(string.Format(CultureInfo.InvariantCulture, "{0}×{1}@{2},{3}", r.Width, r.Height, r.X, r.Y));
            }
            this.statusLabel.Text = string.Format(CultureInfo.InvariantCulture,
                UiText.T("字幕区  共 {0} 个：{1}"), regions.Count, string.Join("；", parts.ToArray()));
            this.FitLabel(this.statusLabel, 13F);
        }

        /// <summary>确保覆盖层数量够用（每个字幕区一个）。</summary>
        private void EnsureOverlays(int count)
        {
            while (this.overlays.Count < count)
            {
                this.overlays.Add(new SubtitleOverlay());
            }
        }

        private void HideOverlays()
        {
            foreach (SubtitleOverlay layer in this.overlays)
            {
                layer.Hide();
            }
        }

        private void UpdateButtons()
        {
            bool running = this.session != null;
            this.startButton.Enabled = !running;
            this.stopButton.Enabled = running;
            this.startButton.BackColor = running ? SoftColor : AccentColor;
            this.startButton.ForeColor = running ? MutedColor : AccentText;
            if (this.trayToggle != null)
            {
                this.trayToggle.Text = running ? UiText.T("停止翻译") : UiText.T("开始翻译");
            }
            if (this.clearButton != null)
            {
                this.clearButton.Enabled = this.settings.RegionList.Count > 0;
            }
        }

        /// <summary>标签放不下时逐步缩小字号，避免英文文案被截断（中文一般一次就过）。</summary>
        private void FitLabel(Label label, float pixels)
        {
            if (label == null)
            {
                return;
            }
            int maxWidth = label.Width - this.Scale(4);
            if (maxWidth <= 0)
            {
                return;
            }
            float size = pixels;
            while (size > 8F)
            {
                using (Font font = this.MakeFont(size, label.Font.Style))
                {
                    if (TextRenderer.MeasureText(label.Text == null ? "" : label.Text, font).Width <= maxWidth)
                    {
                        break;
                    }
                }
                size -= 0.5F;
            }
            label.Font = this.MakeFont(size, label.Font.Style);
        }
        private void Say(string text, bool error)
        {
            this.messageLabel.ForeColor = error ? Color.FromArgb(255, 176, 42, 42) : LinkColor;
            this.messageLabel.Text = UiText.T(text);
            this.FitLabel(this.messageLabel, 13F);
        }

        private void ApplyTriggerEnabled()
        {
            bool manual = this.triggerBox.SelectedIndex == 1;
            this.modifierBox.Enabled = manual;
            this.shortcutBox.Enabled = manual;
        }

        // ================= 事件 =================

        private void OnSettingChanged(object sender, EventArgs e)
        {
            if (this.initializing)
            {
                return;
            }
            this.CollectSettings();
            if (this.session != null)
            {
                this.timer.Interval = this.settings.UseOcr ? this.settings.OcrInterval : this.settings.ImageInterval;
            }
            this.RerenderIfPossible();
        }

        private void RerenderIfPossible()
        {
            if (this.session == null)
            {
                return;
            }
            List<Slot> slots = this.session.Slots;
            for (int i = 0; i < slots.Count; i++)
            {
                Slot slot = slots[i];
                if (slot.Overlay == null || slot.History.LastText.Length == 0)
                {
                    continue;
                }
                Rectangle r;
                if (!slot.Region.TryResolve(out r))
                {
                    continue;
                }
                slot.Overlay.Render(slot.History.LastText, r, this.settings.MaskPercent, this.settings.FontSize);
            }
        }

        private void OnModeChanged(object sender, EventArgs e)
        {
            string nowRoute = RouteOf(this.modeBox.SelectedIndex);
            if (this.initializing)
            {
                this.route = nowRoute;
                this.shownLocal = nowRoute == "local";
                return;
            }
            if (nowRoute == this.route)
            {
                return;
            }
            // 先把界面上这一套存回它所属的那条路线，再装载另一套，
            // 否则会把本地地址写进在线配置，用户每次切换都得重填。
            this.SaveRouteFields(this.shownRoute);
            string previous = this.route;
            this.route = nowRoute;
            this.shownLocal = nowRoute == "local";
            this.shownRoute = nowRoute;
            // 注意顺序：Route 必须先落进 settings，PopulateRouteFields 读
            // settings.Url / Model / Token 才会拿到新方式那一套。
            this.settings.Route = nowRoute;
            this.settings.Local = nowRoute == "local";
            this.ApplyRouteEnabled();
            this.PopulateRouteFields();
            this.settings.Save();
            if (previous == "builtin" && this.builtin != null)
            {
                // 离开内置模式就别占着显存了
                this.builtin.Stop();
                this.builtinUrl = "";
            }
            this.RefreshModelsQuiet();
            if (nowRoute == "builtin")
            {
                this.Say("已切到内置模型：首次使用会自动下载模型并在本机推理，不需要任何外部服务。", false);
            }
            else if (nowRoute == "local")
            {
                this.Say("已切到本地服务：请填本机回环地址，例如 http://127.0.0.1:1234/v1", false);
            }
            else
            {
                this.Say("已切到在线服务：请填写可公网访问的 /v1 地址与密钥", false);
            }
            if (this.session != null)
            {
                this.StopSession("翻译方式已改变，已停止。请重新点『开始翻译』。");
            }
        }

        private void OnEngineChanged(object sender, EventArgs e)
        {
            bool wasOcr = this.settings.UseOcr;
            this.CollectSettings();
            this.UpdateRouteHint();
            if (this.initializing)
            {
                return;
            }
            if (this.route == "builtin" && wasOcr != this.settings.UseOcr)
            {
                // 文字模型和视觉模型是两套文件，切换识别方式要换成对应的清单
                string keep = this.settings.BuiltinModel;
                this.FillBuiltinModelBox(keep);
                if (!string.IsNullOrEmpty(this.modelBox.Text) && this.modelBox.Text != keep)
                {
                    this.CollectSettings();
                }
                this.settings.Save();
                if (this.session != null && this.builtin != null)
                {
                    this.Say("识别方式已切换，重新加载内置模型…", false);
                    this.builtinUrl = "";
                    this.builtin.Stop();
                    this.StopSession("识别方式已改变，已停止。请重新点『开始翻译』。");
                }
            }
            if (this.session != null)
            {
                this.timer.Interval = this.settings.UseOcr ? this.settings.OcrInterval : this.settings.ImageInterval;
            }
        }

        private void OnTriggerChanged(object sender, EventArgs e)
        {
            this.CollectSettings();
            this.ApplyTriggerEnabled();
        }

        private void OnAddressLeave(object sender, EventArgs e)
        {
            this.CollectSettings();
        }

        private void OnDeviceChanged(object sender, EventArgs e)
        {
            if (this.initializing)
            {
                return;
            }
            this.CollectSettings();
            this.settings.Save();
            // 换设备意味着要换推理后端，正在跑就重启内置服务。
            if (this.session != null && this.route == "builtin")
            {
                this.Say("推理设备已改变，重新加载内置模型…", false);
                this.builtinUrl = "";
                this.builtin.Stop();
            }
        }

        private void OnThinkChanged(object sender, EventArgs e)
        {
            if (this.initializing)
            {
                return;
            }
            this.CollectSettings();
            this.settings.Save();
        }

        private void OnHotkeyChanged(object sender, EventArgs e)
        {
            this.CollectSettings();
            this.RegisterHotkey();
        }

        private void OnPick(object sender, EventArgs e)
        {
            bool wasRunning = this.session != null;
            if (this.settings.RegionList.Count >= MaxAreas)
            {
                this.Say(string.Format(CultureInfo.InvariantCulture,
                    UiText.T("最多支持 {0} 个字幕区，想再加请先点『清除区域』。"),
                    MaxAreas.ToString(CultureInfo.InvariantCulture)), true);
                return;
            }
            if (wasRunning)
            {
                this.StopSession("已暂停，正在框选新区域…");
            }
            this.Hide();
            Application.DoEvents();
            try
            {
                List<Rectangle> existing = this.settings.RegionList;
                Rectangle preselected = existing.Count > 0 ? existing[existing.Count - 1] : Rectangle.Empty;
                using (RegionPicker picker = new RegionPicker(preselected))
                {
                    DialogResult result = picker.ShowDialog(this);
                    Rectangle selected = picker.Selection;
                    if (result == DialogResult.OK && selected.Width >= 8 && selected.Height >= 8)
                    {
                        // 每次都「新增」一个区域，想清空请点『清除区域』
                        this.settings.AddRegion(selected);
                        this.settings.Save();
                        this.UpdateStatus();
                        int count = this.settings.RegionList.Count;
                        this.Say(string.Format(CultureInfo.InvariantCulture,
                            UiText.T("已添加字幕区，共 {0} 个；每个区域的译文会叠在它自己上方。点『开始翻译』开始。"),
                            count.ToString(CultureInfo.InvariantCulture)), false);
                    }
                }
            }
            finally
            {
                this.Show();
                this.Activate();
            }
        }

        private void OnClearAreas(object sender, EventArgs e)
        {
            if (this.settings.RegionList.Count == 0)
            {
                this.Say("还没有字幕区。", false);
                return;
            }
            bool wasRunning = this.session != null;
            if (wasRunning)
            {
                this.StopSession(null);
            }
            this.settings.ClearRegions();
            this.settings.Save();
            this.HideOverlays();
            this.UpdateStatus();
            this.UpdateButtons();
            this.Say("已清除全部字幕区，重新点『框选字幕区』即可再框。", false);
        }

        private void OnReadModels(object sender, EventArgs e)
        {
            this.CollectSettings();
            if (this.route != "builtin")
            {
                this.Say("本地/在线服务无需下载模型：点左边的『刷新模型』可重新读取服务端的模型列表。", false);
                return;
            }
            this.StartBuiltinDownload();
        }

        private static async Task<List<string>> RequestModels(TranslationClient client)
        {
            return await client.Models(CancellationToken.None).ConfigureAwait(true);
        }

        /// <summary>刷新当前模式下可选的模型：内置重扫本地模型目录，本地/在线向服务重新拉取清单。</summary>
        private async void OnRefreshModels(object sender, EventArgs e)
        {
            this.CollectSettings();
            if (this.route == "builtin")
            {
                string keep = this.modelBox.Text == null ? "" : this.modelBox.Text.Trim();
                this.FillBuiltinModelBox(keep);
                this.CollectSettings();
                this.settings.Save();
                int count = this.modelBox.Items.Count;
                this.Say(string.Format(CultureInfo.InvariantCulture,
                    UiText.T("已刷新本地模型列表：共 {0} 项可选。"),
                    count.ToString(CultureInfo.InvariantCulture)), false);
                return;
            }
            this.refreshButton.Enabled = false;
            this.Say("正在刷新模型列表…", false);
            try
            {
                using (TranslationClient client = new TranslationClient(this.RouteUrl, this.settings.Model, this.settings.Token, this.settings.Target, true, this.settings.NoThink))
                {
                    List<string> ids = await RequestModels(client);
                    if (ids.Count == 0)
                    {
                        this.Say("服务没有返回任何模型，请确认地址与密钥。", true);
                        return;
                    }
                    string current = this.modelBox.Text;
                    List<string> store = this.shownLocal ? this.localModelIds : this.onlineModelIds;
                    store.Clear();
                    foreach (string id in ids)
                    {
                        store.Add(id);
                    }
                    this.FillModelBox(current == null ? "" : current.Trim());
                    this.Say(string.Format(CultureInfo.InvariantCulture,
                        UiText.T("已刷新：读取到 {0} 个模型，可在下拉框里选。"),
                        ids.Count.ToString(CultureInfo.InvariantCulture)), false);
                }
            }
            catch (Exception ex)
            {
                this.Say(this.Friendly(ex), true);
            }
            finally
            {
                this.refreshButton.Enabled = true;
            }
        }

        // ---- 地址一改就自动把服务端模型读回来（不用再手动去终端里找名字） ----

        /// <summary>当前方式该连哪个地址：内置模型用运行时分配的本地端口。</summary>
        private string RouteUrl
        {
            get
            {
                if (this.route == "builtin")
                {
                    return this.builtinUrl.Length > 0 ? this.builtinUrl : "http://127.0.0.1:1234/v1";
                }
                return this.settings.Url;
            }
        }

        // ---- 内置模型：下载与启动 ----

        /// <summary>下载下拉框里选中的预设；当前模式的默认模型已在本地时点击不做任何事。</summary>
        private void StartBuiltinDownload()
        {
            string selected = this.modelBox.Text == null ? "" : this.modelBox.Text.Trim();
            ModelPreset target = null;
            foreach (ModelPreset preset in ModelStore.Presets)
            {
                bool nameHit = selected.Length > 0 && selected.IndexOf(preset.Name, StringComparison.Ordinal) >= 0;
                bool nameEnHit = selected.Length > 0 && preset.NameEn != null
                    && selected.IndexOf(preset.NameEn, StringComparison.OrdinalIgnoreCase) >= 0;
                if (nameHit || nameEnHit)
                {
                    target = preset;
                    break;
                }
            }
            if (target == null)
            {
                target = ModelStore.PresetFor(this.settings.UseOcr ? ModelStore.KindText : ModelStore.KindVision);
            }
            if (ModelStore.IsPresent(target))
            {
                // 默认模型已下载好：点击不再触发任何下载（以前会自动转去下载另一种模型）
                return;
            }
            ModelPreset job = target;
            this.modelsButton.Enabled = false;
            this.Say(string.Format(CultureInfo.InvariantCulture,
                UiText.T("开始下载 {0}（{1}）…"), job.DisplayName, job.TotalText), false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = null;
                try
                {
                    if (this.builtin == null)
                    {
                        this.builtin = this.CreateBuiltinService();
                    }
                    this.builtin.Download(job, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                try
                {
                    this.BeginInvoke(new MethodInvoker(delegate
                    {
                        this.modelsButton.Enabled = true;
                        if (error != null)
                        {
                            this.Say(UiText.T("下载失败：") + error, true);
                            return;
                        }
                        this.FillBuiltinModelBox(job.FileName);
                        this.CollectSettings();
                        this.settings.Save();
                        this.Say(string.Format(CultureInfo.InvariantCulture,
                            UiText.T("模型已就绪：{0}。点『开始翻译』即可用内置模型。"), job.DisplayName), false);
                    }));
                }
                catch
                {
                }
            });
        }

        private BuiltInModelService CreateBuiltinService()
        {
            BuiltInModelService service = new BuiltInModelService();
            service.Report = delegate(string text, string error)
            {
                try
                {
                    this.BeginInvoke(new MethodInvoker(delegate { this.Say(text, error != null); }));
                }
                catch
                {
                }
            };
            return service;
        }

        /// <summary>确保内置服务在跑；成功后在 UI 线程回调继续启动会话。</summary>
        private void EnsureBuiltinThenStart()
        {
            if (this.builtin == null)
            {
                this.builtin = this.CreateBuiltinService();
            }
            this.startButton.Enabled = false;
            this.Say("正在准备内置模型（首次使用会先下载）…", false);
            Settings snapshot = this.settings;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = null;
                try
                {
                    if (this.builtin.IsRunning && this.builtinUrl.Length > 0)
                    {
                        // 已在跑，直接复用
                    }
                    else
                    {
                        this.builtin.Ensure(snapshot, CancellationToken.None);
                    }
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                try
                {
                    this.BeginInvoke(new MethodInvoker(delegate
                    {
                        this.startButton.Enabled = this.session == null;
                        if (error != null)
                        {
                            this.Say(UiText.T("内置模型启动失败：") + error, true);
                            return;
                        }
                        this.builtinUrl = this.builtin.BaseUrl;
                        this.StartSessionCore();
                    }));
                }
                catch
                {
                }
            });
        }

        private void OnAddressChanged(object sender, EventArgs e)
        {
            if (this.initializing || this.modelTimer == null)
            {
                return;
            }
            if (this.startupRefreshPending)
            {
                return;
            }
            this.modelTimer.Stop();
            this.modelTimer.Start();
        }

        private void OnModelTimerTick(object sender, EventArgs e)
        {
            this.modelTimer.Stop();
            this.RefreshModelsQuiet();
        }

        /// <summary>
        /// 后台静默读取模型列表：失败只在状态栏轻提示，不弹错、不打断手写模型名。
        /// </summary>
        private void RefreshModelsQuiet()
        {
            if (this.initializing || this.modelLoading || this.route == "builtin")
            {
                return;
            }
            string url = this.addressBox.Text == null ? "" : this.addressBox.Text.Trim();
            if (url.Length == 0)
            {
                return;
            }
            string key = (this.shownLocal ? "L|" : "O|") + url;
            if (key == this.lastModelQuery)
            {
                return;
            }
            this.lastModelQuery = key;
            this.CollectSettings();
            string token = this.settings.Token;
            string model = this.settings.Model;
            string target = this.settings.Target;
            bool local = this.shownLocal;
            this.modelLoading = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> ids = null;
                string error = null;
                try
                {
                    using (TranslationClient client = new TranslationClient(url, model, token, target, true))
                    using (CancellationTokenSource cts = new CancellationTokenSource(8000))
                    {
                        ids = client.Models(cts.Token).GetAwaiter().GetResult();
                    }
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                try
                {
                    this.BeginInvoke(new MethodInvoker(delegate { this.OnModelsLoaded(ids, error, key, local); }));
                }
                catch
                {
                }
            });
        }

        /// <summary>自动填入时优先挑视觉模型（vl / vision），否则用第一个。</summary>
        private static string PreferredModel(List<string> ids)
        {
            foreach (string id in ids)
            {
                string lower = id.ToLowerInvariant();
                if (lower.Contains("vl") || lower.Contains("vision") || lower.Contains("omni"))
                {
                    return id;
                }
            }
            return ids[0];
        }

        private void OnModelsLoaded(List<string> ids, string error, string key, bool local)
        {
            this.modelLoading = false;
            if (key != this.lastModelQuery)
            {
                return;   // 地址已经被改过，这批结果作废
            }
            if (ids == null || ids.Count == 0)
            {
                this.lastModelQuery = "";   // 允许下次重试
                if (error != null)
                {
                    this.Say("没能读到模型列表，可手动填写模型名。", false);
                }
                return;
            }
            List<string> store = local ? this.localModelIds : this.onlineModelIds;
            store.Clear();
            foreach (string id in ids)
            {
                store.Add(id);
            }
            // 只有当前显示的还是这一套时才刷新下拉框，避免切走又被写回来
            if (local == this.shownLocal)
            {
                string current = this.modelBox.Text;
                this.FillModelBox(current == null ? "" : current.Trim());
                if ((this.modelBox.Text == null ? "" : this.modelBox.Text.Trim()).Length == 0)
                {
                    this.modelBox.Text = PreferredModel(ids);
                    this.CollectSettings();
                    this.settings.Save();
                }
            }
            this.Say(string.Format(CultureInfo.InvariantCulture,
                local ? UiText.T("已从本地服务读到 {0} 个模型，可在下拉框里选。")
                      : UiText.T("已从在线服务读到 {0} 个模型，可在下拉框里选。"),
                ids.Count.ToString(CultureInfo.InvariantCulture)), false);
        }

        private async void OnTestApi(object sender, EventArgs e)
        {
            this.CollectSettings();
            this.testButton.Enabled = false;
            this.Say("正在测试翻译…", false);
            try
            {
                using (TranslationClient client = new TranslationClient(this.RouteUrl, this.settings.Model, this.settings.Token, this.settings.Target, this.settings.UseOcr, this.settings.NoThink))
                {
                    string payload;
                    string sample;
                    if (this.settings.UseOcr)
                    {
                        sample = "こんにちは、今日はいい天気ですね。";
                        payload = sample;
                    }
                    else
                    {
                        sample = "画像";
                        payload = ImageInput.TestCard("The quick brown fox jumps over the lazy dog.");
                    }
                    string translation = await client.Translate(payload, CancellationToken.None);
                    if (translation.Length == 0)
                    {
                        this.Say(string.Format(CultureInfo.InvariantCulture,
                            UiText.T("模型返回了空译文（{0}），请检查模型是否正常。"), sample), true);
                    }
                    else
                    {
                        this.Say(UiText.T("测试通过 → ") + translation, false);
                    }
                }
            }
            catch (Exception ex)
            {
                this.Say(this.Friendly(ex), true);
            }
            finally
            {
                this.testButton.Enabled = true;
            }
        }

        private void OnStartClick(object sender, EventArgs e)
        {
            this.StartSession();
        }

        private void OnStopClick(object sender, EventArgs e)
        {
            this.StopSession("已停止。");
        }

        private void OnTrayToggle(object sender, EventArgs e)
        {
            if (this.session != null)
            {
                this.StopSession("已停止。");
            }
            else
            {
                this.StartSession();
            }
        }

        private void OnTrayCloseToTrayToggled(object sender, EventArgs e)
        {
            this.settings.CloseToTray = this.trayCloseToTray.Checked;
            this.settings.Save();
            this.Say(this.settings.CloseToTray
                ? "关闭窗口时会缩到托盘；要退出请用托盘菜单的『退出』。"
                : "关闭窗口时不再隐藏，直接退出程序。", false);
        }

        private void OnTrayShow(object sender, EventArgs e)
        {
            this.Show();
            this.WindowState = FormWindowState.Normal;
            this.Activate();
        }

        private void OnTrayExit(object sender, EventArgs e)
        {
            this.exiting = true;
            this.Close();
        }

        private void OnHelp(object sender, EventArgs e)
        {
            using (HelpForm form = new HelpForm())
            {
                form.ShowDialog(this);
            }
        }

        // ================= 会话主循环 =================

        private void StartSession()
        {
            this.CollectSettings();
            if (this.route == "builtin")
            {
                this.EnsureBuiltinThenStart();
                return;
            }
            this.StartSessionCore();
        }

        private void StartSessionCore()
        {
            Debug("StartSession 进入");
            this.CollectSettings();
            List<Rectangle> regions = this.settings.RegionList;
            Debug("StartSession 设置收集完成, 区域数=" + regions.Count.ToString(CultureInfo.InvariantCulture));
            if (regions.Count == 0)
            {
                this.Say("还没有选择字幕区，请先点『框选字幕区』。", true);
                return;
            }
            if (this.settings.UseOcr && this.engine == null)
            {
                try
                {
                    this.Say("正在加载 PaddleOCR 模型…", false);
                    Application.DoEvents();
                    string modelsRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models");
                    this.engine = new PaddleOcrEngine(modelsRoot, "zh", 0);
                }
                catch (Exception ex)
                {
                    this.Say(UiText.T("OCR 模型加载失败: ") + ex.Message, true);
                    return;
                }
            }

            this.settings.Save();
            this.EnsureOverlays(regions.Count);
            Session fresh = new Session();
            for (int i = 0; i < regions.Count; i++)
            {
                Slot slot = new Slot();
                slot.Region = TrackedRegion.FromAbsolute(regions[i], this.settings.FollowWindow);
                slot.Overlay = this.overlays[i];
                fresh.Slots.Add(slot);
            }
            this.session = fresh;
            this.timer.Interval = this.settings.UseOcr ? this.settings.OcrInterval : this.settings.ImageInterval;
            this.timer.Start();
            this.UpdateButtons();
            this.RegisterHotkey();
            string what = this.settings.UseOcr ? UiText.T("本机 OCR → 翻译服务") : UiText.T("截图直接发给视觉模型");
            this.Say(string.Format(CultureInfo.InvariantCulture,
                UiText.T("运行中（{0} 个字幕区）：{1}。"), regions.Count, what), false);
        }

        private void StopSession(string message)
        {
            this.timer.Stop();
            if (this.session != null)
            {
                try
                {
                    this.session.Cancellation.Cancel();
                }
                catch
                {
                }
                this.session = null;
            }
            this.HideOverlays();
            this.UpdateButtons();
            this.UnregisterHotkey();
            if (message != null)
            {
                this.Say(message, false);
            }
        }

        private async void OnTick(object sender, EventArgs e)
        {
            if (this.busy || this.session == null)
            {
                return;
            }
            Session current = this.session;
            if (this.settings.Manual)
            {
                return; // 手动模式只由快捷键触发
            }
            await this.StepAsync(current);
        }

        private async Task StepAsync(Session current)
        {
            this.busy = true;
            string failure = null;
            try
            {
                List<Slot> slots = current.Slots;
                for (int i = 0; i < slots.Count; i++)
                {
                    Slot slot = slots[i];
                    if (this.session != current)
                    {
                        return; // 会话已被替换，不再继续
                    }
                    try
                    {
                        await this.StepSlotAsync(current, slot);
                    }
                    catch (Exception ex)
                    {
                        // 单个区域出错不影响其它区域，只记下第一条提示
                        if (failure == null)
                        {
                            failure = this.Friendly(ex);
                        }
                    }
                }
            }
            finally
            {
                this.busy = false;
            }
            if (failure != null)
            {
                this.Say(failure, true);
            }
        }

        private async Task StepSlotAsync(Session current, Slot slot)
        {
            Rectangle region;
            if (!slot.Region.TryResolve(out region))
            {
                return;
            }
            if (this.settings.FollowWindow && !slot.Region.WindowActive)
            {
                return;
            }
            using (Bitmap frame = Native.Capture(region))
            {
                FrameMask mask = FrameMask.FromBitmap(frame, 48);
                Debug("抓帧 " + region.ToString() + " ink=" + mask.Ink.ToString(CultureInfo.InvariantCulture));
                if (mask.Ink == 0)
                {
                    if (slot.Shown.Length > 0)
                    {
                        slot.Shown = "";
                        slot.Overlay.Hide();
                    }
                    slot.History.Invalidate();
                    return;
                }
                string cached;
                bool need = slot.History.Observe(mask, out cached);
                if (!need)
                {
                    if (cached.Length > 0 && cached != slot.Shown)
                    {
                        slot.Shown = cached;
                        slot.Overlay.Render(cached, region, this.settings.MaskPercent, this.settings.FontSize);
                    }
                    return;
                }
                await this.TranslateFrameAsync(current, slot, frame, mask, region);
            }
        }

        private async Task TranslateFrameAsync(Session current, Slot slot, Bitmap frame, FrameMask mask, Rectangle region)
        {
            string source;
            string payload;
            if (this.settings.UseOcr)
            {
                source = await this.RunOcrAsync(frame, current);
                Debug("OCR 文本=[" + source + "]");
                if (source.Length == 0)
                {
                    if (slot.Shown.Length > 0)
                    {
                        slot.Shown = "";
                        slot.Overlay.Hide();
                    }
                    slot.History.Invalidate();
                    return;
                }
                payload = source;
            }
            else
            {
                source = "";
                payload = ImageInput.Encode(frame, 1280);
            }

            int ticket = Interlocked.Increment(ref this.translating);
            using (TranslationClient client = new TranslationClient(this.RouteUrl, this.settings.Model, this.settings.Token, this.settings.Target, this.settings.UseOcr, this.settings.NoThink))
            {
                string translation = await client.Translate(payload, current.Cancellation.Token);
                Debug("译文=[" + translation + "] ticket=" + ticket.ToString(CultureInfo.InvariantCulture) + "/" + this.translating.ToString(CultureInfo.InvariantCulture));
                if (ticket != this.translating)
                {
                    return; // 有更新的请求在后面，这次结果作废
                }
                if (translation.Length == 0)
                {
                    slot.History.Remember(mask, source, "");
                    if (slot.Shown.Length > 0)
                    {
                        slot.Shown = "";
                        slot.Overlay.Hide();
                    }
                    return;
                }
                slot.History.Remember(mask, source, translation);
                slot.Shown = translation;
                this.Say(this.settings.UseOcr
                    ? UiText.T("已翻译：") + Shorten(source, 30) + " → " + Shorten(translation, 30)
                    : UiText.T("已翻译：") + Shorten(translation, 60), false);
                Rectangle live;
                if (!slot.Region.TryResolve(out live))
                {
                    live = region;
                }
                slot.Overlay.Render(translation, live, this.settings.MaskPercent, this.settings.FontSize);
            }
        }

        private Task<string> RunOcrAsync(Bitmap frame, Session current)
        {
            BgrImage image = ImageOps.FromBitmap(frame);
            PaddleOcrEngine local = this.engine;
            TaskCompletionSource<string> tcs = new TaskCompletionSource<string>();
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    OcrResult result = local.Recognize(image);
                    tcs.TrySetResult(result.Text().Trim());
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            });
            return tcs.Task;
        }

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }
            string flat = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return flat.Length <= max ? flat : flat.Substring(0, max) + "…";
        }

        private string Friendly(Exception ex)
        {
            if (ex is OperationCanceledException || ex is TaskCanceledException)
            {
                return "请求已取消。";
            }
            System.Net.Http.HttpRequestException http = ex as System.Net.Http.HttpRequestException;
            if (http != null)
            {
                Exception inner = http.InnerException;
                string detail = inner != null ? inner.Message : http.Message;
                if (inner is System.Net.Sockets.SocketException)
                {
                    return string.Format(CultureInfo.InvariantCulture,
                        UiText.T("连不上翻译服务（{0}）。请检查地址、端口，以及服务是否已启动。"), detail);
                }
                return detail;
            }
            return ex.Message;
        }

        // ================= 热键 =================

        private uint ModifierFlags
        {
            get
            {
                switch (this.settings.ModifierIndex)
                {
                    case 1:
                        return Native.MOD_CONTROL;
                    case 2:
                        return Native.MOD_ALT;
                    case 3:
                        return Native.MOD_SHIFT;
                    case 4:
                        return Native.MOD_CONTROL | Native.MOD_ALT;
                    case 5:
                        return Native.MOD_CONTROL | Native.MOD_SHIFT;
                    case 6:
                        return Native.MOD_ALT | Native.MOD_SHIFT;
                    default:
                        return 0;
                }
            }
        }

        private void RegisterHotkey()
        {
            this.UnregisterHotkey();
            if (this.settings.ModifierIndex == 0 && this.settings.ShortcutKey == 0 && !this.settings.Manual)
            {
                // 没配置热键且非手动模式 → 不注册，避免抢占 F1
            }
            uint flags = this.ModifierFlags | Native.MOD_NOREPEAT;
            uint vk = (uint)this.settings.ShortcutKey;
            bool ok = Native.RegisterHotKey(this.Handle, 1, flags, vk);
            this.hotkeyRegistered = ok;
            if (!ok && this.settings.ModifierIndex > 0)
            {
                this.Say("快捷键被其它程序占用，请换一个组合。", true);
            }
        }

        private void UnregisterHotkey()
        {
            if (this.hotkeyRegistered)
            {
                Native.UnregisterHotKey(this.Handle, 1);
                this.hotkeyRegistered = false;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == 1)
            {
                this.OnHotkeyPressed();
                return;
            }
            base.WndProc(ref m);
        }

        private async void OnHotkeyPressed()
        {
            if (this.settings.Manual)
            {
                if (this.session == null)
                {
                    this.StartSession();
                    if (this.session == null)
                    {
                        return;
                    }
                }
                Session current = this.session;
                if (this.busy)
                {
                    return;
                }
                this.busy = true;
                try
                {
                    List<Slot> slots = current.Slots;
                    for (int i = 0; i < slots.Count; i++)
                    {
                        Slot slot = slots[i];
                        if (this.session != current)
                        {
                            break;
                        }
                        try
                        {
                            Rectangle region;
                            if (!slot.Region.TryResolve(out region))
                            {
                                continue;
                            }
                            using (Bitmap frame = Native.Capture(region))
                            {
                                FrameMask mask = FrameMask.FromBitmap(frame, 48);
                                if (mask.Ink == 0)
                                {
                                    slot.Shown = "";
                                    slot.Overlay.Hide();
                                    slot.History.Invalidate();
                                }
                                else
                                {
                                    await this.TranslateFrameAsync(current, slot, frame, mask, region);
                                }
                            }
                        }
                        catch (Exception slotError)
                        {
                            this.Say(this.Friendly(slotError), true);
                        }
                    }
                }
                finally
                {
                    this.busy = false;
                }
                return;
            }

            if (this.session == null)
            {
                this.StartSession();
            }
            else
            {
                this.StopSession("已停止（快捷键）。");
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Debug("OnHandleCreated, AutoStart=" + AutoStart.ToString());
            // ComboBox 在句柄创建时会把选中项重置成第 0 项并抛 SelectedIndexChanged；
            // 这里按配置重新摆正并屏蔽这次事件，否则英文界面会被悄悄拽回中文。
            this.applyingLanguage = true;
            try
            {
                this.langBox.SelectedIndex = UiText.Lang == "en" ? 1 : 0;
                this.reportedLang = UiText.Lang;
            }
            finally
            {
                this.applyingLanguage = false;
            }
            this.trayAvailable = TrayIconCheck.Available(this.Handle);
            Debug("托盘可用=" + this.trayAvailable.ToString());
            if (!this.trayAvailable && this.tray != null)
            {
                // 外壳拒绝登记图标时不要留下“假托盘”状态，否则用户点关闭后既看不见窗口也找不到图标。
                this.tray.Visible = false;
                this.trayCloseToTray.Checked = false;
                this.trayCloseToTray.Enabled = false;
            }
            this.RegisterHotkey();
            if (this.startupRefreshPending)
            {
                this.startupRefreshPending = false;
                // 启动后自动读一次模型列表：老版本就是“连上就能选模型”，不该让人手抄名字。
                this.BeginInvoke(new MethodInvoker(this.RefreshModelsQuiet));
            }
            if (AutoStart)
            {
                AutoStart = false;
                Debug("排队 AutoStart");
                this.BeginInvoke(new MethodInvoker(this.StartSessionForAuto));
            }
            if (!this.trayAvailable)
            {
                this.Say("系统托盘不可用（被系统拒绝登记图标），关闭窗口会最小化到任务栏。", true);
            }
        }

        internal static void Debug(string text)
        {
            if (!Verbose)
            {
                return;
            }
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug.log");
                File.AppendAllText(path, DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + text + Environment.NewLine, new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        /// <summary>命令行 --debug：把运行轨迹写进 debug.log。</summary>
        public static bool Verbose;

        /// <summary>命令行 --auto：启动后直接开始翻译。</summary>
        public static bool AutoStart;

        private void StartSessionForAuto()
        {
            this.StartSession();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!this.exiting && this.settings.CloseToTray && this.trayAvailable)
            {
                // 托盘图标确实存在时，才允许把窗口藏起来（原软件的行为）。
                e.Cancel = true;
                this.Hide();
                this.Say("已缩到托盘，仍在后台运行；托盘菜单里可以停止或退出。", false);
                if (this.tray != null)
                {
                    this.tray.ShowBalloonTip(1500, UiText.T("屏幕字幕翻译"), UiText.T("仍在后台运行：双击托盘图标可恢复，右键可退出。"), ToolTipIcon.Info);
                }
                return;
            }
            if (!this.exiting
                && e.CloseReason != CloseReason.WindowsShutDown
                && e.CloseReason != CloseReason.TaskManagerClosing
                && e.CloseReason != CloseReason.ApplicationExitCall)
            {
                // 托盘不可用（或被用户关掉缩托盘）时不能把窗口藏起来，
                // 否则窗口和托盘都找不到，程序等于失联：
                // 第一次关闭只最小化到任务栏并提示，第二次关闭才真正退出。
                if (!this.closeArmed)
                {
                    e.Cancel = true;
                    this.closeArmed = true;
                    this.WindowState = FormWindowState.Minimized;
                    this.Say(this.trayAvailable
                        ? "已最小化到任务栏；再关闭一次即退出程序。"
                        : "系统托盘不可用，已最小化到任务栏；再关闭一次即退出程序。", !this.trayAvailable);
                    return;
                }
            }
            this.StopSession(null);
            this.UnregisterHotkey();
            this.timer.Dispose();
            if (this.tray != null)
            {
                this.tray.Visible = false;
                this.tray.Dispose();
            }
            foreach (SubtitleOverlay layer in this.overlays)
            {
                layer.Dispose();
            }
            if (this.builtin != null)
            {
                this.builtin.Dispose();
                this.builtin = null;
            }
            if (this.engine != null)
            {
                this.engine.Dispose();
                this.engine = null;
            }
            this.settings.Save();
            base.OnFormClosing(e);
        }
    }
}
