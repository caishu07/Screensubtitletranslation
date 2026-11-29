using System;
using System.Collections.Generic;
using System.Text;

namespace PaddleOcr
{
    /// <summary>一行识别结果。</summary>
    public sealed class OcrLine
    {
        public string Text;
        public float Score;
        public System.Drawing.PointF[] Poly;

        public System.Drawing.RectangleF Bounds()
        {
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < this.Poly.Length; i++)
            {
                System.Drawing.PointF p = this.Poly[i];
                if (p.X < minX) { minX = p.X; }
                if (p.Y < minY) { minY = p.Y; }
                if (p.X > maxX) { maxX = p.X; }
                if (p.Y > maxY) { maxY = p.Y; }
            }
            return new System.Drawing.RectangleF(minX, minY, maxX - minX, maxY - minY);
        }
    }

    /// <summary>
    /// PP-OCRv5 CTC 文本识别（ONNX）：保持 48 高度的等比缩放 + 右侧补零 + (x/255 - 0.5)/0.5 归一化 + 贪心 CTC 解码。
    /// 算法与官方 paddleocr-js 的 models/rec.ts 逐步对应。
    /// </summary>
    public sealed class TextRecognizer : IDisposable
    {
        private const int MaxRecWidth = 3200;
        private readonly Ort.OrtSession session;
        private readonly RecConfig config;
        private static readonly float[] RecMean = new float[] { 0.5f, 0.5f, 0.5f };
        private static readonly float[] RecStd = new float[] { 0.5f, 0.5f, 0.5f };
        private const float RecScale = 1f / 255f;

        public TextRecognizer(string modelPath, RecConfig config, int threads)
        {
            this.config = config;
            this.session = new Ort.OrtSession(modelPath, threads);
            if (config.Channels != 3)
            {
                throw new InvalidOperationException("识别模型通道数必须为 3，实际 " + config.Channels);
            }
        }

        public RecConfig Config
        {
            get { return this.config; }
        }

        /// <summary>批量识别，返回与输入一一对应的结果（空文本也会返回，由调用方过滤）。</summary>
        public List<OcrLine> Recognize(List<BgrImage> crops, int batchSize)
        {
            List<OcrLine> results = new List<OcrLine>(crops.Count);
            for (int i = 0; i < crops.Count; i++)
            {
                results.Add(null);
            }
            if (crops.Count == 0)
            {
                return results;
            }
            int limit = batchSize > 0 ? batchSize : 6;

            List<int> order = new List<int>(crops.Count);
            for (int i = 0; i < crops.Count; i++)
            {
                order.Add(i);
            }
            // 按宽度升序分批可以减少补齐浪费（官方同样处理）
            order.Sort(delegate (int a, int b)
            {
                return EstimateWidth(crops[a]).CompareTo(EstimateWidth(crops[b]));
            });

            int cursor = 0;
            while (cursor < order.Count)
            {
                int count = Math.Min(limit, order.Count - cursor);
                List<int> batchIndexes = order.GetRange(cursor, count);
                cursor += count;

                List<float[]> samples = new List<float[]>(count);
                List<int> widths = new List<int>(count);
                int maxWidth = 1;
                for (int i = 0; i < count; i++)
                {
                    float[] sample;
                    int width;
                    BuildSample(crops[batchIndexes[i]], out sample, out width);
                    samples.Add(sample);
                    widths.Add(width);
                    if (width > maxWidth) { maxWidth = width; }
                }
                float[] packed = Pack(samples, widths, maxWidth);
                int[] dims = new int[] { count, 3, this.config.Height, maxWidth };

                int[] outDims;
                string outName;
                float[] output = this.session.Run(packed, dims, out outDims, out outName);
                if (outDims.Length != 3)
                {
                    throw new InvalidOperationException("识别输出维度无法识别: " + string.Join(",", outDims));
                }
                int steps = outDims[1];
                int classes = outDims[2];
                for (int i = 0; i < count; i++)
                {
                    OcrLine line = DecodeCtc(output, i * steps * classes, steps, classes);
                    results[batchIndexes[i]] = line;
                }
            }
            return results;
        }

        private static int EstimateWidth(BgrImage crop)
        {
            return crop.Width * 1000 / Math.Max(1, crop.Height);
        }

        private void BuildSample(BgrImage crop, out float[] sample, out int width)
        {
            int targetH = this.config.Height;
            int baseW = this.config.BaseWidth;
            double ratio = (double)crop.Width / Math.Max(1, crop.Height);
            double maxWhRatio = Math.Max((double)baseW / Math.Max(1, targetH), ratio);
            int recW = (int)Math.Truncate(targetH * maxWhRatio);
            if (recW < 1) { recW = 1; }
            if (recW > MaxRecWidth) { recW = MaxRecWidth; }
            int resizedW = Math.Min(recW, (int)Math.Ceiling(targetH * ratio));
            if (resizedW < 1) { resizedW = 1; }

            BgrImage resized = ImageOps.Resize(crop, resizedW, targetH);
            float[] resizedChw = ImageOps.ToChw(resized, RecMean, RecStd, RecScale);
            float[] chw = new float[3 * targetH * recW];
            int srcPerChannel = targetH * resizedW;
            int dstPerChannel = targetH * recW;
            for (int c = 0; c < 3; c++)
            {
                for (int row = 0; row < targetH; row++)
                {
                    int srcStart = c * srcPerChannel + row * resizedW;
                    int dstStart = c * dstPerChannel + row * recW;
                    Buffer.BlockCopy(resizedChw, srcStart * 4, chw, dstStart * 4, resizedW * 4);
                }
            }
            sample = chw;
            width = recW;
        }

        private float[] Pack(List<float[]> samples, List<int> widths, int maxWidth)
        {
            int targetH = this.config.Height;
            int count = samples.Count;
            int dstPerChannel = targetH * maxWidth;
            float[] packed = new float[count * 3 * dstPerChannel];
            for (int index = 0; index < count; index++)
            {
                float[] sample = samples[index];
                int srcW = widths[index];
                int srcPerChannel = targetH * srcW;
                for (int c = 0; c < 3; c++)
                {
                    for (int row = 0; row < targetH; row++)
                    {
                        int srcStart = c * srcPerChannel + row * srcW;
                        int dstStart = index * 3 * dstPerChannel + c * dstPerChannel + row * maxWidth;
                        Buffer.BlockCopy(sample, srcStart * 4, packed, dstStart * 4, srcW * 4);
                    }
                }
            }
            return packed;
        }

        private OcrLine DecodeCtc(float[] data, int offset, int steps, int classes)
        {
            StringBuilder text = new StringBuilder();
            double scoreSum = 0;
            int scoreCount = 0;
            int prevIdx = -1;
            string[] chars = this.config.Chars;
            for (int step = 0; step < steps; step++)
            {
                int stepOffset = offset + step * classes;
                int maxIdx = 0;
                float maxVal = float.NegativeInfinity;
                for (int cls = 0; cls < classes; cls++)
                {
                    float value = data[stepOffset + cls];
                    if (value > maxVal)
                    {
                        maxVal = value;
                        maxIdx = cls;
                    }
                }
                if (maxIdx > 0 && maxIdx != prevIdx)
                {
                    int dictIdx = maxIdx - 1;
                    if (dictIdx >= 0 && dictIdx < chars.Length)
                    {
                        text.Append(chars[dictIdx]);
                        scoreSum += maxVal;
                        scoreCount++;
                    }
                }
                prevIdx = maxIdx;
            }
            OcrLine line = new OcrLine();
            line.Text = text.ToString();
            line.Score = scoreCount > 0 ? (float)(scoreSum / scoreCount) : 0f;
            return line;
        }

        public void Dispose()
        {
            this.session.Dispose();
        }
    }
}
