using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;

namespace PaddleOcr
{
    /// <summary>一次 OCR 的完整结果。</summary>
    public sealed class OcrResult
    {
        public int Width;
        public int Height;
        public List<OcrLine> Lines = new List<OcrLine>();
        public double DetMs;
        public double RecMs;
        public double TotalMs;

        /// <summary>按检测顺序把各行拼成一段文本（行间用 \n）。</summary>
        public string Text()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < this.Lines.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append('\n');
                }
                sb.Append(this.Lines[i].Text);
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// PaddleOCR 3.x（PP-OCRv5）ONNX 引擎门面：
    /// det + rec 两个模型常驻内存，Recognize(BgrImage) 一次完成"检测 -> 裁切 -> 识别"。
    /// 同一份 PP-OCRv5_mobile_rec 覆盖 简体中文 / 繁体中文 / 英文 / 日文 / 中文拼音。
    /// </summary>
    public sealed class PaddleOcrEngine : IDisposable
    {
        private readonly TextDetector detector;
        private readonly TextRecognizer recognizer;
        private readonly string modelsRoot;
        private readonly string language;
        private readonly int batchSize;

        public PaddleOcrEngine(string modelsRoot, string language, int threads)
        {
            this.modelsRoot = modelsRoot;
            this.language = string.IsNullOrEmpty(language) ? "zh" : language;
            this.batchSize = 6;

            string detDir = Path.Combine(modelsRoot, "det");
            string recDir = ResolveRecDir(modelsRoot, this.language);
            string detModel = Path.Combine(detDir, "inference.onnx");
            string detYml = Path.Combine(detDir, "inference.yml");
            string recModel = Path.Combine(recDir, "inference.onnx");
            string recYml = Path.Combine(recDir, "inference.yml");
            Require(detModel);
            Require(detYml);
            Require(recModel);
            Require(recYml);

            DetConfig detConfig = DetConfig.Load(detYml);
            RecConfig recConfig = RecConfig.Load(recYml);
            this.detector = new TextDetector(detModel, detConfig, threads);
            this.recognizer = new TextRecognizer(recModel, recConfig, threads);
        }

        public string Language
        {
            get { return this.language; }
        }

        public string ModelsRoot
        {
            get { return this.modelsRoot; }
        }

        public DetConfig DetectorConfig
        {
            get { return this.detector.Config; }
        }

        public RecConfig RecognizerConfig
        {
            get { return this.recognizer.Config; }
        }

        /// <summary>语言代码 -> 识别模型子目录。缺省模型（rec）覆盖 zh / zh-Hant / en / ja。</summary>
        public static string ResolveRecDir(string modelsRoot, string language)
        {
            string lang = language == null ? "zh" : language.Trim();
            if (lang.Equals("zh", StringComparison.OrdinalIgnoreCase)
                || lang.Equals("zh-Hans", StringComparison.OrdinalIgnoreCase)
                || lang.Equals("zh-Hant", StringComparison.OrdinalIgnoreCase)
                || lang.Equals("en", StringComparison.OrdinalIgnoreCase)
                || lang.Equals("ja", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(modelsRoot, "rec");
            }
            string candidate = Path.Combine(modelsRoot, "rec-" + lang.ToLowerInvariant());
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
            return Path.Combine(modelsRoot, "rec");
        }

        private static void Require(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("缺少模型文件: " + path, path);
            }
        }

        public OcrResult Recognize(BgrImage image)
        {
            return this.Recognize(image, new Rectangle(0, 0, image.Width, image.Height));
        }

        public OcrResult Recognize(BgrImage full, Rectangle region)
        {
            if (full == null)
            {
                throw new ArgumentNullException("full");
            }
            Rectangle clipped = Rectangle.Intersect(region, new Rectangle(0, 0, full.Width, full.Height));
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                throw new ArgumentException("识别区域为空或超出图像范围: " + region);
            }
            BgrImage image = Crop(full, clipped);

            OcrResult result = new OcrResult();
            result.Width = image.Width;
            result.Height = image.Height;
            Stopwatch total = Stopwatch.StartNew();

            Stopwatch detWatch = Stopwatch.StartNew();
            List<DetBox> boxes = this.detector.Detect(image);
            detWatch.Stop();
            result.DetMs = detWatch.Elapsed.TotalMilliseconds;

            Stopwatch recWatch = Stopwatch.StartNew();
            List<BgrImage> crops = new List<BgrImage>(boxes.Count);
            List<DetBox> keptBoxes = new List<DetBox>(boxes.Count);
            for (int i = 0; i < boxes.Count; i++)
            {
                BgrImage crop = Geometry.CropByPoly(image, boxes[i].Poly);
                if (crop == null || crop.Width < 2 || crop.Height < 2)
                {
                    continue;
                }
                crops.Add(crop);
                keptBoxes.Add(boxes[i]);
            }
            List<OcrLine> recognized = this.recognizer.Recognize(crops, this.batchSize);
            recWatch.Stop();
            result.RecMs = recWatch.Elapsed.TotalMilliseconds;

            float minScore = this.recognizer.Config.ScoreThresh;
            for (int i = 0; i < recognized.Count; i++)
            {
                OcrLine line = recognized[i];
                if (line == null)
                {
                    continue;
                }
                if (line.Text == null || line.Text.Length == 0)
                {
                    continue;
                }
                if (line.Score < minScore)
                {
                    continue;
                }
                line.Poly = keptBoxes[i].Poly;
                result.Lines.Add(line);
            }
            total.Stop();
            result.TotalMs = total.Elapsed.TotalMilliseconds;
            return result;
        }

        private static BgrImage Crop(BgrImage source, Rectangle region)
        {
            if (region.X == 0 && region.Y == 0 && region.Width == source.Width && region.Height == source.Height)
            {
                return source;
            }
            BgrImage result = new BgrImage(region.Width, region.Height);
            for (int y = 0; y < region.Height; y++)
            {
                int srcOffset = ((region.Y + y) * source.Width + region.X) * 3;
                Buffer.BlockCopy(source.Data, srcOffset, result.Data, y * region.Width * 3, region.Width * 3);
            }
            return result;
        }

        public void Dispose()
        {
            this.detector.Dispose();
            this.recognizer.Dispose();
        }
    }
}
