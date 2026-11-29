using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PaddleOcr
{
    /// <summary>
    /// 只针对 PaddleOCR 3.x inference.yml 的极小 YAML 子集解析器。
    /// 需要处理的语法形态：
    ///   key: scalar             // resize_long: 960
    ///   key: "1./255."          // 带引号标量
    ///   key:                   // 块序列
    ///   - item
    ///   key: [a, b, c]          // 行内序列
    /// 不处理锚点/别名（&amp;id001 / *id001）——它们只出现在 Hpi 段，与推理无关。
    /// </summary>
    public static class YmlReader
    {
        public static string[] ReadLines(string path)
        {
            return File.ReadAllLines(path, Encoding.UTF8);
        }

        /// <summary>找到第一个 key: value 行并返回原始 value（去首尾空白）；没有则返回 null。</summary>
        public static string Scalar(string[] lines, string key)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                string text = lines[i].Trim();
                if (text.Length < key.Length + 1)
                {
                    continue;
                }
                if (!text.StartsWith(key + ":", StringComparison.Ordinal))
                {
                    continue;
                }
                string value = text.Substring(key.Length + 1).Trim();
                if (value.Length == 0)
                {
                    return string.Empty;
                }
                return Unquote(value);
            }
            return null;
        }

        /// <summary>读取 key 对应的序列：支持行内 [a, b] 与块序列（后续以 '-' 开头的行）。</summary>
        public static string[] Sequence(string[] lines, string key)
        {
            for (int i = 0; i < lines.Length; i++)
            {
                string text = lines[i].Trim();
                if (text.Length < key.Length + 1)
                {
                    continue;
                }
                if (!text.StartsWith(key + ":", StringComparison.Ordinal))
                {
                    continue;
                }
                string value = text.Substring(key.Length + 1).Trim();
                if (value.Length > 1 && value[0] == '[' && value[value.Length - 1] == ']')
                {
                    string inner = value.Substring(1, value.Length - 2);
                    string[] parts = inner.Split(',');
                    List<string> items = new List<string>();
                    for (int p = 0; p < parts.Length; p++)
                    {
                        items.Add(Unquote(parts[p].Trim()));
                    }
                    return items.ToArray();
                }
                // 块序列：紧随其后（允许空行）以 '-' 开头的行
                List<string> block = new List<string>();
                for (int j = i + 1; j < lines.Length; j++)
                {
                    string raw = lines[j];
                    string trimmed = raw.Trim();
                    if (trimmed.Length == 0)
                    {
                        continue;
                    }
                    if (trimmed[0] != '-')
                    {
                        break;
                    }
                    block.Add(DashItem(trimmed));
                }
                return block.ToArray();
            }
            return new string[0];
        }

        /// <summary>
        /// 取出 "- xxx" / "-" 之后的内容。注意：只能用"切掉一个空格"的方式，
        /// 不能用 TrimStart，否则会吃掉全角空格（字典第 0 项就是 U+3000）。
        /// </summary>
        private static string DashItem(string trimmed)
        {
            string rest = trimmed.Substring(1);
            if (rest.Length > 0 && rest[0] == ' ')
            {
                rest = rest.Substring(1);
            }
            return Unquote(rest);
        }

        public static string Unquote(string value)
        {
            if (value == null || value.Length < 2)
            {
                return value;
            }
            char first = value[0];
            char last = value[value.Length - 1];
            if (first != last)
            {
                return value;
            }
            if (first == '\'')
            {
                // YAML 单引号串：内部用 '' 表示一个单引号
                string inner = value.Substring(1, value.Length - 2);
                return inner.Replace("''", "'");
            }
            if (first == '"')
            {
                string inner = value.Substring(1, value.Length - 2);
                StringBuilder sb = new StringBuilder(inner.Length);
                for (int i = 0; i < inner.Length; i++)
                {
                    char c = inner[i];
                    if (c == '\\' && i + 1 < inner.Length)
                    {
                        char next = inner[i + 1];
                        if (next == '\\') { sb.Append('\\'); i++; continue; }
                        if (next == '"') { sb.Append('"'); i++; continue; }
                        if (next == 't') { sb.Append('\t'); i++; continue; }
                        if (next == 'n') { sb.Append('\n'); i++; continue; }
                    }
                    sb.Append(c);
                }
                return sb.ToString();
            }
            return value;
        }

        public static float Float(string[] lines, string key, float fallback)
        {
            string raw = Scalar(lines, key);
            if (raw == null || raw.Length == 0)
            {
                return fallback;
            }
            float value;
            if (ParseNumber(raw, out value))
            {
                return value;
            }
            return fallback;
        }

        public static int Int(string[] lines, string key, int fallback)
        {
            string raw = Scalar(lines, key);
            if (raw == null || raw.Length == 0)
            {
                return fallback;
            }
            int value;
            if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            return fallback;
        }

        public static float[] Floats(string[] lines, string key, float[] fallback)
        {
            string[] items = Sequence(lines, key);
            if (items.Length == 0)
            {
                return fallback;
            }
            float[] result = new float[items.Length];
            bool ok = true;
            for (int i = 0; i < items.Length; i++)
            {
                float value;
                if (ParseNumber(items[i], out value))
                {
                    result[i] = value;
                }
                else
                {
                    ok = false;
                    break;
                }
            }
            return ok ? result : fallback;
        }

        public static int[] Ints(string[] lines, string key, int[] fallback)
        {
            string[] items = Sequence(lines, key);
            if (items.Length == 0)
            {
                return fallback;
            }
            int[] result = new int[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                int value;
                if (!int.TryParse(items[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                {
                    return fallback;
                }
                result[i] = value;
            }
            return result;
        }

        /// <summary>支持 "0.485"、"1./255."、"1/255" 这类写法。</summary>
        public static bool ParseNumber(string raw, out float value)
        {
            value = 0f;
            if (raw == null)
            {
                return false;
            }
            string text = raw.Replace(" ", string.Empty).Replace("\t", string.Empty).Trim();
            if (text.Length == 0)
            {
                return false;
            }
            double parsed;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                value = (float)parsed;
                return true;
            }
            int slash = text.IndexOf('/');
            if (slash > 0 && slash < text.Length - 1)
            {
                string left = TrimDots(text.Substring(0, slash));
                string right = TrimDots(text.Substring(slash + 1));
                double numerator;
                double denominator;
                if (double.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out numerator)
                    && double.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out denominator)
                    && denominator != 0d)
                {
                    value = (float)(numerator / denominator);
                    return true;
                }
            }
            return false;
        }

        private static string TrimDots(string text)
        {
            return text.TrimEnd('.');
        }
    }

    /// <summary>DB 文本检测模型的配置（来自 det/inference.yml）。</summary>
    public sealed class DetConfig
    {
        public int ResizeLong;
        public string LimitType;
        public int MaxSideLimit;
        public float[] Mean;
        public float[] Std;
        public float Scale;
        public float Thresh;
        public float BoxThresh;
        public int MaxCandidates;
        public float UnclipRatio;

        public static DetConfig Load(string ymlPath)
        {
            string[] lines = YmlReader.ReadLines(ymlPath);
            DetConfig cfg = new DetConfig();
            cfg.ResizeLong = YmlReader.Int(lines, "resize_long", 960);
            string limitType = YmlReader.Scalar(lines, "limit_type");
            if (limitType != null && limitType.Trim().Equals("min", StringComparison.OrdinalIgnoreCase))
            {
                cfg.LimitType = "min";
            }
            else
            {
                cfg.LimitType = "max";
            }
            cfg.MaxSideLimit = YmlReader.Int(lines, "max_side_limit", 4000);
            cfg.Mean = YmlReader.Floats(lines, "mean", new float[] { 0.485f, 0.456f, 0.406f });
            cfg.Std = YmlReader.Floats(lines, "std", new float[] { 0.229f, 0.224f, 0.225f });
            cfg.Scale = YmlReader.Float(lines, "scale", 1f / 255f);
            cfg.Thresh = YmlReader.Float(lines, "thresh", 0.3f);
            cfg.BoxThresh = YmlReader.Float(lines, "box_thresh", 0.6f);
            cfg.MaxCandidates = YmlReader.Int(lines, "max_candidates", 1000);
            cfg.UnclipRatio = YmlReader.Float(lines, "unclip_ratio", 1.5f);
            return cfg;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "det: resize_long={0} limit_type={1} max_side_limit={2} thresh={3} box_thresh={4} unclip_ratio={5} max_candidates={6} scale={7}",
                ResizeLong, LimitType, MaxSideLimit, Thresh, BoxThresh, UnclipRatio, MaxCandidates, Scale);
        }
    }

    /// <summary>CTC 文本识别模型的配置（来自 rec/inference.yml）。</summary>
    public sealed class RecConfig
    {
        public int Channels;
        public int Height;
        public int BaseWidth;
        /// <summary>类别表：yml 的 character_dict 原样 + 末尾追加一个空格（与官方 JS/py 实现一致）。</summary>
        public string[] Chars;
        public float ScoreThresh;

        public static RecConfig Load(string ymlPath)
        {
            string[] lines = YmlReader.ReadLines(ymlPath);
            RecConfig cfg = new RecConfig();
            int[] shape = YmlReader.Ints(lines, "image_shape", new int[] { 3, 48, 320 });
            cfg.Channels = shape.Length > 0 ? shape[0] : 3;
            cfg.Height = shape.Length > 1 ? shape[1] : 48;
            cfg.BaseWidth = shape.Length > 2 ? shape[2] : 320;
            string[] dict = YmlReader.Sequence(lines, "character_dict");
            if (dict.Length == 0)
            {
                throw new InvalidDataException("rec/inference.yml 缺少 character_dict: " + ymlPath);
            }
            string[] chars = new string[dict.Length + 1];
            Array.Copy(dict, chars, dict.Length);
            chars[dict.Length] = " ";
            cfg.Chars = chars;
            cfg.ScoreThresh = YmlReader.Float(lines, "score_thresh", 0f);
            return cfg;
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "rec: image_shape=[{0},{1},{2}] chars={3} classes={4}",
                Channels, Height, BaseWidth, Chars.Length, Chars.Length + 1);
        }
    }
}
