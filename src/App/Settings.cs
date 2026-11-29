using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 应用设置。字段名与 ScreenSubtitle 2.6 的 settings.json 保持兼容，
    /// 便于沿用用户已有的配置；Token 用 DPAPI 加密后存盘。
    /// </summary>
    public sealed class Settings
    {
        public bool Local = true;                     // true = 本地（LM Studio 等），false = 在线
        public string Route = "local";                // builtin（内置模型）/ local（本地服务）/ online（在线服务）
        public string BuiltinModel = "";              // 内置模型文件名（models\llm 下）或绝对路径
        public string BuiltinDevice = "auto";          // auto（有显卡就用显卡）/ gpu / cpu
        public bool NoThink = true;                    // true = 禁止模型思考，直接出译文
        public string LocalUrl = "http://127.0.0.1:1234/v1";
        public string OnlineUrl = "https://api.openai.com/v1";
        public string LocalModel = "qwen/qwen3-vl-8b";
        public string OnlineModel = "gpt-4.1-mini";
        public string LocalToken = "";
        public string OnlineToken = "";
        public string Target = "简体中文";
        public bool UseOcr = true;                    // true = 本机 OCR（PaddleOCR），false = 视觉模式
        public string OcrLanguage = "auto";
        public bool Manual = false;                   // true = 按快捷键才翻译
        public int ModifierIndex = 0;                 // 0 无 / 1 Ctrl / 2 Alt / 3 Shift / 4 Ctrl+Alt ...
        public int ShortcutKey = 0x70;                // VK_F1
        public int MaskPercent = 40;
        public int OcrInterval = 400;
        public int ImageInterval = 200;
        public int FontSize = 21;
        public bool FollowWindow = true;
        public bool CloseToTray = true;                // true = 点关闭时缩到托盘；false = 直接退出
        public string UiLang = "zh";                   // 界面语言：zh（中文）/ en（English）
        public int X = 0;
        public int Y = 0;
        public int Width = 1035;
        public int Height = 130;

        /// <summary>全部字幕区；空表示还没框选过（回落到 X/Y/Width/Height）。</summary>
        public System.Collections.Generic.List<Area> Areas = new System.Collections.Generic.List<Area>();

        /// <summary>一个字幕区（序列化成 JSON 对象）。</summary>
        public sealed class Area
        {
            public int X;
            public int Y;
            public int Width;
            public int Height;

            public Area()
            {
            }

            public Area(int x, int y, int width, int height)
            {
                this.X = x;
                this.Y = y;
                this.Width = width;
                this.Height = height;
            }
        }

        private static string cachedPath;

        /// <summary>设置文件路径：优先放在程序目录（绿色免安装），不可写时退回用户目录。</summary>
        public static string FilePath
        {
            get
            {
                if (cachedPath != null)
                {
                    return cachedPath;
                }
                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                string portable = Path.Combine(appDir, "settings.json");
                try
                {
                    string probe = Path.Combine(appDir, ".write-test");
                    File.WriteAllText(probe, "1");
                    File.Delete(probe);
                    cachedPath = portable;
                    return cachedPath;
                }
                catch
                {
                    string dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "ScreenSubtitlePaddle");
                    Directory.CreateDirectory(dir);
                    cachedPath = Path.Combine(dir, "settings.json");
                    return cachedPath;
                }
            }
        }

        /// <summary>第一次运行时给一个贴近字幕位置的默认选区（屏幕下方居中）。</summary>
        private void ApplyDefaultRegion()
        {
            try
            {
                Rectangle area = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                this.Width = Math.Max(320, Math.Min(1035, area.Width - 80));
                this.Height = 130;
                this.X = area.X + (area.Width - this.Width) / 2;
                this.Y = area.Bottom - this.Height - 120;
            }
            catch
            {
                this.X = 0;
                this.Y = 0;
                this.Width = 1035;
                this.Height = 130;
            }
            if (this.Areas.Count == 0)
            {
                this.Areas.Add(new Area(this.X, this.Y, this.Width, this.Height));
            }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                string path = FilePath;
                if (!File.Exists(path))
                {
                    s.ApplyDefaultRegion();
                    return s;
                }
                string json = File.ReadAllText(path, Encoding.UTF8);
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> map = serializer.Deserialize<Dictionary<string, object>>(json);
                if (map == null)
                {
                    return s;
                }
                s.Local = GetBool(map, "Local", s.Local);
                s.Route = GetString(map, "Route", s.Local ? "local" : "online");
                if (s.Route != "builtin" && s.Route != "local" && s.Route != "online")
                {
                    s.Route = s.Local ? "local" : "online";
                }
                s.BuiltinModel = GetString(map, "BuiltinModel", s.BuiltinModel);
                s.BuiltinDevice = GetString(map, "BuiltinDevice", s.BuiltinDevice);
                if (s.BuiltinDevice != "auto" && s.BuiltinDevice != "gpu" && s.BuiltinDevice != "cpu")
                {
                    s.BuiltinDevice = "auto";
                }
                s.NoThink = GetBool(map, "NoThink", s.NoThink);
                s.Local = s.Route == "local";
                s.LocalUrl = GetString(map, "LocalUrl", s.LocalUrl);
                s.OnlineUrl = GetString(map, "OnlineUrl", s.OnlineUrl);
                s.LocalModel = GetString(map, "LocalModel", s.LocalModel);
                s.OnlineModel = GetString(map, "OnlineModel", s.OnlineModel);
                s.LocalToken = Decrypt(GetString(map, "LocalToken", ""));
                s.OnlineToken = Decrypt(GetString(map, "OnlineToken", ""));
                s.Target = GetString(map, "Target", s.Target);
                s.UseOcr = GetBool(map, "UseOcr", s.UseOcr);
                s.OcrLanguage = GetString(map, "OcrLanguage", s.OcrLanguage);
                s.Manual = GetBool(map, "Manual", s.Manual);
                s.ModifierIndex = GetInt(map, "ModifierIndex", s.ModifierIndex);
                s.ShortcutKey = GetInt(map, "ShortcutKey", s.ShortcutKey);
                s.MaskPercent = Math.Max(0, Math.Min(95, GetInt(map, "MaskPercent", s.MaskPercent)));
                s.OcrInterval = Math.Max(100, GetInt(map, "OcrInterval", s.OcrInterval));
                s.ImageInterval = Math.Max(60, GetInt(map, "ImageInterval", s.ImageInterval));
                s.FontSize = Math.Max(8, Math.Min(72, GetInt(map, "FontSize", s.FontSize)));
                s.FollowWindow = GetBool(map, "FollowWindow", s.FollowWindow);
                s.CloseToTray = GetBool(map, "CloseToTray", s.CloseToTray);
                s.UiLang = GetString(map, "UiLang", s.UiLang);
                if (s.UiLang != "zh" && s.UiLang != "en")
                {
                    s.UiLang = "zh";
                }
                s.X = GetInt(map, "X", s.X);
                s.Y = GetInt(map, "Y", s.Y);
                s.Width = Math.Max(16, GetInt(map, "Width", s.Width));
                s.Height = Math.Max(16, GetInt(map, "Height", s.Height));
                s.Areas.Clear();
                object areasObj;
                if (map.TryGetValue("Areas", out areasObj) && areasObj != null)
                {
                    System.Collections.IList raw = areasObj as System.Collections.IList;
                    if (raw != null)
                    {
                        foreach (object item in raw)
                        {
                            Dictionary<string, object> one = item as Dictionary<string, object>;
                            if (one == null)
                            {
                                continue;
                            }
                            int w = GetInt(one, "Width", 0);
                            int h = GetInt(one, "Height", 0);
                            if (w < 8 || h < 8)
                            {
                                continue;
                            }
                            s.Areas.Add(new Area(GetInt(one, "X", 0), GetInt(one, "Y", 0), w, h));
                        }
                    }
                }
            }
            catch
            {
                // 配置损坏时用默认值继续，避免软件打不开
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Dictionary<string, object> map = new Dictionary<string, object>();
                map["Local"] = this.Local;
                map["Route"] = this.Route;
                map["BuiltinModel"] = this.BuiltinModel;
                map["BuiltinDevice"] = this.BuiltinDevice;
                map["NoThink"] = this.NoThink;
                map["LocalUrl"] = this.LocalUrl;
                map["OnlineUrl"] = this.OnlineUrl;
                map["LocalModel"] = this.LocalModel;
                map["OnlineModel"] = this.OnlineModel;
                map["LocalToken"] = Encrypt(this.LocalToken);
                map["OnlineToken"] = Encrypt(this.OnlineToken);
                map["Target"] = this.Target;
                map["UseOcr"] = this.UseOcr;
                map["OcrLanguage"] = this.OcrLanguage;
                map["Manual"] = this.Manual;
                map["ModifierIndex"] = this.ModifierIndex;
                map["ShortcutKey"] = this.ShortcutKey;
                map["MaskPercent"] = this.MaskPercent;
                map["OcrInterval"] = this.OcrInterval;
                map["ImageInterval"] = this.ImageInterval;
                map["FontSize"] = this.FontSize;
                map["FollowWindow"] = this.FollowWindow;
                map["CloseToTray"] = this.CloseToTray;
                map["UiLang"] = this.UiLang;
                map["X"] = this.X;
                map["Y"] = this.Y;
                map["Width"] = this.Width;
                map["Height"] = this.Height;
                System.Collections.Generic.List<Dictionary<string, object>> areaMaps =
                    new System.Collections.Generic.List<Dictionary<string, object>>();
                foreach (Area area in this.Areas)
                {
                    Dictionary<string, object> one = new Dictionary<string, object>();
                    one["X"] = area.X;
                    one["Y"] = area.Y;
                    one["Width"] = area.Width;
                    one["Height"] = area.Height;
                    areaMaps.Add(one);
                }
                map["Areas"] = areaMaps;

                JavaScriptSerializer serializer = new JavaScriptSerializer();
                string json = serializer.Serialize(map);
                string path = FilePath;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
                File.Move(tmp, path);
            }
            catch
            {
            }
        }

        public System.Drawing.Rectangle Region
        {
            get
            {
                System.Collections.Generic.List<System.Drawing.Rectangle> list = this.RegionList;
                return list.Count > 0 ? list[0] : new System.Drawing.Rectangle(0, 0, 0, 0);
            }
        }

        /// <summary>全部字幕区（第一条就是旧版的 X/Y/Width/Height）。</summary>
        public System.Collections.Generic.List<System.Drawing.Rectangle> RegionList
        {
            get
            {
                System.Collections.Generic.List<System.Drawing.Rectangle> list =
                    new System.Collections.Generic.List<System.Drawing.Rectangle>();
                foreach (Area area in this.Areas)
                {
                    if (area != null && area.Width >= 8 && area.Height >= 8)
                    {
                        list.Add(new System.Drawing.Rectangle(area.X, area.Y, area.Width, area.Height));
                    }
                }
                if (list.Count == 0 && this.Width >= 8 && this.Height >= 8)
                {
                    list.Add(new System.Drawing.Rectangle(this.X, this.Y, this.Width, this.Height));
                }
                return list;
            }
        }

        /// <summary>替换全部字幕区（写第一区到 X/Y/Width/Height 以兼容旧配置）。</summary>
        public void SetRegions(System.Collections.Generic.IList<System.Drawing.Rectangle> regions)
        {
            this.Areas.Clear();
            foreach (System.Drawing.Rectangle r in regions)
            {
                this.Areas.Add(new Area(r.X, r.Y, r.Width, r.Height));
            }
            this.SyncFirst();
        }

        public void SetRegion(System.Drawing.Rectangle r)
        {
            this.Areas.Clear();
            this.Areas.Add(new Area(r.X, r.Y, r.Width, r.Height));
            this.SyncFirst();
        }

        public void AddRegion(System.Drawing.Rectangle r)
        {
            this.Areas.Add(new Area(r.X, r.Y, r.Width, r.Height));
            this.SyncFirst();
        }

        public void ClearRegions()
        {
            this.Areas.Clear();
            this.X = 0;
            this.Y = 0;
            this.Width = 0;
            this.Height = 0;
        }

        private void SyncFirst()
        {
            if (this.Areas.Count > 0)
            {
                this.X = this.Areas[0].X;
                this.Y = this.Areas[0].Y;
                this.Width = this.Areas[0].Width;
                this.Height = this.Areas[0].Height;
            }
        }

        public string Url
        {
            get
            {
                if (this.Route == "builtin")
                {
                    return "";   // 内置模型的地址是运行时分配的，由 ControlPanel 填
                }
                return this.Route == "online" ? this.OnlineUrl : this.LocalUrl;
            }
        }

        public string Model
        {
            get
            {
                if (this.Route == "builtin")
                {
                    return this.BuiltinModel;
                }
                return this.Route == "online" ? this.OnlineModel : this.LocalModel;
            }
        }

        public string Token
        {
            get
            {
                if (this.Route == "builtin")
                {
                    return "";
                }
                return this.Route == "online" ? this.OnlineToken : this.LocalToken;
            }
        }

        // ---- DPAPI ----

        private static byte[] Entropy
        {
            get { return Encoding.UTF8.GetBytes("ScreenSubtitlePaddle.v1"); }
        }

        public static string Encrypt(string plain)
        {
            if (string.IsNullOrEmpty(plain))
            {
                return "";
            }
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(plain);
                byte[] cipher = ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
                return "dpapi:" + Convert.ToBase64String(cipher);
            }
            catch
            {
                return "";
            }
        }

        public static string Decrypt(string stored)
        {
            if (string.IsNullOrEmpty(stored))
            {
                return "";
            }
            if (!stored.StartsWith("dpapi:", StringComparison.Ordinal))
            {
                return stored; // 兼容明文（旧配置或用户手改）
            }
            try
            {
                byte[] cipher = Convert.FromBase64String(stored.Substring(6));
                byte[] data = ProtectedData.Unprotect(cipher, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch
            {
                return "";
            }
        }

        // ---- JSON 取值辅助 ----

        private static string GetString(Dictionary<string, object> map, string key, string fallback)
        {
            object v;
            if (map.TryGetValue(key, out v) && v != null)
            {
                return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
            return fallback;
        }

        private static bool GetBool(Dictionary<string, object> map, string key, bool fallback)
        {
            object v;
            if (map.TryGetValue(key, out v) && v != null)
            {
                if (v is bool)
                {
                    return (bool)v;
                }
                bool parsed;
                if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out parsed))
                {
                    return parsed;
                }
            }
            return fallback;
        }

        private static int GetInt(Dictionary<string, object> map, string key, int fallback)
        {
            object v;
            if (map.TryGetValue(key, out v) && v != null)
            {
                int parsed;
                if (v is int)
                {
                    return (int)v;
                }
                if (int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    return parsed;
                }
            }
            return fallback;
        }
    }
}
