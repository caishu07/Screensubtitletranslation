using System;
using System.Collections.Generic;
using System.Drawing;

namespace PaddleOcr
{
    /// <summary>
    /// PP-OCRv5 DB 文本检测（ONNX）：预处理 -> 推理 -> 概率图阈值化 -> 连通域 -> 最小外接矩形 -> 框评分 -> unclip。
    /// 算法与官方 paddleocr-js 的 models/det.ts 逐步对应。
    /// </summary>
    public sealed class TextDetector : IDisposable
    {
        private readonly Ort.OrtSession session;
        private readonly DetConfig config;

        public TextDetector(string modelPath, DetConfig config, int threads)
        {
            this.config = config;
            this.session = new Ort.OrtSession(modelPath, threads);
        }

        public DetConfig Config
        {
            get { return this.config; }
        }

        public List<DetBox> Detect(BgrImage image)
        {
            int srcW = image.Width;
            int srcH = image.Height;

            int limitSideLen = Math.Max(32, this.config.ResizeLong);
            int maxSideLimit = Math.Max(32, this.config.MaxSideLimit);
            double scale = 1.0;
            if (string.Equals(this.config.LimitType, "min", StringComparison.OrdinalIgnoreCase))
            {
                int minSide = Math.Min(srcW, srcH);
                if (minSide < limitSideLen)
                {
                    scale = (double)limitSideLen / Math.Max(1, minSide);
                }
            }
            else
            {
                int maxSide = Math.Max(srcW, srcH);
                if (maxSide > limitSideLen)
                {
                    scale = (double)limitSideLen / Math.Max(1, maxSide);
                }
            }
            int dstW = Math.Max(32, RoundToMultiple(srcW * scale, 32));
            int dstH = Math.Max(32, RoundToMultiple(srcH * scale, 32));
            if (Math.Max(dstW, dstH) > maxSideLimit)
            {
                double limitScale = (double)maxSideLimit / Math.Max(dstW, dstH);
                dstW = Math.Max(32, (int)Math.Floor(dstW * limitScale));
                dstH = Math.Max(32, (int)Math.Floor(dstH * limitScale));
            }
            dstW = Math.Max(32, RoundToMultiple(Geometry.Clamp(dstW, 32, maxSideLimit), 32));
            dstH = Math.Max(32, RoundToMultiple(Geometry.Clamp(dstH, 32, maxSideLimit), 32));

            BgrImage resized = ImageOps.Resize(image, dstW, dstH);
            float[] chw = ImageOps.ToChw(resized, this.config.Mean, this.config.Std, this.config.Scale);
            int[] inputDims = new int[] { 1, 3, dstH, dstW };

            int[] outDims;
            string outName;
            float[] output = this.session.Run(chw, inputDims, out outDims, out outName);

            int mapH, mapW;
            if (outDims.Length < 2)
            {
                throw new InvalidOperationException("检测输出维度无法识别: " + string.Join(",", outDims));
            }
            mapH = outDims[outDims.Length - 2];
            mapW = outDims[outDims.Length - 1];

            List<DetBox> boxes = Postprocess(output, mapW, mapH, srcW, srcH);
            return boxes;
        }

        private static int RoundToMultiple(double value, int unit)
        {
            return (int)Math.Floor(value / unit + 0.5) * unit;
        }

