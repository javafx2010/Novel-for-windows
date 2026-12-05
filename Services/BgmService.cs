using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace Novel.Services
{
    /// <summary>BGM 预设：一组和弦频率 + 波形 + 节拍，实时合成为循环 WAV。</summary>
    public sealed class BgmTrack
    {
        public required string Id { get; init; }
        public required string Emoji { get; init; }
        public required string Name { get; init; }
        public required string Desc { get; init; }

        /// <summary>和弦频率序列（Hz），按节拍轮转。</summary>
        public required double[][] Chords { get; init; }

        /// <summary>波形：sine / triangle / sawtooth。</summary>
        public string Wave { get; init; } = "sine";

        /// <summary>单个节拍时长（秒）。</summary>
        public double Beat { get; init; } = 0.6;

        /// <summary>工程资源目录里的外部音频相对路径；非空时不再合成，直接播放该文件。</summary>
        public string FilePath { get; init; } = "";

        public bool IsExternal => FilePath.Length > 0;
    }

    /// <summary>BGM 预设目录（与原型 9 首氛围乐对齐）。</summary>
    public static class BgmCatalog
    {
        public static readonly BgmTrack[] Tracks =
        {
            new()
            {
                Id = "stars", Emoji = "✦", Name = "拾星", Desc = "空灵高音铺垫，适合仰望与独白",
                Chords = new[] { new[] { 523.25, 659.25, 783.99 }, new[] { 440.0, 554.37, 659.25 } },
                Wave = "sine", Beat = 0.9,
            },
            new()
            {
                Id = "nightflight", Emoji = "✈", Name = "夜航", Desc = "低回三角波，长夜赶路",
                Chords = new[] { new[] { 220.0, 261.63, 329.63 }, new[] { 196.0, 246.94, 293.66 } },
                Wave = "triangle", Beat = 0.8,
            },
            new()
            {
                Id = "clock", Emoji = "◷", Name = "钟摆", Desc = "规律的锯齿脉动，悬疑倒计时",
                Chords = new[] { new[] { 174.61, 220.0 }, new[] { 164.81, 207.65 } },
                Wave = "sawtooth", Beat = 0.5,
            },
            new()
            {
                Id = "fog", Emoji = "☁", Name = "雾原", Desc = "低沉绵长，荒原与废墟",
                Chords = new[] { new[] { 130.81, 155.56, 196.0 }, new[] { 123.47, 146.83, 185.0 } },
                Wave = "sine", Beat = 1.1,
            },
            new()
            {
                Id = "tide", Emoji = "≈", Name = "潮汐", Desc = "起伏的三角波，回忆与告别",
                Chords = new[] { new[] { 293.66, 349.23, 440.0 }, new[] { 261.63, 329.63, 392.0 } },
                Wave = "triangle", Beat = 0.7,
            },
            new()
            {
                Id = "embers", Emoji = "❂", Name = "余烬", Desc = "微温的拨弦感，市井小店",
                Chords = new[] { new[] { 349.23, 440.0, 523.25 }, new[] { 329.63, 415.3, 493.88 } },
                Wave = "triangle", Beat = 0.55,
            },
            new()
            {
                Id = "homeward", Emoji = "➤", Name = "归途", Desc = "明亮上行，收束与和解",
                Chords = new[] { new[] { 261.63, 329.63, 392.0, 523.25 }, new[] { 392.0, 493.88, 587.33 } },
                Wave = "sine", Beat = 0.65,
            },
            new()
            {
                Id = "storm", Emoji = "⚡", Name = "风暴", Desc = "急促锯齿波，冲突与追逐",
                Chords = new[] { new[] { 146.83, 185.0, 233.08 }, new[] { 155.56, 196.0, 246.94 } },
                Wave = "sawtooth", Beat = 0.4,
            },
            new()
            {
                Id = "dawn", Emoji = "☀", Name = "黎明", Desc = "暖色正弦，希望开场",
                Chords = new[] { new[] { 329.63, 415.3, 493.88 }, new[] { 349.23, 440.0, 523.25 } },
                Wave = "sine", Beat = 0.75,
            },
        };

        /// <summary>内置曲目，或以 asset: 引用的工程外部音频。</summary>
        public static BgmTrack? Find(string? id) =>
            string.IsNullOrEmpty(id) ? null
            : id.StartsWith(ProjectAssets.IdPrefix, StringComparison.Ordinal)
                ? ProjectAssets.FindAudio(id)
                : Tracks.FirstOrDefault(t => t.Id == id);

        /// <summary>内置曲目 + 当前工程导入的音频（设计抽屉卡片 / 控制台下拉共用）。</summary>
        public static IEnumerable<BgmTrack> AllTracks => Tracks.Concat(ProjectAssets.AudioTracks);
    }

    /// <summary>
    /// 场景 BGM 播放服务：把预设和弦合成为内存 WAV 循环播放（零外部音频文件）。
    /// </summary>
    public sealed class BgmService
    {
        public static BgmService Instance { get; } = new();

        /// <summary>BGM 开始播放（参数为场景名，用于状态栏提示）。</summary>
        public event Action<string>? Started;

        /// <summary>BGM 停止。</summary>
        public event Action? Stopped;

        public bool IsPlaying { get; private set; }
        public string CurrentName { get; private set; } = "";

        private MediaPlayer? _player;
        private static readonly string WorkDir = Path.Combine(Path.GetTempPath(), "MoJiangBGM");

        // 试听实时调制：目标音量 / 淡入状态
        private double _targetVolume = 0.5;
        private bool _fading;
        private long _fadeStart;
        private DispatcherQueueTimer? _fadeTimer;

        // 波形图点击定位：媒体尚未打开时先记下，MediaOpened 后再应用
        private TimeSpan? _pendingSeek;

        /// <summary>播放某场景的 BGM；再次调用同一场景则停止（开关语义）。</summary>
        public void Toggle(Models.Scene scene)
        {
            if (IsPlaying && CurrentName == scene.Name)
            {
                Stop();
                return;
            }
            var track = BgmCatalog.Find(scene.BgmId);
            if (track is null)
            {
                Stop();
                Started?.Invoke($"「{scene.Name}」未配置 BGM");
                return;
            }
            Play(track, scene.Name, scene.BgmVolume, scene.BgmLoop, scene.BgmFade);
        }

        public void Play(BgmTrack track, string name, double volume, bool loop, bool fade = false)
        {
            Stop();
            try
            {
                string file;
                if (track.IsExternal)
                {
                    // 工程音频：直接播放资源目录里的文件，不再合成 WAV
                    file = ProjectAssets.Resolve(track.FilePath)
                           ?? throw new FileNotFoundException("工程尚未保存，无法定位音频", track.FilePath);
                    if (!File.Exists(file))
                        throw new FileNotFoundException("工程音频文件缺失", file);
                }
                else
                {
                    Directory.CreateDirectory(WorkDir);
                    file = Path.Combine(WorkDir, $"bgm_{track.Id}.wav");
                    SynthToFile(track, file);
                }
                if (_player is null)
                {
                    _player = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.Media };
                    _player.MediaOpened += OnPlayerOpened;
                }
                _player.IsLoopingEnabled = loop;
                _targetVolume = Math.Clamp(volume, 0, 1);
                _player.Volume = fade ? 0 : _targetVolume;
                _player.Source = MediaSource.CreateFromUri(new Uri(file));
                _player.Play();
                IsPlaying = true;
                CurrentName = name;
                Started?.Invoke(name);
                if (fade) StartFadeIn();
            }
            catch
            {
                _pendingSeek = null;
                IsPlaying = false;
                CurrentName = "";
                Started?.Invoke("BGM 播放失败（合成或工程音频缺失）");
            }
        }

        public void Stop()
        {
            _fadeTimer?.Stop();
            _fading = false;
            _pendingSeek = null;
            if (_player is not null)
            {
                _player.Pause();
                _player.Source = null;
            }
            if (IsPlaying) Stopped?.Invoke();
            IsPlaying = false;
            CurrentName = "";
        }

        /// <summary>朗读暂停时同步暂停 BGM，保留播放位置。</summary>
        public void Pause()
        {
            if (!IsPlaying || _player is null) return;
            try { _player.Pause(); } catch { }
        }

        /// <summary>朗读继续时恢复 BGM。</summary>
        public void Resume()
        {
            if (!IsPlaying || _player is null) return;
            try { _player.Play(); } catch { }
        }

        /// <summary>当前播放位置（供波形图进度显示）。</summary>
        public TimeSpan Position
        {
            get
            {
                try { return _player?.PlaybackSession?.Position ?? TimeSpan.Zero; }
                catch { return TimeSpan.Zero; }
            }
        }

        /// <summary>点击波形定位；媒体尚未打开时先记下，MediaOpened 后再应用。</summary>
        public void Seek(TimeSpan position)
        {
            if (IsPlaying && _player?.PlaybackSession is { } session)
            {
                try { session.Position = position; return; } catch { }
            }
            _pendingSeek = position;
        }

        private void OnPlayerOpened(MediaPlayer sender, object args)
        {
            if (_pendingSeek is not { } at) return;
            _pendingSeek = null;
            try { sender.PlaybackSession.Position = at; } catch { }
        }

        /// <summary>控制台音量实时调节：淡入过程中只改目标值，不打断渐变。</summary>
        public void SetVolume(double volume)
        {
            _targetVolume = Math.Clamp(volume, 0, 1);
            if (!_fading && IsPlaying && _player is not null) _player.Volume = _targetVolume;
        }

        /// <summary>控制台循环开关实时生效。</summary>
        public void SetLoop(bool loop)
        {
            if (_player is not null) _player.IsLoopingEnabled = loop;
        }

        /// <summary>淡入：约 0.9 秒把音量从 0 缓入到目标值（导出混音另有 BgmFade 处理）。</summary>
        private void StartFadeIn()
        {
            _fadeTimer?.Stop();
            if (Novel.App.DispatcherQueue is not { } dq || _player is null)
            {
                if (_player is not null) _player.Volume = _targetVolume;
                return;
            }
            _fadeStart = Environment.TickCount64;
            _fading = true;
            _fadeTimer ??= CreateFadeTimer(dq);
            _fadeTimer.Start();
        }

        private DispatcherQueueTimer CreateFadeTimer(DispatcherQueue dq)
        {
            var timer = dq.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(50);
            timer.Tick += (_, _) =>
            {
                if (!IsPlaying || !_fading || _player is null)
                {
                    _fading = false;
                    timer.Stop();
                    return;
                }
                var t = (Environment.TickCount64 - _fadeStart) / 900.0;
                if (t >= 1)
                {
                    _player.Volume = _targetVolume;
                    _fading = false;
                    timer.Stop();
                    return;
                }
                _player.Volume = _targetVolume * t * t;
            };
            return timer;
        }

        // ———————————————————— 合成 ————————————————————

        /// <summary>BGM 与语音导出共用的采样率。</summary>
        public const int SampleRate = 44100;

        /// <summary>循环段总时长（秒）：内置曲目按和弦 × 4 拍，工程音频按解码后的实际长度。</summary>
        public static double LoopSeconds(BgmTrack track) => track.IsExternal
            ? Math.Max(0.1, RenderPcm(track).Length / (double)SampleRate)
            : track.Beat * track.Chords.Length * 4;

        private static readonly Dictionary<string, short[]> _externalPcm = new();

        /// <summary>切换工程 / 导入音频后清空外部音频解码缓存。</summary>
        public static void InvalidateExternalCache()
        {
            lock (_externalPcm) _externalPcm.Clear();
        }

        /// <summary>把工程音频解码为 44.1kHz / mono / 16bit PCM（波形与语音导出混音共用）。</summary>
        private static short[] DecodeExternal(BgmTrack track)
        {
            lock (_externalPcm)
                if (_externalPcm.TryGetValue(track.FilePath, out var cached)) return cached;

            var path = ProjectAssets.Resolve(track.FilePath);
            if (path is null || !File.Exists(path)) return Array.Empty<short>();

            var samples = new List<float>();
            using (var reader = new NAudio.Wave.AudioFileReader(path))
            {
                NAudio.Wave.ISampleProvider provider = reader;
                if (provider.WaveFormat.Channels == 2)
                    provider = new NAudio.Wave.SampleProviders.StereoToMonoSampleProvider(provider);
                if (provider.WaveFormat.SampleRate != SampleRate)
                    provider = new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(provider, SampleRate);
                var buffer = new float[8192];
                int read;
                while ((read = provider.Read(buffer, 0, buffer.Length)) > 0)
                    for (var i = 0; i < read; i++) samples.Add(buffer[i]);
            }
            var pcm = new short[samples.Count];
            for (var i = 0; i < pcm.Length; i++)
                pcm[i] = (short)Math.Clamp(samples[i] * 32767f, short.MinValue, short.MaxValue);

            lock (_externalPcm) _externalPcm[track.FilePath] = pcm;
            return pcm;
        }

        /// <summary>循环段的波形包络（0–1），供控制台波形图绘制；buckets 由调用方按像素密度给定。</summary>
        public static double[] RenderWaveform(BgmTrack track, int buckets = 120) =>
            WaveformService.Envelope(RenderPcm(track), buckets);

        /// <summary>
        /// 内置曲目合成一段 16 拍循环 PCM（44.1kHz / mono / 16bit）；
        /// 工程外部音频则解码原文件。两者都供播放写 WAV / 语音导出按场景混音。
        /// </summary>
        public static short[] RenderPcm(BgmTrack track) =>
            track.IsExternal ? DecodeExternal(track) : RenderSynthPcm(track);

        private static short[] RenderSynthPcm(BgmTrack track)
        {
            var beatSamples = (int)(SampleRate * track.Beat);
            var steps = track.Chords.Length * 4;
            var totalSamples = beatSamples * steps;
            var pcm = new short[totalSamples];

            var attack = (int)(SampleRate * 0.02);
            var release = (int)(SampleRate * Math.Min(0.25, track.Beat * 0.5));

            for (var step = 0; step < steps; step++)
            {
                var chord = track.Chords[step / 4 % track.Chords.Length];
                var offset = step * beatSamples;
                for (var i = 0; i < beatSamples && offset + i < totalSamples; i++)
                {
                    var t = (double)i / SampleRate;
                    var envelope = i < attack ? i / (double)attack
                        : i > beatSamples - release ? (beatSamples - i) / (double)release
                        : 1.0;
                    envelope = Math.Clamp(envelope, 0, 1) * 0.28;

                    double sample = 0;
                    foreach (var freq in chord)
                    {
                        sample += Waveform(track.Wave, freq * t);
                    }
                    sample /= chord.Length;

                    pcm[offset + i] = (short)Math.Clamp(sample * envelope * 32767, short.MinValue, short.MaxValue);
                }
            }
            return pcm;
        }

        /// <summary>合成一段 16 拍循环并写入 WAV 文件（播放用）。</summary>
        private static void SynthToFile(BgmTrack track, string file)
        {
            var pcm = RenderPcm(track);
            var data = new byte[pcm.Length * 2];
            for (var i = 0; i < pcm.Length; i++)
            {
                data[i * 2] = (byte)(pcm[i] & 0xFF);
                data[i * 2 + 1] = (byte)((pcm[i] >> 8) & 0xFF);
            }

            using var stream = File.Create(file);
            WriteWavHeader(stream, pcm.Length, SampleRate);
            stream.Write(data, 0, data.Length);
        }

        /// <summary>相位 0–1 的基础波形。</summary>
        private static double Waveform(string wave, double t)
        {
            var phase = t - Math.Floor(t);
            return wave switch
            {
                "triangle" => 4 * Math.Abs(phase - 0.5) - 1,
                "sawtooth" => 2 * phase - 1,
                _ => Math.Sin(2 * Math.PI * phase),
            };
        }

        private static void WriteWavHeader(Stream stream, int samples, int sampleRate)
        {
            var byteRate = sampleRate * 2;
            var span = stream;
            using var writer = new BinaryWriter(span, System.Text.Encoding.UTF8, leaveOpen: true);
            writer.Write("RIFF"u8);
            writer.Write(36 + samples * 2);
            writer.Write("WAVE"u8);
            writer.Write("fmt "u8);
            writer.Write(16);
            writer.Write((short)1); // PCM
            writer.Write((short)1); // mono
            writer.Write(sampleRate);
            writer.Write(byteRate);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(samples * 2);
        }
    }
}
