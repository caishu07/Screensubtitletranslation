using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace ScreenSubtitlePaddle
{
    /// <summary>内置模型和推理运行时的存放位置与预设下载项。</summary>
    public static class ModelStore
    {
        public const string KindText = "text";
        public const string KindVision = "vision";

        private static string root;

        /// <summary>绿色优先：exe 同目录可写就用它，否则退回 %LOCALAPPDATA%。</summary>
        public static string Root
        {
            get
            {
                if (root != null)
                {
                    return root;
                }
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                string candidate = Path.Combine(exeDir, "vendor");
                try
                {
                    Directory.CreateDirectory(candidate);
                    string probe = Path.Combine(candidate, ".w");
                    File.WriteAllText(probe, "1");
                    File.Delete(probe);
                    root = exeDir;
                }
                catch
                {
                    root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenSubtitlePaddle");
                }
                root = root.TrimEnd('\\');
                return root;
            }
        }

        public static string ModelsDir
        {
            get { return Path.Combine(Root, "models\\llm"); }
        }

        /// <summary>视觉模型单独放一处，免得被当成文字模型列出来。</summary>
        public static string VisionDir
        {
            get { return Path.Combine(Root, "models\\vl"); }
        }

        public static string DirOf(ModelPreset preset)
        {
            if (preset != null && preset.Kind == KindVision)
            {
                return VisionDir;
            }
            return ModelsDir;
        }

        public static string RuntimeDir
        {
            get { return Path.Combine(Root, "vendor\\llama"); }
        }

        public static string DownloadsDir
        {
            get { return Path.Combine(Root, "vendor\\downloads"); }
        }

        public static void EnsureDirs()
        {
            Directory.CreateDirectory(ModelsDir);
            Directory.CreateDirectory(VisionDir);
            Directory.CreateDirectory(RuntimeDir);
            Directory.CreateDirectory(DownloadsDir);
        }

        /// <summary>列出 models\llm 下的 GGUF 主模型（不含 mmproj）。</summary>
        public static List<string> ListTextModels()
        {
            return ListGguf(ModelsDir);
        }

        /// <summary>列出能用视觉的 GGUF：models\vl 里的全部，加上 models\llm 里带 mmproj 的。</summary>
        public static List<string> ListVisionModels()
        {
            List<string> all = ListGguf(VisionDir);
            foreach (string file in ListGguf(ModelsDir))
            {
                if (FindMmproj(file) != null && !all.Contains(file))
                {
                    all.Add(file);
                }
            }
            return all;
        }

        /// <summary>按文件名在 vl / llm 两个目录里找（绝对路径直接用）。</summary>
        public static string ResolveAnywhere(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
            string trimmed = name.Trim();
            if (Path.IsPathRooted(trimmed))
            {
                return File.Exists(trimmed) ? trimmed : null;
            }
            string inVision = Path.Combine(VisionDir, trimmed);
            if (File.Exists(inVision))
            {
                return inVision;
            }
            string inText = Path.Combine(ModelsDir, trimmed);
            if (File.Exists(inText))
            {
                return inText;
            }
            return null;
        }

        private static List<string> ListGguf(string dir)
        {
            List<string> found = new List<string>();
            try
            {
                Directory.CreateDirectory(dir);
                string[] files = Directory.GetFiles(dir, "*.gguf");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string f in files)
                {
                    string name = Path.GetFileName(f);
                    if (name.StartsWith("mmproj", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    found.Add(f);
                }
            }
            catch
            {
            }
            return found;
        }

        /// <summary>同一个文件夹里找 mmproj-*.gguf（有多份时取第一个）。</summary>
        public static string FindMmproj(string modelPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(modelPath);
                if (dir == null || !Directory.Exists(dir))
                {
                    return null;
                }
                string[] files = Directory.GetFiles(dir, "mmproj*.gguf");
                if (files.Length == 0)
                {
                    return null;
                }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                return files[0];
            }
            catch
            {
                return null;
            }
        }

        /// <summary>单文件下载/保留大小，用来判断是不是已经下完了。</summary>
        public static bool IsPresent(ModelPreset preset)
        {
            if (preset == null)
            {
                return false;
            }
            if (!HasFile(preset, preset.FileName, preset.SizeBytes))
            {
                return false;
            }
            if (preset.MmprojName == null)
            {
                return true;
            }
            return HasFile(preset, preset.MmprojName, preset.MmprojSize);
        }

        private static bool HasFile(ModelPreset preset, string fileName, long size)
        {
            string path = Path.Combine(DirOf(preset), fileName);
            try
            {
                if (!File.Exists(path))
                {
                    return false;
                }
                long len = new FileInfo(path).Length;
                return size <= 0 || len >= size;
            }
            catch
            {
                return false;
            }
        }

        public static List<ModelPreset> Presets
        {
            get
            {
                List<ModelPreset> list = new List<ModelPreset>();

                ModelPreset text = new ModelPreset();
                text.Name = "Hy-MT2-1.8B（腾讯混元翻译模型，1.78 GB）";
                text.NameEn = "Hy-MT2-1.8B (Tencent Hunyuan translation model, 1.78 GB)";
                text.Kind = KindText;
                text.FileName = "Hy-MT2-1.8B-Q8_0.gguf";
                text.SizeBytes = 1908528192L;
                text.Url = "https://modelscope.cn/api/v1/models/Tencent-Hunyuan/Hy-MT2-1.8B-GGUF/repo"
                    + "?Revision=master&FilePath=Hy-MT2-1.8B-Q8_0.gguf";
                text.AltUrl = "https://hf-mirror.com/tencent/Hy-MT2-1.8B-GGUF/resolve/main/Hy-MT2-1.8B-Q8_0.gguf";
                list.Add(text);

                ModelPreset vision = new ModelPreset();
                vision.Name = "Qwen2.5-VL-3B-Instruct（视觉翻译，1.80 GB + 0.79 GB）";
                vision.NameEn = "Qwen2.5-VL-3B-Instruct (vision translation, 1.80 GB + 0.79 GB)";
                vision.Kind = KindVision;
                vision.FileName = "Qwen2.5-VL-3B-Instruct-Q4_K_M.gguf";
                vision.SizeBytes = 1929901056L;
                // ModelScope 实测 5 MB/s 上下，hf-mirror 只作备用（国内经常只有几十 KB/s）
                vision.Url = "https://modelscope.cn/api/v1/models/ggml-org/Qwen2.5-VL-3B-Instruct-GGUF/repo"
                    + "?Revision=master&FilePath=Qwen2.5-VL-3B-Instruct-Q4_K_M.gguf";
                vision.AltUrl = "https://hf-mirror.com/ggml-org/Qwen2.5-VL-3B-Instruct-GGUF/resolve/main/Qwen2.5-VL-3B-Instruct-Q4_K_M.gguf";
                vision.MmprojName = "mmproj-Qwen2.5-VL-3B-Instruct-Q8_0.gguf";
                vision.MmprojSize = 844757728L;
                vision.MmprojUrl = "https://modelscope.cn/api/v1/models/ggml-org/Qwen2.5-VL-3B-Instruct-GGUF/repo"
                    + "?Revision=master&FilePath=mmproj-Qwen2.5-VL-3B-Instruct-Q8_0.gguf";
                vision.MmprojAltUrl = "https://hf-mirror.com/ggml-org/Qwen2.5-VL-3B-Instruct-GGUF/resolve/main/mmproj-Qwen2.5-VL-3B-Instruct-Q8_0.gguf";
                list.Add(vision);

                return list;
            }
        }

        public static ModelPreset PresetFor(string kind)
        {
            foreach (ModelPreset p in Presets)
            {
                if (p.Kind == kind)
                {
                    return p;
                }
            }
            return null;
        }

        public static string ModelPath(ModelPreset preset)
        {
            return Path.Combine(DirOf(preset), preset.FileName);
        }

        public static string MmprojPath(ModelPreset preset)
        {
            if (preset == null || preset.MmprojName == null)
            {
                return null;
            }
            return Path.Combine(DirOf(preset), preset.MmprojName);
        }
    }

    public sealed class ModelPreset
    {
        public string Name;
        public string NameEn;
        public string Kind;
        public string FileName;
        public long SizeBytes;
        public string Url;
        public string AltUrl;
        public string MmprojName;
        public long MmprojSize;
        public string MmprojUrl;
        public string MmprojAltUrl;

        /// <summary>按当前界面语言显示的名字；英文缺失时回落中文。</summary>
        public string DisplayName
        {
            get
            {
                if (UiText.Lang == "en" && this.NameEn != null && this.NameEn.Length > 0)
                {
                    return this.NameEn;
                }
                return this.Name;
            }
        }

        public long TotalBytes
        {
            get { return this.SizeBytes + (this.MmprojName == null ? 0L : this.MmprojSize); }
        }

        public string TotalText
        {
            get { return (this.TotalBytes / 1048576.0).ToString("N0") + " MB"; }
        }
    }
}
