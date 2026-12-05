namespace Novel.Services;

/// <summary>
/// 波形包络：把 PCM 或台词文本压成高密度 0–1 包络，供控制台波形图与片段迷你波形绘制。
/// 峰值与 RMS 混合 + 温和压缩，保留真实强弱起伏（不再把所有柱抬到等高），最后做邻域平滑。
/// </summary>
public static class WaveformService
{
    /// <summary>16bit 单声道 PCM → 包络。buckets 越大越细腻（约 2–3px 一根）。</summary>
    public static double[] Envelope(short[] pcm, int buckets)
    {
        var wave = new double[Math.Max(1, buckets)];
        if (pcm is null || pcm.Length == 0) return wave;

        var peak = 0.0;
        for (var b = 0; b < wave.Length; b++)
        {
            var from = (int)((long)b * pcm.Length / wave.Length);
            var to = Math.Max(from + 1, (int)((long)(b + 1) * pcm.Length / wave.Length));
            double sum = 0;
            var max = 0.0;
            var count = 0;
            for (var i = from; i < to && i < pcm.Length; i++)
            {
                var v = Math.Abs(pcm[i] / 32768.0);
                sum += v * v;
                if (v > max) max = v;
                count++;
            }
            if (count == 0) continue;
            var rms = Math.Sqrt(sum / count);
            var value = rms * 0.72 + max * 0.28;
            wave[b] = value;
            if (value > peak) peak = value;
        }
        if (peak > 0.0001)
        {
            for (var b = 0; b < wave.Length; b++)
            {
                var v = wave[b] / peak;
                wave[b] = Math.Pow(v, 0.82) * 0.94 + 0.06;
            }
        }
        return Smooth(wave);
    }

    /// <summary>
    /// 按台词文本生成确定性语音包络：一字一音节、标点停顿、句群呼吸起伏、首尾淡入淡出。
    /// 无需联网 / 临时音频文件，可在 BuildTrack 时即时重建；同一台词始终得到同一形状。
    /// </summary>
    public static double[] SpeechEnvelope(string? text, int buckets)
    {
        var wave = new double[Math.Max(1, buckets)];
        if (string.IsNullOrWhiteSpace(text)) return wave;
        var chars = text.Where(c => !char.IsWhiteSpace(c)).ToArray();
        if (chars.Length == 0) return wave;

        var seed = TextSeed(text);
        for (var b = 0; b < wave.Length; b++)
        {
            var t = (double)b / wave.Length;
            var pos = t * chars.Length;
            var idx = (int)Math.Floor(pos);
            var frac = pos - idx;
            var c = chars[Math.Min(idx, chars.Length - 1)];
            var syllable = Math.Pow(Math.Sin(Math.PI * frac), 0.65);
            var pause = char.IsPunctuation(c) || char.IsSymbol(c) ? 0.08 : 1.0;
            var jitter = 0.52 + 0.48 * Hash01(c, idx, seed);
            var breath = 0.80 + 0.20 * Math.Sin(pos * 0.78 + seed);
            var edge = Math.Min(1, t * 9) * Math.Min(1, (1 - t) * 9);
            wave[b] = Math.Clamp(syllable * pause * jitter * breath * edge, 0, 1);
        }
        return Smooth(wave);
    }

    /// <summary>把音频文件（mp3 / wav）解码为 44.1kHz / mono / 16bit PCM，供真实波形绘制。</summary>
    public static short[] DecodePcm(string path)
    {
        if (!File.Exists(path)) return Array.Empty<short>();
        var samples = new List<float>();
        using (var reader = new NAudio.Wave.AudioFileReader(path))
        {
            NAudio.Wave.ISampleProvider provider = reader;
            if (provider.WaveFormat.Channels == 2)
                provider = new NAudio.Wave.SampleProviders.StereoToMonoSampleProvider(provider);
            if (provider.WaveFormat.SampleRate != 44100)
                provider = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(provider, 44100);
            var buffer = new float[8192];
            int read;
            while ((read = provider.Read(buffer, 0, buffer.Length)) > 0)
                for (var i = 0; i < read; i++) samples.Add(buffer[i]);
        }
        var pcm = new short[samples.Count];
        for (var i = 0; i < pcm.Length; i++)
            pcm[i] = (short)Math.Clamp(samples[i] * 32767f, short.MinValue, short.MaxValue);
        return pcm;
    }

    /// <summary>把包络线性重采样到任意桶数（真实音频包络按片段宽度铺放时使用）。</summary>
    public static double[] Resample(double[] source, int buckets)
    {
        var result = new double[Math.Max(1, buckets)];
        if (source.Length == 0) return result;
        if (source.Length == 1)
        {
            Array.Fill(result, source[0]);
            return result;
        }
        for (var i = 0; i < result.Length; i++)
        {
            var pos = (double)i / result.Length * (source.Length - 1);
            var lo = (int)Math.Floor(pos);
            var hi = Math.Min(source.Length - 1, lo + 1);
            result[i] = source[lo] + (source[hi] - source[lo]) * (pos - lo);
        }
        return result;
    }

    /// <summary>三点加权平滑：去掉锯齿毛刺，但保留音节的细密起伏。</summary>
    private static double[] Smooth(double[] wave)
    {
        if (wave.Length < 3) return wave;
        var result = new double[wave.Length];
        for (var i = 0; i < wave.Length; i++)
        {
            var a = wave[Math.Max(0, i - 1)];
            var b = wave[i];
            var c = wave[Math.Min(wave.Length - 1, i + 1)];
            result[i] = a * 0.18 + b * 0.64 + c * 0.18;
        }
        return result;
    }

    private static double TextSeed(string text)
    {
        unchecked
        {
            var hash = 17;
            foreach (var c in text) hash = hash * 31 + c;
            return (hash & 0xFFFF) / 65535.0 * Math.PI * 2;
        }
    }

    private static double Hash01(char c, int index, double seed)
    {
        unchecked
        {
            var h = (int)(c * 2654435761u)
                    ^ (int)((uint)index * 2246822519u)
                    ^ (int)(seed * 1000);
            h ^= h >> 13;
            return (h & 0xFFFF) / 65535.0;
        }
    }
}
