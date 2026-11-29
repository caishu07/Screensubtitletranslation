using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace ScreenSubtitlePaddle
{
    /// <summary>
    /// llama.cpp 的 Windows 运行时：首次使用时按需下载并解压（Vulkan 走 GPU，CPU 兜底）。
    /// </summary>
    public static class LlamaRuntime
    {
        public const string BackendVulkan = "vulkan";
        public const string BackendCpu = "cpu";

        private const string Tag = "b12758";
        private const string ReleaseRoot = "https://github.com/ggml-org/llama.cpp/releases/download/" + Tag + "/";

        public struct BackendInfo
        {
            public string Backend;
            public string FileName;
            public long SizeBytes;
            public string Url;
            public string Label;
        }

        public static List<BackendInfo> Backends
        {
            get
            {
                List<BackendInfo> list = new List<BackendInfo>();

                BackendInfo v = new BackendInfo();
                v.Backend = BackendVulkan;
                v.FileName = "llama-" + Tag + "-bin-win-vulkan-x64.zip";
                v.SizeBytes = 39111000L;
                v.Url = ReleaseRoot + v.FileName;
                v.Label = "Vulkan（用显卡推理，推荐）";
                list.Add(v);

                BackendInfo c = new BackendInfo();
                c.Backend = BackendCpu;
                c.FileName = "llama-" + Tag + "-bin-win-cpu-x64.zip";
                c.SizeBytes = 25270000L;
                c.Url = ReleaseRoot + c.FileName;
                c.Label = "CPU（不用显卡）";
                list.Add(c);

                return list;
            }
        }

        public static BackendInfo BackendOf(string backend)
        {
            foreach (BackendInfo b in Backends)
            {
                if (b.Backend == backend)
                {
                    return b;
                }
            }
            return Backends[0];
        }

        private static string DirOf(string backend)
        {
            return Path.Combine(ModelStore.RuntimeDir, backend);
        }

        public static string ServerExeOf(string backend)
        {
            return Path.Combine(DirOf(backend), "llama-server.exe");
        }

        public static bool IsReady(string backend)
        {
            return File.Exists(ServerExeOf(backend));
        }

        /// <summary>确保运行时可用；缺就下载并解压，返回 llama-server.exe 路径。</summary>
        public static string Ensure(string backend, Action<long, long> progress, CancellationToken cancel)
        {
            string exe = ServerExeOf(backend);
            if (File.Exists(exe))
            {
                return exe;
            }
            ModelStore.EnsureDirs();
            BackendInfo info = BackendOf(backend);
            string zip = Path.Combine(ModelStore.DownloadsDir, info.FileName);
            if (!File.Exists(zip) || new FileInfo(zip).Length < info.SizeBytes * 0.9)
            {
                Downloader.Fetch(info.Url, zip, progress, cancel);
            }
            Extract(zip, DirOf(backend));
            if (!File.Exists(exe))
            {
                throw new IOException("解压后没有找到 llama-server.exe：" + DirOf(backend));
            }
            // 记录版本，方便排查
            try
            {
                File.WriteAllText(Path.Combine(DirOf(backend), "version.txt"), Tag + " / " + backend);
            }
            catch
            {
            }
            return exe;
        }

        /// <summary>解压 zip 到目录；zip 里若只有一层同名子目录，把内容提上来。</summary>
        private static void Extract(string zipPath, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            string temp = targetDir + ".tmp";
            try
            {
                if (Directory.Exists(temp))
                {
                    Directory.Delete(temp, true);
                }
            }
            catch
            {
            }
            Directory.CreateDirectory(temp);
            ZipFile.ExtractToDirectory(zipPath, temp);

            string[] entries = Directory.GetFileSystemEntries(temp);
            string source = temp;
            if (entries.Length == 1 && Directory.Exists(entries[0]))
            {
                source = entries[0];
            }
            foreach (string file in Directory.GetFiles(source))
            {
                string dest = Path.Combine(targetDir, Path.GetFileName(file));
                if (File.Exists(dest))
                {
                    File.Delete(dest);
                }
                File.Move(file, dest);
            }
            foreach (string dir in Directory.GetDirectories(source))
            {
                string dest = Path.Combine(targetDir, Path.GetFileName(dir));
                if (!Directory.Exists(dest))
                {
                    Directory.CreateDirectory(dest);
                }
                foreach (string file in Directory.GetFiles(dir))
                {
                    string d = Path.Combine(dest, Path.GetFileName(file));
                    if (File.Exists(d))
                    {
                        File.Delete(d);
                    }
                    File.Move(file, d);
                }
            }
            try
            {
                Directory.Delete(temp, true);
            }
            catch
            {
            }
        }

        /// <summary>是否有可用的独立/集成显卡（只用来决定“自动”优先试 Vulkan）。</summary>
        public static bool HasGpu()
        {
            // 1) WMI 查询（不走 wmic.exe，Win11 已经把它当可选组件删掉了）
            try
            {
                System.Management.ManagementObjectSearcher searcher =
                    new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
                StringBuilder names = new StringBuilder();
                foreach (System.Management.ManagementBaseObject item in searcher.Get())
                {
                    object name = item["Name"];
                    if (name != null)
                    {
                        names.Append(name.ToString()).Append(' ');
                    }
                }
                string lower = names.ToString().ToLowerInvariant();
                if (lower.Length > 0)
                {
                    bool gpu = lower.Contains("nvidia") || lower.Contains("geforce")
                        || lower.Contains("radeon") || lower.Contains("amd ")
                        || lower.Contains("arc ") || lower.Contains("intel") ;
                    if (gpu)
                    {
                        return true;
                    }
                    if (lower.Contains("basic display") || lower.Contains("virtual")
                        || lower.Contains("oray") || lower.Contains("mirage"))
                    {
                        return false;
                    }
                }
            }
            catch
            {
            }

            // 2) NVIDIA 命令行（有驱动就一定有）
            try
            {
                using (Process p = new Process())
                {
                    ProcessStartInfo psi = new ProcessStartInfo("nvidia-smi", "-L");
                    psi.UseShellExecute = false;
                    psi.RedirectStandardOutput = true;
                    psi.RedirectStandardError = true;
                    psi.CreateNoWindow = true;
                    p.StartInfo = psi;
                    p.Start();
                    string text = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(4000);
                    if (text != null && text.ToLowerInvariant().Contains("gpu"))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            // 3) 驱动 DLL 启发式：OpenGL ICD 在就说明有厂商驱动
            try
            {
                string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
                string[] marks = new string[] { "nvoglv64.dll", "atio6axx.dll", "igxelpicd64.dll", "vulkan-1.dll" };
                for (int i = 0; i < marks.Length; i++)
                {
                    if (File.Exists(Path.Combine(system32, marks[i])))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }
            return false;
        }
    }
}
