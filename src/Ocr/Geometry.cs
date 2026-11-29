using System;
using System.Collections.Generic;
using System.Drawing;

namespace PaddleOcr
{
    /// <summary>一个检测到的文本框：四边形顶点（顺时针，从左上开始）+ DB 概率均值。原始图像坐标。</summary>
    public sealed class DetBox
    {
        public PointF[] Poly;
        public float Score;

        public RectangleF Bounds()
        {
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < this.Poly.Length; i++)
            {
                PointF p = this.Poly[i];
                if (p.X < minX) { minX = p.X; }
                if (p.Y < minY) { minY = p.Y; }
                if (p.X > maxX) { maxX = p.X; }
                if (p.Y > maxY) { maxY = p.Y; }
            }
            return new RectangleF(minX, minY, maxX - minX, maxY - minY);
        }
    }

    /// <summary>
    /// 从 PaddleOCR 官方 TS/JS 实现（paddleocr-js）移植的几何算法：
    /// 凸包、最小外接矩形、四点排序、DB 框评分、unclip 外扩、透视裁切、90° 旋转。
    /// </summary>
    public static class Geometry
    {
        public const float BoxMinSize = 3f;

        public static float Distance(PointF a, PointF b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        public static float PolygonArea(PointF[] poly)
        {
            double area = 0;
            int n = poly.Length;
            for (int i = 0; i < n; i++)
            {
                PointF p = poly[i];
                PointF q = poly[(i + 1) % n];
                area += (double)p.X * q.Y - (double)q.X * p.Y;
            }
            return (float)(Math.Abs(area) * 0.5);
        }

        public static float PolygonPerimeter(PointF[] poly)
        {
            float perimeter = 0;
            int n = poly.Length;
            for (int i = 0; i < n; i++)
            {
                perimeter += Distance(poly[i], poly[(i + 1) % n]);
            }
            return perimeter;
        }

        /// <summary>Andrew 单调链凸包（去除重复点，不保留共线点）。</summary>
        public static List<PointF> ConvexHull(List<PointF> points)
        {
            List<PointF> result = new List<PointF>();
            if (points == null || points.Count == 0)
            {
                return result;
            }
            List<PointF> sorted = new List<PointF>(points);
            sorted.Sort(delegate (PointF a, PointF b)
            {
                int byX = a.X.CompareTo(b.X);
                if (byX != 0) { return byX; }
                return a.Y.CompareTo(b.Y);
            });
            List<PointF> unique = new List<PointF>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                if (i > 0 && Math.Abs(sorted[i].X - sorted[i - 1].X) < 1e-6f && Math.Abs(sorted[i].Y - sorted[i - 1].Y) < 1e-6f)
                {
                    continue;
                }
                unique.Add(sorted[i]);
            }
            if (unique.Count <= 2)
            {
                return unique;
            }
            int n = unique.Count;
            PointF[] hull = new PointF[2 * n];
            int k = 0;
            for (int i = 0; i < n; i++)
            {
                while (k >= 2 && Cross(hull[k - 2], hull[k - 1], unique[i]) <= 0) { k--; }
                hull[k++] = unique[i];
            }
            int lower = k + 1;
            for (int i = n - 2; i >= 0; i--)
            {
                while (k >= lower && Cross(hull[k - 2], hull[k - 1], unique[i]) <= 0) { k--; }
                hull[k++] = unique[i];
            }
            for (int i = 0; i < k - 1; i++)
            {
                result.Add(hull[i]);
            }
            return result;
        }

        private static float Cross(PointF o, PointF a, PointF b)
        {
            return (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        }

        /// <summary>
        /// 最小外接矩形（旋转卡壳的朴素实现：遍历每条凸包边，把点旋转到该边为水平后取包围盒）。
        /// 输出 4 个角点（已按 orderQuad 排序）与短边长。
        /// </summary>
        public static bool MinAreaRect(List<PointF> hull, out PointF[] corners, out float shortSide)
        {
            corners = null;
            shortSide = 0f;
            if (hull == null || hull.Count < 3)
            {
                return false;
            }
            double bestArea = double.MaxValue;
            double bestUx = 0, bestUy = 1;
            double bestMinU = 0, bestMaxU = 0, bestMinV = 0, bestMaxV = 0;
            int n = hull.Count;
            for (int i = 0; i < n; i++)
            {
                PointF a = hull[i];
                PointF b = hull[(i + 1) % n];
                double dx = b.X - a.X;
                double dy = b.Y - a.Y;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1e-9) { continue; }
                double ux = dx / length;
                double uy = dy / length;
                double vx = -uy;
                double vy = ux;
                double minU = double.MaxValue, maxU = double.MinValue;
                double minV = double.MaxValue, maxV = double.MinValue;
                for (int j = 0; j < n; j++)
                {
                    PointF p = hull[j];
                    double pu = p.X * ux + p.Y * uy;
                    double pv = p.X * vx + p.Y * vy;
                    if (pu < minU) { minU = pu; }
                    if (pu > maxU) { maxU = pu; }
                    if (pv < minV) { minV = pv; }
                    if (pv > maxV) { maxV = pv; }
                }
                double area = (maxU - minU) * (maxV - minV);
                if (area < bestArea)
                {
                    bestArea = area;
                    bestUx = ux; bestUy = uy;
                    bestMinU = minU; bestMaxU = maxU;
                    bestMinV = minV; bestMaxV = maxV;
                }
            }
            if (bestArea == double.MaxValue)
            {
                return false;
            }
            double[] us = new double[] { bestMinU, bestMaxU, bestMaxU, bestMinU };
            double[] vs = new double[] { bestMinV, bestMinV, bestMaxV, bestMaxV };
            PointF[] raw = new PointF[4];
            for (int i = 0; i < 4; i++)
            {
                double u = us[i];
                double v = vs[i];
                raw[i] = new PointF(
                    (float)(u * bestUx + v * (-bestUy)),
                    (float)(u * bestUy + v * bestUx));
            }
            PointF[] ordered = OrderQuad(raw);
            if (ordered == null)
            {
                return false;
            }
            corners = ordered;
            shortSide = Math.Min(Distance(ordered[0], ordered[1]), Distance(ordered[1], ordered[2]));
            return true;
        }

        /// <summary>与官方 get_mini_boxes 一致的 4 点排序：按 x 排序后，用 y 决定 (1,4) 与 (2,3) 的归属。</summary>
        public static PointF[] OrderQuad(PointF[] pts)
        {
            if (pts == null || pts.Length < 4)
            {
                return null;
            }
            PointF[] points = new PointF[4];
            Array.Copy(pts, points, 4);
            Array.Sort(points, delegate (PointF a, PointF b)
            {
                int byX = a.X.CompareTo(b.X);
                if (byX != 0) { return byX; }
                return a.Y.CompareTo(b.Y);
            });
            int indexA, indexB, indexC, indexD;
            if (points[1].Y > points[0].Y)
            {
                indexA = 0; indexD = 1;
            }
            else
            {
                indexA = 1; indexD = 0;
            }
            if (points[3].Y > points[2].Y)
            {
                indexB = 2; indexC = 3;
            }
            else
            {
                indexB = 3; indexC = 2;
            }
            return new PointF[] { points[indexA], points[indexB], points[indexC], points[indexD] };
        }

        /// <summary>DB 输出概率图在给定四边形内的均值（对应官方 box_score_fast）。</summary>
        public static float BoxScoreFast(float[] pred, int width, int height, PointF[] box)
        {
            float minX = width - 1, maxX = 0, minY = height - 1, maxY = 0;
            for (int i = 0; i < box.Length; i++)
            {
                if (box[i].X < minX) { minX = box[i].X; }
                if (box[i].X > maxX) { maxX = box[i].X; }
                if (box[i].Y < minY) { minY = box[i].Y; }
                if (box[i].Y > maxY) { maxY = box[i].Y; }
            }
            int x0 = Clamp((int)Math.Floor(minX), 0, width - 1);
            int x1 = Clamp((int)Math.Ceiling(maxX), 0, width - 1);
            int y0 = Clamp((int)Math.Floor(minY), 0, height - 1);
            int y1 = Clamp((int)Math.Ceiling(maxY), 0, height - 1);
            if (x1 < x0 || y1 < y0)
            {
                return 0f;
            }
            double sum = 0;
            int count = 0;
            for (int y = y0; y <= y1; y++)
            {
                float cy = y + 0.5f;
                int rowBase = y * width;
                for (int x = x0; x <= x1; x++)
                {
                    if (!PointInPolygon(box, x + 0.5f, cy))
                    {
                        continue;
                    }
                    sum += pred[rowBase + x];
                    count++;
                }
            }
            if (count == 0)
            {
                return 0f;
            }
            return (float)(sum / count);
        }

        public static bool PointInPolygon(PointF[] poly, float x, float y)
        {
            bool inside = false;
            int n = poly.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                PointF pi = poly[i];
                PointF pj = poly[j];
                bool intersects = ((pi.Y > y) != (pj.Y > y))
                    && (x < (pj.X - pi.X) * (y - pi.Y) / (pj.Y - pi.Y) + pi.X);
                if (intersects)
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        public static int Clamp(int value, int min, int max)
        {
            if (value < min) { return min; }
            if (value > max) { return max; }
            return value;
        }

        /// <summary>
        /// unclip：把凸四边形沿各边外法线外扩 distance = area * ratio / perimeter。
        /// 官方用 pyclipper(ClipperOffset, jtRound) 处理任意多边形；这里输入必为凸四边形（最小外接矩形），
        /// 用「逐边平移 + 相邻边求交（斜接）」可得精确等价结果，且与官方一致地把坐标先截断为整数。
        /// </summary>
        public static PointF[] Unclip(PointF[] poly, float unclipRatio)
        {
            if (poly == null || poly.Length < 3)
            {
                return null;
            }
            float area = PolygonArea(poly);
            float perimeter = PolygonPerimeter(poly);
            if (perimeter <= 0f)
            {
                return null;
            }
            float distance = area * unclipRatio / perimeter;
            if (distance <= 0f)
            {
                return null;
            }
            int n = poly.Length;
            PointF[] ints = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                ints[i] = new PointF((float)Math.Truncate(poly[i].X), (float)Math.Truncate(poly[i].Y));
            }
            float cx = 0f, cy = 0f;
            for (int i = 0; i < n; i++)
            {
                cx += ints[i].X;
                cy += ints[i].Y;
            }
            cx /= n;
            cy /= n;

            // 每条边外扩后的直线：用两个点表示
            PointF[] lineA = new PointF[n];
            PointF[] lineB = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                PointF a = ints[i];
                PointF b = ints[(i + 1) % n];
                float dx = b.X - a.X;
                float dy = b.Y - a.Y;
                float length = (float)Math.Sqrt(dx * dx + dy * dy);
                if (length < 1e-6f)
                {
                    return null;
                }
                // 两个候选法线，取背离质心的那个
                float nx = -dy / length;
                float ny = dx / length;
                float mx = (a.X + b.X) * 0.5f;
                float my = (a.Y + b.Y) * 0.5f;
                if ((mx - cx) * nx + (my - cy) * ny < 0)
                {
                    nx = -nx;
                    ny = -ny;
                }
                lineA[i] = new PointF(a.X + nx * distance, a.Y + ny * distance);
                lineB[i] = new PointF(b.X + nx * distance, b.Y + ny * distance);
            }

            PointF[] result = new PointF[n];
            for (int i = 0; i < n; i++)
            {
                int prev = (i + n - 1) % n;
                PointF intersection;
                if (!LineIntersect(lineA[prev], lineB[prev], lineA[i], lineB[i], out intersection))
                {
                    return null;
                }
                result[i] = intersection;
            }
            return result;
        }

        private static bool LineIntersect(PointF p1, PointF p2, PointF p3, PointF p4, out PointF result)
        {
            result = PointF.Empty;
            double d = (double)(p1.X - p2.X) * (p3.Y - p4.Y) - (double)(p1.Y - p2.Y) * (p3.X - p4.X);
            if (Math.Abs(d) < 1e-9)
            {
                return false;
            }
            double a = (double)p1.X * p2.Y - (double)p1.Y * p2.X;
            double b = (double)p3.X * p4.Y - (double)p3.Y * p4.X;
            double x = (a * (p3.X - p4.X) - (p1.X - p2.X) * b) / d;
            double y = (a * (p3.Y - p4.Y) - (p1.Y - p2.Y) * b) / d;
            result = new PointF((float)x, (float)y);
            return true;
        }

        /// <summary>
        /// 按四边形做透视裁切（对应官方 cropByPoly）：
        /// 宽高取对边长度的最大值，四点映射到矩形，双线性采样，宽高比 >= 1.5 时逆时针转 90°。
        /// </summary>
        public static BgrImage CropByPoly(BgrImage source, PointF[] poly)
        {
            List<PointF> hull = ConvexHull(new List<PointF>(poly));
            PointF[] corners;
            float side;
            if (!MinAreaRect(hull, out corners, out side))
            {
                return null;
            }
            float widthTop = Distance(corners[0], corners[1]);
            float widthBottom = Distance(corners[3], corners[2]);
            float heightLeft = Distance(corners[0], corners[3]);
            float heightRight = Distance(corners[1], corners[2]);
            int cropW = Math.Max(1, (int)Math.Floor(Math.Max(widthTop, widthBottom)));
            int cropH = Math.Max(1, (int)Math.Floor(Math.Max(heightLeft, heightRight)));

            double[] transform;
            PointF[] dst = new PointF[]
            {
                new PointF(0f, 0f),
                new PointF(cropW, 0f),
                new PointF(cropW, cropH),
                new PointF(0f, cropH)
            };
            if (!Homography(dst, corners, out transform))
            {
                return null;
            }
            BgrImage warped = Warp(source, corners, transform, cropW, cropH);
            if (warped == null)
            {
                return null;
            }
            if ((float)warped.Height / Math.Max(1, warped.Width) >= 1.5f)
            {
                return Rotate90CounterClockwise(warped);
            }
            return warped;
        }

        /// <summary>求把 src 四点映射到 dst 四点的单应矩阵（8 参数，h33=1）。</summary>
        private static bool Homography(PointF[] src, PointF[] dst, out double[] h)
        {
            h = null;
            double[,] a = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                double x = src[i].X;
                double y = src[i].Y;
                double u = dst[i].X;
                double v = dst[i].Y;
                int r1 = i * 2;
                int r2 = r1 + 1;
                a[r1, 0] = x; a[r1, 1] = y; a[r1, 2] = 1;
                a[r1, 3] = 0; a[r1, 4] = 0; a[r1, 5] = 0;
                a[r1, 6] = -x * u; a[r1, 7] = -y * u; a[r1, 8] = u;
                a[r2, 0] = 0; a[r2, 1] = 0; a[r2, 2] = 0;
                a[r2, 3] = x; a[r2, 4] = y; a[r2, 5] = 1;
                a[r2, 6] = -x * v; a[r2, 7] = -y * v; a[r2, 8] = v;
            }
            for (int col = 0; col < 8; col++)
            {
                int pivot = col;
                double best = Math.Abs(a[col, col]);
                for (int r = col + 1; r < 8; r++)
                {
                    double value = Math.Abs(a[r, col]);
                    if (value > best)
                    {
                        best = value;
                        pivot = r;
                    }
                }
                if (best < 1e-12)
                {
                    return false;
                }
                if (pivot != col)
                {
                    for (int c = 0; c < 9; c++)
                    {
                        double tmp = a[col, c];
                        a[col, c] = a[pivot, c];
                        a[pivot, c] = tmp;
                    }
                }
                double diag = a[col, col];
                for (int c = col; c < 9; c++)
                {
                    a[col, c] /= diag;
                }
                for (int r = 0; r < 8; r++)
                {
                    if (r == col)
                    {
                        continue;
                    }
                    double factor = a[r, col];
                    if (factor == 0)
                    {
                        continue;
                    }
                    for (int c = col; c < 9; c++)
                    {
                        a[r, c] -= factor * a[col, c];
                    }
                }
            }
            h = new double[8];
            for (int i = 0; i < 8; i++)
            {
                h[i] = a[i, 8];
            }
            return true;
        }

        /// <summary>对目标图每个像素反查源坐标并做双线性采样（边界外复制边缘像素）。</summary>
        private static BgrImage Warp(BgrImage source, PointF[] srcPoints, double[] h, int width, int height)
        {
            BgrImage result = new BgrImage(width, height);
            byte[] src = source.Data;
            byte[] dst = result.Data;
            int sw = source.Width;
            int sh = source.Height;
            for (int y = 0; y < height; y++)
            {
                double fy = y;
                for (int x = 0; x < width; x++)
                {
                    double denom = h[6] * x + h[7] * fy + 1.0;
                    if (Math.Abs(denom) < 1e-12)
                    {
                        continue;
                    }
                    double sx = (h[0] * x + h[1] * fy + h[2]) / denom;
                    double sy = (h[3] * x + h[4] * fy + h[5]) / denom;
                    int ox = (int)Math.Floor(sx);
                    int oy = (int)Math.Floor(sy);
                    double wx = sx - ox;
                    double wy = sy - oy;
                    int x0 = Clamp(ox, 0, sw - 1);
                    int x1 = Clamp(ox + 1, 0, sw - 1);
                    int y0 = Clamp(oy, 0, sh - 1);
                    int y1 = Clamp(oy + 1, 0, sh - 1);
                    int i00 = (y0 * sw + x0) * 3;
                    int i01 = (y0 * sw + x1) * 3;
                    int i10 = (y1 * sw + x0) * 3;
                    int i11 = (y1 * sw + x1) * 3;
                    int o = (y * width + x) * 3;
                    for (int c = 0; c < 3; c++)
                    {
                        double top = src[i00 + c] * (1 - wx) + src[i01 + c] * wx;
                        double bottom = src[i10 + c] * (1 - wx) + src[i11 + c] * wx;
                        double value = top * (1 - wy) + bottom * wy;
                        int rounded = (int)(value + 0.5);
                        dst[o + c] = (byte)Clamp(rounded, 0, 255);
                    }
                }
            }
            return result;
        }

        /// <summary>逆时针旋转 90°（对应 OpenCV ROTATE_90_COUNTERCLOCKWISE）。</summary>
        public static BgrImage Rotate90CounterClockwise(BgrImage source)
        {
            BgrImage result = new BgrImage(source.Height, source.Width);
            byte[] src = source.Data;
            byte[] dst = result.Data;
            int sw = source.Width;
            int sh = source.Height;
            for (int y = 0; y < result.Height; y++)
            {
                for (int x = 0; x < result.Width; x++)
                {
                    int sx = sw - 1 - y;
                    int sy = x;
                    int si = (sy * sw + sx) * 3;
                    int di = (y * result.Width + x) * 3;
                    dst[di] = src[si];
                    dst[di + 1] = src[si + 1];
                    dst[di + 2] = src[si + 2];
                }
            }
            return result;
        }
    }
}
