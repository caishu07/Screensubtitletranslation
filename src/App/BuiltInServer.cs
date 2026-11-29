using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 把 llama.cpp 的 llama-server.exe 当作本机子进程跑起来，用它的 OpenAI 兼容接口
    /// （/v1/chat/completions）做翻译。翻译逻辑完全复用 TranslationClient，不改请求层。
    /// </summary>
    public sealed class BuiltInServer : IDisposable
    {
        private readonly string serverExe;
        private readonly string modelPath;
        private readonly string mmprojPath;
        private readonly bool useGpu;
        private readonly int threads;
        private Process process;
        private int port;
        private string lastLog = "";
        private bool disposed;

        public BuiltInServer(string serverExe, string modelPath, string mmprojPath, bool useGpu, int threads)
        {
            this.serverExe = serverExe;
            this.modelPath = modelPath;
            this.mmprojPath = mmprojPath;
            this.useGpu = useGpu;
            this.threads = Math.Max(1, threads);
        }

        public string BaseUrl
        {
            get { return "http://127.0.0.1:" + this.port.ToString(CultureInfo.InvariantCulture) + "/v1"; }
        }

        public int Port
        {
            get { return this.port; }
        }

        public bool HasVision
        {
            get { return !string.IsNullOrEmpty(this.mmprojPath) && File.Exists(this.mmprojPath); }
        }

        public string LastLog
        {
            get { return this.lastLog; }
        }

        /// <summary>子进程还在跑吗（用于判断要不要重启）。</summary>
        public bool IsAlive()
        {
            Process p = this.process;
            if (p == null)
            {
                return false;
            }
            try
            {
                return !p.HasExited;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>启动并等到 /health 返回 200；失败抛异常，异常里带 llama-server 的日志尾巴。</summary>
        public void Start(CancellationToken cancel)
        {
            if (!File.Exists(this.serverExe))
            {
                throw new FileNotFoundException("找不到 llama-server.exe：" + this.serverExe);
            }
            if (!File.Exists(this.modelPath))
            {
                throw new FileNotFoundException("找不到模型文件：" + this.modelPath);
            }
            this.port = FreePort();
            StringBuilder args = new StringBuilder();
            args.Append("-m \"").Append(this.modelPath).Append("\"");
            args.Append(" --host 127.0.0.1 --port ").Append(this.port.ToString(CultureInfo.InvariantCulture));
            args.Append(" -c 4096 -t ").Append(this.threads.ToString(CultureInfo.InvariantCulture));
            args.Append(this.useGpu ? " -ngl 99" : " -ngl 0");
            args.Append(" -fa").Append(this.useGpu ? " on" : " off");
            args.Append(" --parallel 1 --no-warmup");
            if (this.HasVision)
            {
                args.Append(" --mmproj \"").Append(this.mmprojPath).Append("\"");
            }

            ProcessStartInfo psi = new ProcessStartInfo(this.serverExe, args.ToString());
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.WorkingDirectory = Path.GetDirectoryName(this.serverExe);
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            this.process = new Process();
            this.process.StartInfo = psi;
            this.process.OutputDataReceived += this.OnData;
            this.process.ErrorDataReceived += this.OnData;
            this.process.Start();
            this.process.BeginOutputReadLine();
            this.process.BeginErrorReadLine();

            this.WaitHealthy(cancel);
        }

        private void OnData(object sender, DataReceivedEventArgs e)
        {
            if (e.Data == null)
            {
                return;
            }
            this.AppendLog(e.Data);
            Debug.Write("[llama] " + e.Data + Environment.NewLine);
        }

        private void AppendLog(string line)
        {
            string all = this.lastLog + line + "\n";
            if (all.Length > 4000)
            {
                all = all.Substring(all.Length - 4000);
            }
            this.lastLog = all;
        }

        private static int FreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private void WaitHealthy(CancellationToken cancel)
        {
            Stopwatch watch = Stopwatch.StartNew();
            string url = "http://127.0.0.1:" + this.port.ToString(CultureInfo.InvariantCulture) + "/health";
            while (watch.ElapsedMilliseconds < 120000)
            {
                if (cancel.IsCancellationRequested)
                {
                    throw new OperationCanceledException();
                }
                if (this.process == null || this.process.HasExited)
                {
                    throw new InvalidOperationException("llama-server 启动后立即退出。\n" + this.Tail());
                }
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                    req.Timeout = 2000;
                    req.Proxy = null;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        if ((int)resp.StatusCode == 200)
                        {
                            return;
                        }
                    }
                }
                catch
                {
                }
                Thread.Sleep(400);
            }
            throw new TimeoutException("等待 llama-server 就绪超时。\n" + this.Tail());
        }

        private string Tail()
        {
            string text = this.lastLog;
            if (text.Length > 1200)
            {
                text = text.Substring(text.Length - 1200);
            }
            return text;
        }

        /// <summary>模型/设备变了就整体重启，避免 llama.cpp 半途换参的行为差异。</summary>
        public void Stop()
        {
            Process p = this.process;
            this.process = null;
            if (p == null)
            {
                return;
            }
            try
            {
                if (!p.HasExited)
                {
                    p.Kill();
                }
            }
            catch
            {
            }
            try
            {
                p.WaitForExit(5000);
            }
            catch
            {
            }
            try
            {
                p.Dispose();
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }
            this.disposed = true;
            this.Stop();
        }
    }
}
