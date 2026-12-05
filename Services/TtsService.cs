using System.Diagnostics;
using System.Text;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Novel.Services
{
    /// <summary>一个朗读片段：文本、音色及其在章节纯文本中的偏移（用于高亮）。</summary>
    public sealed class TtsSegment
    {
        public string Text { get; init; } = "";

        /// <summary>edge-tts 音色 id；默认旁白「晓伊」。</summary>
        public string Voice { get; init; } = VoiceCatalog.NarratorVoice;

        public int Start { get; init; }
        public int End { get; init; }
    }

    /// <summary>
    /// 朗读服务：调用 edge-tts 命令行逐句合成 MP3（片段携带音色：旁白「晓伊」，
    /// 角色按人物分配，见 VoiceCatalog），用 MediaPlayer 顺序播放；合成与播放流水线化（预合成下一句）。
    /// </summary>
    public sealed class TtsService
    {
        public static TtsService Instance { get; } = new();

        /// <summary>进度回调（UI 线程外触发，订阅方自行调度）：当前句索引、总句数、是否暂停。</summary>
        public event Action<int, int, bool>? ProgressChanged;

        /// <summary>当前句音频播放比例 0–1（UI 线程外触发，订阅方自行调度）；用于轨道播放头连续滑动。</summary>
        public event Action<TtsSegment, double>? PlaybackProgress;

        /// <summary>开始朗读某句（用于编辑器高亮），参数为片段；UI 线程外触发。</summary>
        public event Action<TtsSegment>? SegmentStarted;

        /// <summary>朗读结束或失败停止（reason 为提示文本，空表示正常结束）。</summary>
        public event Action<string>? Stopped;

        /// <summary>语速倍率（0.5 – 2），自下一句生效。</summary>
        public double Rate { get; set; } = 1.0;

        private static readonly string WorkDir = Path.Combine(Path.GetTempPath(), "MoJiangTTS");

        /// <summary>后台预制好的音频：文本 + 音色 + 语速 → MP3 路径；播放时优先复用，不再联网合成。</summary>
        private static readonly Dictionary<string, string> _fileCache = new();

        private double _volume = 1.0;

        private MediaPlayer? _player;
        private Timer? _progressTimer;
        private TtsSegment? _playingSegment;
        private long _segmentSwitchTick;
        private readonly List<TtsSegment> _segments = new();
        private readonly Dictionary<int, string> _readyFiles = new();
        private int _index;
        private int _total;
        private bool _active;
        private bool _paused;
        private CancellationTokenSource? _cts;
        private (string Exe, string[] Prefix)? _command;

        public bool IsActive => _active;
        public bool IsPaused => _paused;
        public int CurrentIndex => _index;
        public int Total => _total;

        /// <summary>朗读音量（0–1）；由本章配音控制台调节。</summary>
        public double Volume
        {
            get => _volume;
            set
            {
                _volume = Math.Clamp(value, 0, 1);
                if (_player is not null) _player.Volume = _volume;
            }
        }

        /// <summary>预制音频的稳定键：文本 + 音色 + 当前语速档位。</summary>
        public static string CacheKey(string text, string voice)
        {
            var raw = $"{text}\u0001{voice}\u0001{Instance.Rate:0.##}";
            return Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
        }

        /// <summary>登记后台预制好的音频，之后的朗读直接复用。</summary>
        public static void RegisterCachedAudio(string text, string voice, string path)
        {
            lock (_fileCache) _fileCache[CacheKey(text, voice)] = path;
        }

        /// <summary>重新生成配音时清空播放侧缓存引用。</summary>
        public static void ClearAudioCache()
        {
            lock (_fileCache) _fileCache.Clear();
        }

        /// <summary>把纯文本切分为朗读片段（按句末标点 / 换行；超长句再按逗号切），限制在 [start,end) 范围内。</summary>
        public static List<TtsSegment> MakeSegments(string text, int start, int end)
        {
            var segments = new List<TtsSegment>();
            start = Math.Clamp(start, 0, text.Length);
            end = Math.Clamp(end, start, text.Length);
            if (end <= start) return segments;

            var sentenceEnders = new[] { '。', '！', '？', '!', '?', '；', ';', '\n', '\r' };
            var softBreakers = new[] { '，', ',', '、' };
            const int hardLimit = 200;

            var buf = new StringBuilder();
            var bufStart = -1;
            for (var i = start; i < end; i++)
            {
                var ch = text[i];
                if (buf.Length == 0)
                {
                    if (char.IsWhiteSpace(ch)) continue;
                    bufStart = i;
                }
                buf.Append(ch);

                var isEnder = sentenceEnders.Contains(ch);
                var isSoft = softBreakers.Contains(ch);
                if (isEnder || isSoft && buf.Length >= hardLimit || i == end - 1)
                {
                    var segText = buf.ToString().Trim();
                    if (segText.Length > 0)
                    {
                        segments.Add(new TtsSegment
                        {
                            Text = segText,
                            Start = bufStart,
                            End = i + 1,
                        });
                    }
                    buf.Clear();
                }
            }
            return segments;
        }

        /// <summary>启动时预探测命令，避免首次点击朗读时等待探测。</summary>
        public async Task WarmupAsync()
        {
            _command ??= await DetectCommandAsync();
            Log($"warmup: {(_command is null ? "no command" : _command.Value.Exe)}");
        }

        /// <summary>开始朗读一组片段。</summary>
        public async void Play(IReadOnlyList<TtsSegment> segments)
        {
            Stop("");
            if (segments.Count == 0)
            {
                Stopped?.Invoke("本章没有可朗读的内容");
                return;
            }

            _command ??= await DetectCommandAsync();
            if (_command is null)
            {
                Stopped?.Invoke("未找到 edge-tts，请在命令行执行：py -m pip install edge-tts");
                return;
            }

            _segments.Clear();
            _segments.AddRange(segments);
            _total = segments.Count;
            _index = 0;
            _readyFiles.Clear();
            _active = true;
            _paused = false;
            _cts = new CancellationTokenSource();

            // 按音频实际进度采样，驱动轨道播放头连续滑动
            _progressTimer?.Dispose();
            _progressTimer = new Timer(ReportProgress, null, 60, 60);

            EnsurePlayer();
            Directory.CreateDirectory(WorkDir);
            ProgressChanged?.Invoke(_index, _total, _paused);

            try
            {
                var ok = await SynthSegmentAsync(0, _cts.Token);
                if (!_active) return;
                if (!ok)
                {
                    Stop("语音合成失败，请检查网络连接");
                    return;
                }
                StartSegment();
                _ = SynthSegmentAsync(1, _cts.Token);
            }
            catch (OperationCanceledException)
            {
                // 用户停止
            }
        }

        /// <summary>暂停 / 继续播放。</summary>
        public void PauseOrResume()
        {
            if (!_active || _player is null) return;
            _paused = !_paused;
            if (_paused) _player.Pause(); else _player.Play();
            ProgressChanged?.Invoke(_index, _total, _paused);
        }

        /// <summary>停止朗读；reason 非空时通过 Stopped 事件给出提示。</summary>
        public void Stop(string reason = "")
        {
            var wasActive = _active;
            _active = false;
            _paused = false;
            _progressTimer?.Dispose();
            _progressTimer = null;
            _playingSegment = null;
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
            if (_player is not null)
            {
                _player.Pause();
                _player.Source = null;
            }
            if (wasActive || reason.Length > 0)
            {
                Stopped?.Invoke(reason);
            }
        }

        // ———————————————————— 内部 ————————————————————

        private void EnsurePlayer()
        {
            if (_player is not null) return;
            _player = new MediaPlayer
            {
                AudioCategory = MediaPlayerAudioCategory.Speech,
                Volume = _volume,
            };
            _player.MediaOpened += OnMediaOpened;
            _player.MediaEnded += OnMediaEnded;
            _player.MediaFailed += OnMediaFailed;
        }

        private void StartSegment()
        {
            var segment = _segments[_index];
            if (!_readyFiles.TryGetValue(_index, out var file))
            {
                Stop("语音文件缺失");
                return;
            }
            Log($"play {_index}: {file} ({new FileInfo(file).Length} bytes)");
            // 记录切换时刻，采样时短暂避开上一段残留的播放位置
            _segmentSwitchTick = Stopwatch.GetTimestamp();
            _playingSegment = segment;
            _player!.Source = MediaSource.CreateFromUri(new Uri(file));
            _player.Play();
            SegmentStarted?.Invoke(segment);
            ProgressChanged?.Invoke(_index, _total, _paused);
        }

        private void OnMediaOpened(MediaPlayer sender, object args)
        {
            _playingSegment = _active && _index < _segments.Count ? _segments[_index] : null;
        }

        /// <summary>定时采样当前句音频的播放比例（与语音同步）；UI 线程外触发。</summary>
        private void ReportProgress(object? state)
        {
            if (!_active || _paused || _playingSegment is not { } segment) return;
            if ((Stopwatch.GetTimestamp() - _segmentSwitchTick) / (double)Stopwatch.Frequency < 0.15) return;
            try
            {
                var session = _player?.PlaybackSession;
                if (session is null) return;
                var duration = session.NaturalDuration.TotalSeconds;
                if (duration <= 0.05) return;   // 音源尚未就绪
                var ratio = Math.Clamp(session.Position.TotalSeconds / duration, 0, 1);
                PlaybackProgress?.Invoke(segment, ratio);
            }
            catch { }
        }

        private void OnMediaEnded(MediaPlayer sender, object args)
        {
            if (!_active) return;
            _playingSegment = null;
            _index++;
            if (_index >= _total)
            {
                Stop("朗读完毕");
                return;
            }
            ProgressChanged?.Invoke(_index, _total, _paused);

            var index = _index;
            Task.Run(async () =>
            {
                try
                {
                    if (!_readyFiles.ContainsKey(index))
                    {
                        var ok = await SynthSegmentAsync(index, _cts!.Token);
                        if (!_active) return;
                        if (!ok)
                        {
                            Stop("语音合成失败，请检查网络连接");
                            return;
                        }
                    }
                    StartSegment();
                    _ = SynthSegmentAsync(index + 1, _cts!.Token);
                }
                catch (OperationCanceledException) { }
            });
        }

        private void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
        {
            Log($"media failed: {args.ErrorMessage} (extended={args.ExtendedErrorCode})");
            if (_active) Stop("音频播放失败：" + args.ErrorMessage);
        }

        /// <summary>调用 edge-tts 合成第 index 句到临时 MP3。</summary>
        private async Task<bool> SynthSegmentAsync(int index, CancellationToken ct)
        {
            if (index >= _total || _readyFiles.ContainsKey(index)) return true;
            var segment = _segments[index];
            var key = CacheKey(segment.Text, segment.Voice);

            // 后台预制好的音频直接复用，不等到播放时才联网合成
            lock (_fileCache)
                if (_fileCache.TryGetValue(key, out var prepared) && File.Exists(prepared))
                {
                    _readyFiles[index] = prepared;
                    return true;
                }

            var audioFile = Path.Combine(WorkDir, $"seg_{Guid.NewGuid():N}.mp3");
            var ok = await SynthToFileAsync(segment.Text, segment.Voice, audioFile, ct);
            if (ok)
            {
                _readyFiles[index] = audioFile;
                RegisterCachedAudio(segment.Text, segment.Voice, audioFile);
            }
            return ok;
        }

        /// <summary>
        /// 把一句话合成为 MP3 文件（朗读与「导出语音文件」共用）；成功返回 true。
        /// 自动探测 edge-tts 命令；生成文件的目录由调用方负责创建与清理。
        /// </summary>
        public async Task<bool> SynthToFileAsync(string text, string voice, string outputPath, CancellationToken ct)
        {
            _command ??= await DetectCommandAsync();
            if (_command is null) return false;
            var (exe, prefix) = _command.Value;
            var rateArg = Rate switch
            {
                <= 0.6 => "-50%",
                <= 0.85 => "-25%",
                <= 1.1 => "+0%",
                <= 1.35 => "+25%",
                <= 1.75 => "+50%",
                _ => "+100%",
            };

            var textFile = Path.Combine(WorkDir, $"txt_{Guid.NewGuid():N}.txt");
            try
            {
                Directory.CreateDirectory(WorkDir);
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                await File.WriteAllTextAsync(textFile, text, new UTF8Encoding(true), ct);

                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                };
                foreach (var a in prefix) psi.ArgumentList.Add(a);
                psi.ArgumentList.Add("--voice");
                psi.ArgumentList.Add(voice);
                psi.ArgumentList.Add($"--rate={rateArg}");
                psi.ArgumentList.Add("--file");
                psi.ArgumentList.Add(textFile);
                psi.ArgumentList.Add("--write-media");
                psi.ArgumentList.Add(outputPath);

                using var process = Process.Start(psi);
                if (process is null) return false;
                // 必须排空 stdout/stderr，否则子进程输出填满管道后会阻塞到超时
                var outTask = process.StandardOutput.ReadToEndAsync();
                var errTask = process.StandardError.ReadToEndAsync();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    try { process.Kill(true); } catch { }
                    Log("synth: timeout / canceled");
                    throw;
                }
                var stderr = (await errTask).Trim();
                _ = await outTask;

                if (process.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 100)
                {
                    Log($"synth: ok {new FileInfo(outputPath).Length} bytes");
                    return true;
                }
                Log($"synth: fail exit={process.ExitCode} err=[{OneLine(stderr)}]");
                return false;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log($"synth: {ex.GetType().Name}: {ex.Message}");
                return false;
            }
            finally
            {
                try { File.Delete(textFile); } catch { }
            }
        }

        /// <summary>探测可用的 edge-tts 调用方式（edge-tts.exe 或 py/python -m edge_tts）。</summary>
        private static async Task<(string Exe, string[] Prefix)?> DetectCommandAsync()
        {
            var candidates = new List<(string Exe, string[] Prefix)>
            {
                ("edge-tts", Array.Empty<string>()),
                ("py", new[] { "-m", "edge_tts" }),
                ("python", new[] { "-m", "edge_tts" }),
            };
            // 打包应用里 PATH 可能被精简，直接用绝对路径兜底 py.exe
            try
            {
                var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                var pyPath = string.IsNullOrEmpty(windows) ? "" : Path.Combine(windows, "py.exe");
                if (pyPath.Length > 0 && File.Exists(pyPath))
                {
                    candidates.Insert(1, (pyPath, new[] { "-m", "edge_tts" }));
                }
            }
            catch { }

            Log($"detect start · PATH={Environment.GetEnvironmentVariable("PATH")}");
            foreach (var candidate in candidates)
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = candidate.Exe,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                    };
                    foreach (var a in candidate.Prefix) psi.ArgumentList.Add(a);
                    psi.ArgumentList.Add("--version");

                    using var process = Process.Start(psi);
                    if (process is null)
                    {
                        Log($"detect {candidate.Exe}: start returned null");
                        continue;
                    }
                    var outTask = process.StandardOutput.ReadToEndAsync();
                    var errTask = process.StandardError.ReadToEndAsync();
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    await process.WaitForExitAsync(timeout.Token);
                    var stdout = (await outTask).Trim();
                    var stderr = (await errTask).Trim();
                    Log($"detect {candidate.Exe}: exit={process.ExitCode} out=[{OneLine(stdout)}] err=[{OneLine(stderr)}]");
                    if (process.ExitCode == 0) return candidate;
                }
                catch (Exception ex)
                {
                    Log($"detect {candidate.Exe}: {ex.GetType().Name}: {ex.Message}");
                }
            }
            return null;
        }

        private static string OneLine(string? text) =>
            string.IsNullOrEmpty(text) ? "" : text.Replace("\r", " ").Replace("\n", " ").Trim();

        /// <summary>诊断日志（%TEMP%\MoJiangTTS\tts.log），便于定位合成 / 播放故障。</summary>
        private static void Log(string line)
        {
            try
            {
                Directory.CreateDirectory(WorkDir);
                File.AppendAllText(Path.Combine(WorkDir, "tts.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
