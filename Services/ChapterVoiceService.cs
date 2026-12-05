namespace Novel.Services;

/// <summary>
/// 本章配音的后台预制：按对话链把每段台词的语音提前合成为 MP3 并缓存到磁盘，
/// 解码为真实 PCM 包络供波形绘制；生成好的文件同时注册给 TtsService，
/// 播放 / 语音导出直接复用，不再等到点播放时才联网逐句合成。
/// </summary>
public static class ChapterVoiceService
{
    private static readonly object _lock = new();
    private static readonly Dictionary<string, double[]> _envelopes = new();
    private static readonly Dictionary<string, double> _seconds = new();
    private static CancellationTokenSource? _cts;
    private static string _signature = "";
    private static int _total;
    private static int _done;
    private static int _failed;

    /// <summary>预制进度 / 完成（后台线程触发，订阅方需自行切回 UI 线程）。</summary>
    public static event Action? Changed;

    private static string CacheDir => Path.Combine(Path.GetTempPath(), "MoJiangTTS", "cache");

    public static bool IsBuilding => _cts is not null;

    public static string Status
    {
        get
        {
            lock (_lock)
            {
                if (_total == 0) return "本章暂无台词";
                if (_cts is not null) return $"后台生成中 {_done}/{_total} 段";
                var seconds = _seconds.Values.Sum();
                var tail = _failed > 0 ? $" · {_failed} 段失败" : "";
                return $"已就绪 {_done}/{_total} 段 · {Clock(seconds)}{tail}";
            }
        }
    }

    /// <summary>章节 / 台词 / 语速变化后触发；内容未变时不重复生成。</summary>
    public static void Prepare(IReadOnlyList<(string Text, string Voice)> items)
    {
        var unique = items
            .Where(i => !string.IsNullOrWhiteSpace(i.Text))
            .Select(i => (i.Text, i.Voice))
            .Distinct()
            .ToList();
        var signature = string.Join("\u0002", unique.Select(i => TtsService.CacheKey(i.Text, i.Voice)));
        if (signature == _signature) return;

        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        _signature = signature;
        _total = unique.Count;
        _done = 0;
        _failed = 0;
        Changed?.Invoke();
        if (unique.Count == 0)
        {
            _cts = null;
            return;
        }

        _ = Task.Run(async () =>
        {
            using var gate = new SemaphoreSlim(3);
            var jobs = unique.Select(async item =>
            {
                await gate.WaitAsync(cts.Token);
                try
                {
                    await EnsureAsync(item.Text, item.Voice, cts.Token);
                }
                catch (OperationCanceledException) { throw; }
                catch
                {
                    if (ReferenceEquals(_cts, cts)) Interlocked.Increment(ref _failed);
                }
                finally
                {
                    gate.Release();
                    // 被新一轮预制取消的旧任务不再计入进度
                    if (ReferenceEquals(_cts, cts))
                    {
                        Interlocked.Increment(ref _done);
                        Changed?.Invoke();
                    }
                }
            }).ToArray();
            try
            {
                await Task.WhenAll(jobs);
            }
            catch (OperationCanceledException) { return; }
            catch { /* 单段失败已计入 _failed */ }
            finally
            {
                if (ReferenceEquals(_cts, cts)) _cts = null;
                Changed?.Invoke();
            }
        }, cts.Token);
    }

    /// <summary>「重新生成」：丢弃内存与磁盘缓存，强制重新联网合成当前清单。</summary>
    public static void Rebuild(IReadOnlyList<(string Text, string Voice)> items)
    {
        _cts?.Cancel();
        _cts = null;
        _signature = "";
        lock (_lock)
        {
            _envelopes.Clear();
            _seconds.Clear();
        }
        TtsService.ClearAudioCache();
        try
        {
            if (Directory.Exists(CacheDir))
                foreach (var file in Directory.EnumerateFiles(CacheDir, "*.mp3"))
                    File.Delete(file);
        }
        catch { /* 占用中的文件下次生成时覆盖 */ }
        Prepare(items);
    }

    /// <summary>真实音频包络；尚未预制完成时回退到文本占位包络。</summary>
    public static double[] Envelope(string text, string voice, int buckets)
    {
        var key = TtsService.CacheKey(text, voice);
        lock (_lock)
            if (_envelopes.TryGetValue(key, out var env))
                return WaveformService.Resample(env, buckets);
        return WaveformService.SpeechEnvelope(text, buckets);
    }

    /// <summary>该段是否已由真实音频生成（用于区分占位波形）。</summary>
    public static bool IsReady(string text, string voice)
    {
        lock (_lock) return _envelopes.ContainsKey(TtsService.CacheKey(text, voice));
    }

    /// <summary>
    /// 已预制好的配音音频文件；不存在或不完整返回 null。
    /// 播放 / 语音导出直接解码复用，不为这些段重新启动 edge-tts 合成。
    /// </summary>
    public static string? CachedFile(string text, string voice)
    {
        var file = Path.Combine(CacheDir, TtsService.CacheKey(text, voice) + ".mp3");
        if (!File.Exists(file)) return null;
        try { return new FileInfo(file).Length >= 100 ? file : null; }
        catch { return null; }
    }

    private static async Task EnsureAsync(string text, string voice, CancellationToken ct)
    {
        var key = TtsService.CacheKey(text, voice);
        lock (_lock)
            if (_envelopes.ContainsKey(key)) return;

        Directory.CreateDirectory(CacheDir);
        var file = Path.Combine(CacheDir, key + ".mp3");
        if (!File.Exists(file) || new FileInfo(file).Length < 100)
        {
            var ok = await TtsService.Instance.SynthToFileAsync(text, voice, file, ct);
            if (!ok)
            {
                try { File.Delete(file); } catch { }
                throw new InvalidOperationException("edge-tts 合成失败");
            }
        }

        var pcm = WaveformService.DecodePcm(file);
        if (pcm.Length == 0) throw new InvalidOperationException("音频解码失败");
        var env = WaveformService.Envelope(pcm, 256);
        lock (_lock)
        {
            _envelopes[key] = env;
            _seconds[key] = pcm.Length / 44100.0;
        }
        TtsService.RegisterCachedAudio(text, voice, file);
    }

    private static string Clock(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"m\:ss");
}
