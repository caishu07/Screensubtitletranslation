using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// 内置模型的“开关总成”：缺运行时/缺模型就下载，然后按设备偏好拉起 llama-server，
    /// 最后把 BaseUrl 交给 TranslationClient 用。切换模型或设备时整体重启。
    /// </summary>
    public sealed class BuiltInModelService : IDisposable
    {
        private BuiltInServer server;
        private string runningKey = "";
        private string status = "";
        private bool disposed;

        /// <summary>Progress(statusText, error)。statusText 直接显示在状态栏。</summary>
        public Action<string, string> Report;

        public string BaseUrl
        {
            get { return this.server == null ? "" : this.server.BaseUrl; }
        }

        public bool IsRunning
        {
            get { return this.server != null; }
        }

        public bool HasVision
        {
            get { return this.server != null && this.server.HasVision; }
        }

        public string Status
        {
            get { return this.status; }
        }

        private void Say(string text)
        {
            this.status = UiText.T(text);
            Action<string, string> report = this.Report;
            if (report != null)
            {
                report(UiText.T(text), null);
            }
        }

        /// <summary>选定要用的模型文件：用户配置优先，否则取 models\llm 里第一个。</summary>
        public static string ResolveModelPath(Settings s)
        {
            string configured = s == null ? "" : (s.BuiltinModel == null ? "" : s.BuiltinModel.Trim());
            if (configured.Length > 0)
            {
                if (Path.IsPathRooted(configured) && File.Exists(configured))
                {
                    return configured;
                }
                string inStore = Path.Combine(ModelStore.ModelsDir, configured);
                if (File.Exists(inStore))
                {
                    return inStore;
                }
            }
            List<string> all = ModelStore.ListTextModels();
            if (all.Count > 0)
            {
                return all[0];
            }
            return null;
        }

        /// <summary>
        /// 确保内置服务可用（会阻塞：可能下载几百 MB 到几 GB）。调用方应在后台线程里调。
        /// </summary>
        public void Ensure(Settings s, CancellationToken cancel)
        {
            ModelStore.EnsureDirs();
            string device = s == null ? "auto" : s.BuiltinDevice;
            bool wantVision = s != null && !s.UseOcr;
            string modelPath;

            if (wantVision)
            {
                // 视觉模式：要 VL 主模型 + mmproj，缺哪个就下哪个
                ModelPreset vision = ModelStore.PresetFor(ModelStore.KindVision);
                string configured = s.BuiltinModel == null ? "" : s.BuiltinModel.Trim();
                string path = ModelStore.ModelPath(vision);

                // 用户自己选的模型优先（放在 models\vl 或 models\llm 都行，只要旁边有 mmproj）
                if (configured.Length > 0 && configured.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                {
                    string candidate = ModelStore.ResolveAnywhere(configured);
                    if (candidate == null)
                    {
                        throw new InvalidOperationException(
                            "找不到视觉模型「" + configured + "」。请把它放进 models\\vl，"
                            + "或点『下载模型』下载官方的 Qwen2.5-VL 视觉模型。");
                    }
                    if (ModelStore.FindMmproj(candidate) == null)
                    {
                        throw new InvalidOperationException(
                            "「" + Path.GetFileName(candidate) + "」缺少配套的视觉编码器（mmproj-*.gguf）。"
                            + "视觉模式必须成对使用：请把对应的 mmproj-*.gguf 放进同一个文件夹，"
                            + "或点『下载模型』下载官方视觉模型（自带编码器）。");
                    }
                    path = candidate;
                }
                else if (!File.Exists(path) || ModelStore.FindMmproj(path) == null)
                {
                    this.Say(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "首次使用视觉内置模型：正在下载 {0} …", vision.DisplayName));
                    this.Download(vision, cancel);
                    path = ModelStore.ModelPath(vision);
                }
                if (ModelStore.FindMmproj(path) == null)
                {
                    throw new InvalidOperationException(
                        "视觉模型缺少 mmproj 视觉编码器，无法加载：" + Path.GetFileName(path)
                        + "。请点『下载模型』重新下载官方视觉模型。");
                }
                modelPath = path;
            }
            else
            {
                modelPath = ResolveModelPath(s);
                if (modelPath == null)
                {
                    // 没有任何本地模型：自动下默认的文字模型（Hy-MT2-1.8B，1.78 GB）
                    ModelPreset preset = ModelStore.PresetFor(ModelStore.KindText);
                    this.Say(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "首次使用内置模型：正在下载 {0} …", preset.DisplayName));
                    this.Download(preset, cancel);
                    modelPath = ModelStore.ModelPath(preset);
                }
            }

            string mmproj = ModelStore.FindMmproj(modelPath);
            bool wantGpu = device == "gpu" || (device == "auto" && LlamaRuntime.HasGpu());
            string key = modelPath + "|" + mmproj + "|" + (wantGpu ? "gpu" : "cpu");
            if (this.server != null && this.runningKey == key && this.server.IsAlive())
            {
                return;
            }
            this.Stop();

            string exe = null;
            Exception gpuError = null;
            if (wantGpu)
            {
                try
                {
                    this.Say("准备显卡推理运行时（Vulkan）…");
                    exe = LlamaRuntime.Ensure(LlamaRuntime.BackendVulkan, this.ProgressFunc(), cancel);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    gpuError = ex;
                }
            }
            if (exe == null)
            {
                if (device == "gpu" && gpuError != null)
                {
                    throw new InvalidOperationException("显卡推理启动失败：" + gpuError.Message);
                }
                if (gpuError != null)
                {
                    this.Say("显卡运行时不可用，改用 CPU 推理…");
                }
                // Vulkan 版里自带 CPU 后端（-ngl 0 就是纯 CPU 跑），
                // 已经下过 Vulkan 运行时就不用再下一份 CPU 包。
                if (LlamaRuntime.IsReady(LlamaRuntime.BackendVulkan))
                {
                    exe = LlamaRuntime.ServerExeOf(LlamaRuntime.BackendVulkan);
                }
                else
                {
                    exe = LlamaRuntime.Ensure(LlamaRuntime.BackendCpu, this.ProgressFunc(), cancel);
                }
                wantGpu = false;
            }

            int threads = Math.Max(2, Environment.ProcessorCount / 2);
            this.Say("正在加载模型到" + (wantGpu ? "显存" : "内存") + "：" + Path.GetFileName(modelPath) + " …");
            BuiltInServer created = new BuiltInServer(exe, modelPath, mmproj, wantGpu, threads);
            created.Start(cancel);
            this.server = created;
            this.runningKey = key;
            this.Say("内置模型就绪（" + (wantGpu ? "GPU / Vulkan" : "CPU") + "）：" + Path.GetFileName(modelPath));
        }

        private Action<long, long> ProgressFunc()
        {
            return delegate(long done, long total)
            {
                string text;
                if (total > 0)
                {
                    text = "下载中 " + (done / 1048576.0).ToString("N0") + " / " + (total / 1048576.0).ToString("N0") + " MB";
                }
                else
                {
                    text = "下载中 " + (done / 1048576.0).ToString("N0") + " MB";
                }
                this.Say(text);
            };
        }

        /// <summary>下载一个预设（主模型 + mmproj），进度写到状态栏。</summary>
        public void Download(ModelPreset preset, CancellationToken cancel)
        {
            ModelStore.EnsureDirs();
            string main = ModelStore.ModelPath(preset);
            if (!File.Exists(main) || new FileInfo(main).Length < preset.SizeBytes)
            {
                string error = null;
                try
                {
                    Downloader.Fetch(preset.Url, main, this.ProgressFunc(), cancel);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }
                if (error != null && !string.IsNullOrEmpty(preset.AltUrl))
                {
                    this.Say("主源失败，换备用源重试…");
                    Downloader.Fetch(preset.AltUrl, main, this.ProgressFunc(), cancel);
                }
                else if (error != null)
                {
                    throw new IOException("下载失败：" + error);
                }
            }
            if (preset.MmprojName != null)
            {
                string mm = ModelStore.MmprojPath(preset);
                if (!File.Exists(mm) || new FileInfo(mm).Length < preset.MmprojSize)
                {
                    try
                    {
                        Downloader.Fetch(preset.MmprojUrl, mm, this.ProgressFunc(), cancel);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        if (string.IsNullOrEmpty(preset.MmprojAltUrl))
                        {
                            throw new IOException("下载失败：" + ex.Message);
                        }
                        this.Say("视觉编码器主源失败，换备用源重试…");
                        Downloader.Fetch(preset.MmprojAltUrl, mm, this.ProgressFunc(), cancel);
                    }
                }
            }
            this.Say(UiText.T("已下载：") + preset.DisplayName);
        }

        public void Stop()
        {
            BuiltInServer old = this.server;
            this.server = null;
            this.runningKey = "";
            if (old != null)
            {
                try
                {
                    old.Dispose();
                }
                catch
                {
                }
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
