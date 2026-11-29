using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace PaddleOcr.Ort
{
    /// <summary>
    /// 轻量 ONNX Runtime 会话封装：只支持"一个 float 输入张量 -> 第一个 float 输出张量"的模型，
    /// 这也正是 PP-OCRv5 det / rec 的接口形状。
    /// </summary>
    public sealed class OrtSession : IDisposable
    {
        private readonly InferenceSession session;
        private readonly string inputName;
        private readonly string outputName;

        public OrtSession(string modelPath, int threads)
        {
            this.session = CreateSession(modelPath, threads);
            try
            {
                this.inputName = FirstKey(this.session.InputMetadata);
                this.outputName = FirstKey(this.session.OutputMetadata);
            }
            catch
            {
                this.session.Dispose();
                throw;
            }
            if (this.inputName == null)
            {
                this.session.Dispose();
                throw new InvalidOperationException("模型没有输入张量: " + modelPath);
            }
        }

        public string InputName
        {
            get { return this.inputName; }
        }

        public string OutputName
        {
            get { return this.outputName; }
        }

        private static InferenceSession CreateSession(string modelPath, int threads)
        {
            SessionOptions options = new SessionOptions();
            options.LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR;
            options.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            // 小张量（OCR 单行裁切）上线程过多反而慢：实测 16 逻辑核时 5 线程最优，
            // 15 线程会因同步开销劣化 2~3 倍。默认取 min(5, 核数/2)。
            int count = threads > 0 ? threads : Math.Max(1, Math.Min(5, Environment.ProcessorCount / 2));
            options.IntraOpNumThreads = count;
            options.InterOpNumThreads = 1;
            return new InferenceSession(modelPath, options);
        }

        private static string FirstKey(IReadOnlyDictionary<string, NodeMetadata> metadata)
        {
            if (metadata == null)
            {
                return null;
            }
            foreach (KeyValuePair<string, NodeMetadata> item in metadata)
            {
                return item.Key;
            }
            return null;
        }

        /// <summary>运行一次推理，返回输出数据与形状。</summary>
        public float[] Run(float[] data, int[] dims, out int[] outDims, out string outName)
        {
            DenseTensor<float> tensor = new DenseTensor<float>(new Memory<float>(data), dims);
            List<NamedOnnxValue> feed = new List<NamedOnnxValue>();
            feed.Add(NamedOnnxValue.CreateFromTensor<float>(this.inputName, tensor));

            using (IDisposableReadOnlyCollection<DisposableNamedOnnxValue> results = this.session.Run(feed))
            {
                if (results.Count == 0)
                {
                    throw new InvalidOperationException("模型没有输出: " + this.inputName);
                }
                DisposableNamedOnnxValue first = results[0];
                Tensor<float> output = first.AsTensor<float>();
                outDims = output.Dimensions.ToArray();
                outName = first.Name;
                return output.ToArray();
            }
        }

        public void Dispose()
        {
            this.session.Dispose();
        }
    }
}
