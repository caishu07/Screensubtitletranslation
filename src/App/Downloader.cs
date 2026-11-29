using System;
using System.IO;
using System.Net;
using System.Threading;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 极简下载器：支持断点续传（.part 文件）、进度回调、取消。
    /// 不依赖第三方库，.NET Framework 的 HttpWebRequest 就够。
    /// </summary>
    public static class Downloader
    {
        /// <summary>把 url 下到 path。progress 参数是 (已下载, 总字节)，总字节未知时为 -1。</summary>
        public static void Fetch(string url, string path, Action<long, long> progress, CancellationToken cancel)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string part = path + ".part";
            long have = 0;
            try
            {
                if (File.Exists(part))
                {
                    have = new FileInfo(part).Length;
                }
            }
            catch
            {
                have = 0;
            }

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 ScreenSubtitlePaddle/1.0";
            req.AllowAutoRedirect = true;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 60000;
            // 有的机器 IE 代理设置有残留（ProxyEnable=1 但没服务器），直连更稳。
            req.Proxy = null;
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)12288;
            }
            catch
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            }
            if (have > 0)
            {
                req.AddRange(have);
            }

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            {
                bool resumed = resp.StatusCode == HttpStatusCode.PartialContent;
                if (!resumed)
                {
                    have = 0;
                }
                long total = resp.ContentLength;
                if (total > 0)
                {
                    total += have;
                }
                if (progress != null)
                {
                    progress(have, total);
                }

                FileMode mode = have > 0 ? FileMode.Append : FileMode.Create;
                using (FileStream fs = new FileStream(part, mode, FileAccess.Write, FileShare.Read))
                using (Stream src = resp.GetResponseStream())
                {
                    byte[] buffer = new byte[131072];
                    long done = have;
                    long lastReport = Environment.TickCount;
                    while (true)
                    {
                        if (cancel.IsCancellationRequested)
                        {
                            throw new OperationCanceledException();
                        }
                        int n = src.Read(buffer, 0, buffer.Length);
                        if (n <= 0)
                        {
                            break;
                        }
                        fs.Write(buffer, 0, n);
                        done += n;
                        if (progress != null && Environment.TickCount - lastReport > 400)
                        {
                            lastReport = Environment.TickCount;
                            progress(done, total);
                        }
                    }
                    if (progress != null)
                    {
                        progress(done, total);
                    }
                }
            }

            long got = 0;
            try
            {
                got = new FileInfo(part).Length;
            }
            catch
            {
            }
            if (got <= 0)
            {
                throw new IOException("下载完成后文件为空：" + path);
            }
            if (File.Exists(path))
            {
                File.Delete(path);
            }
            File.Move(part, path);
        }
    }
}
