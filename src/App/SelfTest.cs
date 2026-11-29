using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PaddleOcr;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 自检模式（命令行 --once）：
    /// 按当前配置抓一帧 → PaddleOCR 识别 → 调翻译接口 → 把覆盖层渲染成 PNG，
    /// 结果写到程序目录 once.log。用来在不打开界面的情况下验证整条链路。
    /// </summary>
    public static class SelfTest
    {
        public static int Run(string[] args)
        {
            StringBuilder log = new StringBuilder();
            int code = 0;
            BuiltInModelService builtin = null;
            try
            {
                Settings settings = Settings.Load();
                Rectangle region = settings.Region;
                log.AppendLine("配置: " + Settings.FilePath);
                log.AppendLine("区域: " + region.X + "," + region.Y + " " + region.Width + "x" + region.Height);
                log.AppendLine("翻译: " + settings.Route + "  url=" + settings.Url + "  model=" + settings.Model + "  target=" + settings.Target);
                log.AppendLine("识别: " + (settings.UseOcr ? "本机 OCR(PaddleOCR)" : "视觉模式"));
                log.AppendLine("禁止思考: " + (settings.NoThink ? "是" : "否"));

                string baseUrl = settings.Url;
                if (settings.Route == "builtin")
                {
                    log.AppendLine("内置模型: 设备=" + settings.BuiltinDevice + "  模型=" + settings.BuiltinModel);
                    builtin = new BuiltInModelService();
                    builtin.Report = delegate(string text, string error)
                    {
                        log.AppendLine("  [内置] " + text);
                    };
                    builtin.Ensure(settings, CancellationToken.None);
                    baseUrl = builtin.BaseUrl;
                    log.AppendLine("内置服务: " + baseUrl + "  视觉=" + (builtin.HasVision ? "是" : "否") + "  " + builtin.Status);
                    if (settings.BuiltinDevice == "cpu")
                    {
                        log.AppendLine("提示: 设备=CPU，本轮为 CPU 推理");
                    }
                }
                using (Bitmap frame = Native.Capture(region))
                {
                    if (frame == null)
                    {
                        throw new InvalidOperationException("抓屏失败");
                    }
                    log.AppendLine("抓屏: " + frame.Width + "x" + frame.Height);

                    string source = "";
                    if (settings.UseOcr)
                    {
                        string modelsRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models");
                        int threads = Math.Max(1, Math.Min(5, Environment.ProcessorCount / 2));
                        using (PaddleOcrEngine engine = new PaddleOcrEngine(modelsRoot, "zh", threads))
                        {
                            OcrResult result = engine.Recognize(ImageOps.FromBitmap(frame));
                            source = result.Text().Trim();
                            log.AppendLine(string.Format("OCR: det {0:F1} ms  rec {1:F1} ms  lines {2}",
                                result.DetMs, result.RecMs, result.Lines.Count));
                            foreach (OcrLine line in result.Lines)
                            {
                                log.AppendLine(string.Format("  [{0:F3}] {1}", line.Score, line.Text));
                            }
                        }
                    }

                    log.AppendLine("OCR 文本: " + source);

                    string payload = settings.UseOcr ? source : ImageInput.Encode(frame, 1280);
                    if (settings.UseOcr && source.Length == 0)
                    {
                        log.AppendLine("结果: 选区里没有识别到文字（退出码 3）");
                        code = 3;
                    }
                    else
                    {
                        using (TranslationClient client = new TranslationClient(
                            baseUrl, settings.Model, settings.Token, settings.Target, settings.UseOcr, settings.NoThink))
                        {
                            string translation = client.Translate(payload, CancellationToken.None)
                                .GetAwaiter().GetResult();
                            log.AppendLine("译文: " + translation);
                            log.AppendLine("请求体: " + TranslationClient.LastRequestBody);
                            log.AppendLine("返回原文: " + TranslationClient.LastRawResponse);
                            log.AppendLine("解析错误: " + TranslationClient.LastParseError);
                            if (translation.Length == 0)
                            {
                                log.AppendLine("结果: 模型认为没有字幕或译文为空（退出码 3）");
                                code = 3;
                            }

                            using (SubtitleOverlay overlay = new SubtitleOverlay())
                            using (Bitmap preview = overlay.Preview(region.Width, region.Height, translation,
                                settings.MaskPercent, settings.FontSize))
                            {
                                string previewPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "once-overlay.png");
                                preview.Save(previewPath, ImageFormat.Png);
                                log.AppendLine("覆盖层预览: " + previewPath);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                code = 1;
                log.AppendLine("失败: " + ex.GetType().Name + ": " + ex.Message);
                if (ex.InnerException != null)
                {
                    log.AppendLine("原因: " + ex.InnerException.Message);
                }
            }
            finally
            {
                if (builtin != null)
                {
                    builtin.Dispose();
                }
            }

            string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "once.log");
            try
            {
                File.AppendAllText(logPath, "==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ====\r\n" + log.ToString() + "\r\n", new UTF8Encoding(true));
            }
            catch
            {
            }
            return code;
        }
    }
}