        private List<DetBox> Postprocess(float[] pred, int mapW, int mapH, int srcW, int srcH)
        {
            int total = mapW * mapH;
            if (pred.Length < total)
            {
                throw new InvalidOperationException("检测输出元素数不足: " + pred.Length + " < " + total);
            }
            byte[] mask = new byte[total];
            float thresh = this.config.Thresh;
            for (int i = 0; i < total; i++)
            {
                mask[i] = pred[i] > thresh ? (byte)1 : (byte)0;
            }

            List<DetBox> boxes = new List<DetBox>();
            int[] stack = new int[total];
            int visitedCounter = 0;
            int[] visited = new int[total];
            int candidates = 0;
            List<PointF> blob = new List<PointF>();

            for (int index = 0; index < total; index++)
            {
                if (mask[index] == 0 || visited[index] != 0)
                {
                    continue;
                }
                if (candidates >= this.config.MaxCandidates)
                {
                    break;
                }
                candidates++;
                visitedCounter++;
                blob.Clear();
                int top = 0;
                stack[top++] = index;
                visited[index] = visitedCounter;
                while (top > 0)
                {
                    int current = stack[--top];
                    int cy = current / mapW;
                    int cx = current - cy * mapW;
                    blob.Add(new PointF(cx + 0.5f, cy + 0.5f));
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = cy + dy;
                        if (ny < 0 || ny >= mapH)
                        {
                            continue;
                        }
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0)
                            {
                                continue;
                            }
                            int nx = cx + dx;
                            if (nx < 0 || nx >= mapW)
                            {
                                continue;
                            }
                            int neighbor = ny * mapW + nx;
                            if (mask[neighbor] == 0 || visited[neighbor] != 0)
                            {
                                continue;
                            }
                            visited[neighbor] = visitedCounter;
                            stack[top++] = neighbor;
                        }
                    }
                }

                if (blob.Count < 4)
                {
                    continue;
                }
                List<PointF> hull = Geometry.ConvexHull(blob);
                PointF[] miniCorners;
                float miniSide;
                if (!Geometry.MinAreaRect(hull, out miniCorners, out miniSide))
                {
                    continue;
                }
                if (miniSide < Geometry.BoxMinSize)
                {
                    continue;
                }
                float score = Geometry.BoxScoreFast(pred, mapW, mapH, miniCorners);
                if (score < this.config.BoxThresh)
                {
                    continue;
                }
                PointF[] expanded = Geometry.Unclip(miniCorners, this.config.UnclipRatio);
                if (expanded == null || expanded.Length < 4)
                {
                    continue;
                }
                List<PointF> expandedHull = Geometry.ConvexHull(new List<PointF>(expanded));
                PointF[] finalCorners;
                float finalSide;
                if (!Geometry.MinAreaRect(expandedHull, out finalCorners, out finalSide))
                {
                    continue;
                }
                if (finalSide < Geometry.BoxMinSize + 2f)
                {
                    continue;
                }
                PointF[] mapped = new PointF[4];
                for (int i = 0; i < 4; i++)
                {
                    float px = (float)Math.Round((double)finalCorners[i].X * srcW / Math.Max(1, mapW));
                    float py = (float)Math.Round((double)finalCorners[i].Y * srcH / Math.Max(1, mapH));
                    px = Geometry.Clamp((int)px, 0, srcW);
                    py = Geometry.Clamp((int)py, 0, srcH);
                    mapped[i] = new PointF(px, py);
                }
                DetBox box = new DetBox();
                box.Poly = mapped;
                box.Score = score;
                boxes.Add(box);
            }

            SortBoxes(boxes);
            return boxes;
        }

        /// <summary>官方排序：先按 poly[0].y、再按 poly[0].x；然后对 y 相近（差 &lt; 10）的行做 x 纠正。</summary>
        private static void SortBoxes(List<DetBox> boxes)
        {
            boxes.Sort(delegate (DetBox a, DetBox b)
            {
                int byY = a.Poly[0].Y.CompareTo(b.Poly[0].Y);
                if (byY != 0) { return byY; }
                return a.Poly[0].X.CompareTo(b.Poly[0].X);
            });
            for (int i = 0; i < boxes.Count - 1; i++)
            {
                for (int j = i; j >= 0; j--)
                {
                    bool sameLine = Math.Abs(boxes[j + 1].Poly[0].Y - boxes[j].Poly[0].Y) < 10f;
                    bool swapped = boxes[j + 1].Poly[0].X < boxes[j].Poly[0].X;
                    if (sameLine && swapped)
                    {
                        DetBox tmp = boxes[j];
                        boxes[j] = boxes[j + 1];
                        boxes[j + 1] = tmp;
                    }
                    else
                    {
                        break;
                    }
                }
            }
        }

        public void Dispose()
        {
            this.session.Dispose();
        }
    }
}
