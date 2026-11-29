using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;

namespace PaddleOcr
{
    /// <summary>
    /// P1 阶段的命令行验收工具：
    ///   ocrtest.exe &lt;图片&gt; [--region x,y,w,h] [--models 目录] [--lang zh|zh-Hant|en|ja]
    ///              [--json] [--repeat N] [--min-score s] [--save-crops 目录]
    /// 输出每行文本 + 置信度 + 外接框，以及 det / rec / total 耗时。
    /// </summary>
    public static class OcrTestTool
    {
        public static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            string imagePath = null;
            string modelsDir = null;
            string lang = "zh";
            string cropsDir = null;
            bool json = false;
            int repeat = 1;
    int threads = 0;
            float minScore = 0f;
            Rectangle region = Rectangle.Empty;

            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (arg == "--help" || arg == "-h" || arg == "/?")
                    {
                        PrintUsage();
                        return 0;
                    }
                    else if (arg == "--region")
                    {
                        string raw = Next(args, ref i, "--region");
                        region = ParseRect(raw);
                    }
                    else if (arg == "--models")
                    {
                        modelsDir = Next(args, ref i, "--models");
                    }
                    else if (arg == "--lang")
                    {
                        lang = Next(args, ref i, "--lang");
                    }
                    else if (arg == "--json")
                    {
                        json = true;
                    }
                    else if (arg == "--repeat")
                    {
                        repeat = int.Parse(Next(args, ref i, "--repeat"), CultureInfo.InvariantCulture);
                    }
                    else if (arg == "--threads")
    {
        threads = int.Parse(Next(args, ref i, "--threads"), CultureInfo.InvariantCulture);
    }
    else if (arg == "--min-score")
                    {
                        minScore = float.Parse(Next(args, ref i, "--min-score"), CultureInfo.InvariantCulture);
                    }
                    else if (arg == "--save-crops")
                    {
                        cropsDir = Next(args, ref i, "--save-crops");
                    }
                    else if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        throw new ArgumentException("未知选项: " + arg);
                    }
                    else if (imagePath == null)
                    {
                        imagePath = arg;
                    }
                    else
                    {
                        throw new ArgumentException("多余的参数: " + arg);
                    }
                }
                if (imagePath == null)
                {
                    PrintUsage();
                    return 2;
                }

                string resolvedModels = modelsDir != null ? modelsDir : FindModels(imagePath);
                if (resolvedModels == null)
                {
                    Console.Error.WriteLine("找不到 models 目录，请用 --models 指定（需包含 det/ 与 rec/）");
                    return 2;
                }

                BgrImage image;
                using (Bitmap bitmap = new Bitmap(imagePath))
                {
                    image = ImageOps.FromBitmap(bitmap);
                }
                if (region == Rectangle.Empty)
                {
                    region = new Rectangle(0, 0, image.Width, image.Height);
                }

                if (!json)
                {
                    Console.WriteLine("image   : " + imagePath);
                    Console.WriteLine("size    : {0}x{1}   region: {2},{3} {4}x{5}",
                        image.Width, image.Height, region.X, region.Y, region.Width, region.Height);
                    Console.WriteLine("models  : " + resolvedModels + "   lang: " + lang);
                }

                OcrResult result = null;
                DateTime loadStart = DateTime.UtcNow;
                using (PaddleOcrEngine engine = new PaddleOcrEngine(resolvedModels, lang, threads))
                {
                    double loadMs = (DateTime.UtcNow - loadStart).TotalMilliseconds;
                    if (!json)
                    {
                        Console.WriteLine("config  : " + engine.DetectorConfig);
                        Console.WriteLine("          " + engine.RecognizerConfig + "  (" + engine.RecognizerConfig.Chars.Length + " 字符)");
                        Console.WriteLine("load    : {0:F0} ms", loadMs);
                    }
                    int iterations = Math.Max(1, repeat);
                    double detSum = 0, recSum = 0, totalSum = 0;
                    for (int i = 0; i < iterations; i++)
                    {
                        result = engine.Recognize(image, region);
                        detSum += result.DetMs;
                        recSum += result.RecMs;
                        totalSum += result.TotalMs;
                    }
                    if (!json && iterations > 1)
                    {
                        Console.WriteLine("timing  : avg over {0} runs  det {1:F1} ms  rec {2:F1} ms  total {3:F1} ms",
                            iterations, detSum / iterations, recSum / iterations, totalSum / iterations);
                    }
                }

                // 过滤低分（结果已按 score_thresh 过滤空串）
                List<OcrLine> lines = new List<OcrLine>();
                for (int i = 0; i < result.Lines.Count; i++)
                {
                    if (minScore > 0f && result.Lines[i].Score < minScore)
                    {
                        continue;
                    }
                    lines.Add(result.Lines[i]);
                }

                if (cropsDir != null)
                {
                    SaveCrops(image, result, cropsDir);
                }

                if (json)
                {
                    Console.WriteLine(BuildJson(imagePath, image, region, result, lines, lang));
                }
                else
                {
                    Console.WriteLine("timing  : det {0:F1} ms  rec {1:F1} ms  total {2:F1} ms   lines {3}",
                        result.DetMs, result.RecMs, result.TotalMs, lines.Count);
                    Console.WriteLine();
                    for (int i = 0; i < lines.Count; i++)
                    {
                        OcrLine line = lines[i];
                        RectangleF box = line.Bounds();
                        Console.WriteLine("[{0}] score {1:F3}  box {2:F0},{3:F0} {4:F0}x{5:F0}  {6}",
                            i + 1, line.Score, box.X, box.Y, box.Width, box.Height, line.Text);
                    }
                    Console.WriteLine();
                    Console.WriteLine("---- text ----");
                    for (int i = 0; i < lines.Count; i++)
                    {
                        Console.WriteLine(lines[i].Text);
                    }
                }
                return lines.Count > 0 ? 0 : 3;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                Console.Error.WriteLine(ex.StackTrace);
                return 1;
            }
        }

        private static void SaveCrops(BgrImage image, OcrResult result, string dir)
        {
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            for (int i = 0; i < result.Lines.Count; i++)
            {
                OcrLine line = result.Lines[i];
                BgrImage crop = Geometry.CropByPoly(image, line.Poly);
                if (crop == null)
                {
                    continue;
                }
                string path = Path.Combine(dir, "line" + (i + 1).ToString("00") + ".png");
                using (Bitmap bitmap = ImageOps.ToBitmap(crop))
                {
                    bitmap.Save(path, ImageFormat.Png);
                }
            }
        }

        private static string BuildJson(string path, BgrImage image, Rectangle region, OcrResult result, List<OcrLine> lines, string lang)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('{');
            sb.Append("\"image\":\"").Append(Escape(Path.GetFileName(path))).Append("\",");
            sb.Append("\"width\":").Append(image.Width).Append(',');
            sb.Append("\"height\":").Append(image.Height).Append(',');
            sb.Append("\"region\":[").Append(region.X).Append(',').Append(region.Y).Append(',')
              .Append(region.Width).Append(',').Append(region.Height).Append("],");
            sb.Append("\"lang\":\"").Append(Escape(lang)).Append("\",");
            sb.Append("\"detMs\":").Append(result.DetMs.ToString("F1", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"recMs\":").Append(result.RecMs.ToString("F1", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"totalMs\":").Append(result.TotalMs.ToString("F1", CultureInfo.InvariantCulture)).Append(',');
            sb.Append("\"lines\":[");
            for (int i = 0; i < lines.Count; i++)
            {
                OcrLine line = lines[i];
                RectangleF box = line.Bounds();
                if (i > 0)
                {
                    sb.Append(',');
                }
                sb.Append("{\"text\":\"").Append(Escape(line.Text)).Append("\",");
                sb.Append("\"score\":").Append(line.Score.ToString("F4", CultureInfo.InvariantCulture)).Append(',');
                sb.Append("\"box\":[").Append(Format(box.X)).Append(',').Append(Format(box.Y)).Append(',')
                  .Append(Format(box.Width)).Append(',').Append(Format(box.Height)).Append("]}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string Format(float value)
        {
            return value.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static string Escape(string text)
        {
            if (text == null)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"' || c == '\\')
                {
                    sb.Append('\\').Append(c);
                }
                else if (c == '\n')
                {
                    sb.Append("\\n");
                }
                else if (c == '\r')
                {
                    sb.Append("\\r");
                }
                else if (c == '\t')
                {
                    sb.Append("\\t");
                }
                else if (c < ' ')
                {
                    sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string Next(string[] args, ref int index, string option)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException("选项缺少参数值: " + option);
            }
            index++;
            return args[index];
        }

        private static Rectangle ParseRect(string raw)
        {
            string[] parts = raw.Split(new char[] { ',', 'x', 'X' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4)
            {
                throw new ArgumentException("--region 需要 x,y,w,h 四个整数: " + raw);
            }
            int[] values = new int[4];
            for (int i = 0; i < 4; i++)
            {
                values[i] = int.Parse(parts[i].Trim(), CultureInfo.InvariantCulture);
            }
            return new Rectangle(values[0], values[1], values[2], values[3]);
        }

        /// <summary>从图片所在目录向上寻找 models 目录，其次找 exe 目录及其上级。</summary>
        private static string FindModels(string imagePath)
        {
            List<string> starts = new List<string>();
            try
            {
                string imageDir = Path.GetDirectoryName(Path.GetFullPath(imagePath));
                if (!string.IsNullOrEmpty(imageDir))
                {
                    starts.Add(imageDir);
                }
            }
            catch
            {
            }
            starts.Add(AppDomain.CurrentDomain.BaseDirectory);
            starts.Add(Directory.GetCurrentDirectory());

            for (int i = 0; i < starts.Count; i++)
            {
                string dir = starts[i];
                for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(dir); depth++)
                {
                    string candidate = Path.Combine(dir, "models");
                    if (Directory.Exists(Path.Combine(candidate, "det")) && Directory.Exists(Path.Combine(candidate, "rec")))
                    {
                        return candidate;
                    }
                    DirectoryInfo parent = Directory.GetParent(dir);
                    if (parent == null)
                    {
                        break;
                    }
                    dir = parent.FullName;
                }
            }
            return null;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("ocrtest - PaddleOCR (PP-OCRv5 ONNX) 命令行验收工具");
            Console.WriteLine();
            Console.WriteLine("用法: ocrtest.exe <图片路径> [选项]");
            Console.WriteLine();
            Console.WriteLine("  --region x,y,w,h   只识别该矩形区域（默认整图）");
            Console.WriteLine("  --models <目录>    模型目录，需含 det\\ 与 rec\\（默认自动查找 ..\\models）");
            Console.WriteLine("  --lang <代码>      zh | zh-Hant | en | ja（默认 zh）");
            Console.WriteLine("  --json             以 JSON 输出");
            Console.WriteLine("  --repeat N         重复 N 次，输出平均耗时");
    Console.WriteLine("  --threads N        推理线程数（默认 0 = CPU 核数-1）");
            Console.WriteLine("  --min-score <s>    只输出置信度 >= s 的行");
            Console.WriteLine("  --save-crops <目录> 把每行裁切图存成 PNG，便于核对");
            Console.WriteLine("  --help             显示本帮助");
            Console.WriteLine();
            Console.WriteLine("退出码: 0=有识别结果  3=无文本  1=错误  2=参数错误");
        }
    }
}
