using System.Text;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Novel.Models;

namespace Novel.Services
{
    /// <summary>
    /// 语音文件导出：按轨道泳道的角色音色逐段配音（无台词轨道时回退为正文旁白朗读），
    /// 把章节内场景配置的 BGM 按时间轴叠加混音，最终写出一个 44.1kHz / 单声道 / 16bit WAV。
    /// 复用 TtsService（edge-tts）与 BgmService（内置 9 首合成氛围乐），无额外音频素材依赖。
    /// </summary>
    public static class AudioExportService
    {
        /// <summary>导出范围。</summary>
        public enum Scope { Chapter, Volume, Book }

        private const int SampleRate = BgmService.SampleRate;
        private const double ChapterGapSeconds = 0.8;
        private const double SequentialGapSeconds = 0.25;
        private const double TailSeconds = 0.4;

        /// <summary>合成 BGM 时已带 0.28 的幅度包络，这里适当补偿，使其与语音音量平衡。</summary>
        private const double BgmGain = 1.5;

        public sealed record Options(
            string OutputPath,
            Scope Range,
            NovelProject Project,
            IReadOnlyList<Volume> Volumes,
            IReadOnlyList<Character> Characters,
            Chapter? CurrentChapter);

        public sealed record Progress(int Done, int Total, string Message);

        /// <summary>一段待合成语音；Start &lt; 0 表示按正文顺序拼接，否则按轨道时间轴放置。</summary>
        private sealed record Speech(string Text, string Voice, double Start);

        /// <summary>一段场景 BGM；Duration &lt; 0 表示铺到本章语音结束。</summary>
        private sealed record BgmSpan(double Start, double Duration, short[] Pcm,
            double Volume, bool Loop, bool Fade);

        private sealed record ChapterPlan(string Title, List<Speech> Speeches, List<BgmSpan> Bgms);

        /// <summary>
        /// 执行导出；返回可展示的结果摘要。失败抛出 InvalidOperationException，
        /// 取消抛出 OperationCanceledException。进度通过 IProgress 报告。
        /// </summary>
        public static async Task<string> ExportAsync(
            Options options, IProgress<Progress>? progress, CancellationToken ct)
        {
            var chapters = CollectChapters(options);
            if (chapters.Count == 0)
                throw new InvalidOperationException("请先打开工程并选择一个章节");

            var plans = chapters.Select(c => BuildPlan(c, options.Project, options.Characters)).ToList();
            var speeches = plans.SelectMany(p => p.Speeches).ToList();
            if (speeches.Count == 0)
                throw new InvalidOperationException("所选范围内没有可配音的内容（台词或正文均为空）");

            var tts = TtsService.Instance;
            // 后台已预制的配音直接解码复用，只有缺失的段才临时联网合成
            var cachedFiles = speeches
                .Select(s => ChapterVoiceService.CachedFile(s.Text, s.Voice))
                .ToArray();
            var reuseCount = cachedFiles.Count(f => f is not null);
            var needSynth = reuseCount < speeches.Count;
            if (needSynth) await tts.WarmupAsync();
            var workDir = Path.Combine(Path.GetTempPath(), "MoJiangAudioExport", Guid.NewGuid().ToString("N"));
            if (needSynth) Directory.CreateDirectory(workDir);

            var speechPcms = new float[speeches.Count][];
            var done = 0;
            try
            {
                progress?.Report(new Progress(0, speeches.Count,
                    needSynth ? "正在准备配音…" : "正在整理已预制的配音…"));
                using var gate = new SemaphoreSlim(3);
                var tasks = Enumerable.Range(0, speeches.Count).Select(async i =>
                {
                    await gate.WaitAsync(ct);
                    try
                    {
                        var prepared = cachedFiles[i];
                        var mp3 = prepared ?? Path.Combine(workDir, $"speech_{i:D5}.mp3");
                        if (prepared is null)
                        {
                            var ok = await tts.SynthToFileAsync(speeches[i].Text, speeches[i].Voice, mp3, ct);
                            if (!ok)
                                throw new InvalidOperationException(
                                    $"第 {i + 1} 段语音合成失败（请检查 edge-tts 与网络连接）");
                        }
                        speechPcms[i] = await Task.Run(() => DecodeMp3(mp3), ct);
                        if (prepared is null) { try { File.Delete(mp3); } catch { } }
                    }
                    finally
                    {
                        var d = Interlocked.Increment(ref done);
                        progress?.Report(new Progress(d, speeches.Count,
                            needSynth ? $"正在配音 {d}/{speeches.Count}"
                                      : $"正在整理预制配音 {d}/{speeches.Count}"));
                        gate.Release();
                    }
                });
                await Task.WhenAll(tasks);

                progress?.Report(new Progress(speeches.Count, speeches.Count, "正在混入场景 BGM…"));
                var mix = await Task.Run(() => Mix(plans, speechPcms, ct), ct);
                ct.ThrowIfCancellationRequested();

                progress?.Report(new Progress(speeches.Count, speeches.Count, "正在写入语音文件…"));
                await Task.Run(() => WriteWav(options.OutputPath, mix), ct);

                var bgmCount = plans.Sum(p => p.Bgms.Count);
                var seconds = mix.Length / (double)SampleRate;
                return $"已导出 {chapters.Count} 章 · {speeches.Count} 段配音 · {bgmCount} 段场景 BGM · " +
                       $"时长 {TimeSpan.FromSeconds(seconds):mm\\:ss}" +
                       (reuseCount > 0 ? $" · 复用 {reuseCount} 段预制配音" : "");
            }
            finally
            {
                try { Directory.Delete(workDir, true); } catch { }
            }
        }

        // ———————————————————— 范围与计划 ————————————————————

        private static List<Chapter> CollectChapters(Options o)
        {
            if (o.Range == Scope.Book)
                return o.Volumes.SelectMany(v => v.Chapters).ToList();

            var current = o.CurrentChapter;
            if (current is null) return new List<Chapter>();
            if (o.Range == Scope.Chapter) return new List<Chapter> { current };

            var volume = o.Volumes.FirstOrDefault(v => v.Chapters.Contains(current));
            return volume?.Chapters.ToList() ?? new List<Chapter> { current };
        }

        private static ChapterPlan BuildPlan(
            Chapter chapter, NovelProject project, IReadOnlyList<Character> characters)
        {
            var speeches = new List<Speech>();
            if (chapter.Track is { } chapterTrack)
            {
                // 与轨道上的虚线对话链同源：跨泳道按时间顺序，同起点按泳道原顺序稳定排列
                foreach (var node in TrackLayoutService.OrderDialogues(chapterTrack))
                {
                    var lane = node.Lane;
                    var character = characters.FirstOrDefault(c => c.Id == lane.CharId);
                    var laneVoice = lane.Unbound || lane.CharId == Guid.Empty
                        ? VoiceCatalog.NarratorVoice
                        : VoiceCatalog.ResolveVoice(character);
                    // 文本与后台预制保持完全同源（不 Trim），否则缓存键对不上会误判成未预制
                    var text = node.Clip.Text ?? "";
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    var voice = node.Clip.Type == "旁白" ? VoiceCatalog.NarratorVoice : laneVoice;
                    speeches.Add(new Speech(text, voice, node.Clip.Start));
                }
            }

            // 轨道没有台词时回退到章节正文，按句切分、旁白音色顺序朗读
            if (speeches.Count == 0)
            {
                chapter.EnsurePlainText();
                var text = chapter.PlainText ?? "";
                foreach (var seg in TtsService.MakeSegments(text, 0, text.Length))
                    speeches.Add(new Speech(seg.Text, VoiceCatalog.NarratorVoice, -1));
            }

            var bgms = new List<BgmSpan>();
            var pcmCache = new Dictionary<string, short[]>();
            static short[] Pcm(BgmTrack track, Dictionary<string, short[]> cache)
            {
                if (!cache.TryGetValue(track.Id, out var pcm))
                {
                    pcm = BgmService.RenderPcm(track);
                    cache[track.Id] = pcm;
                }
                return pcm;
            }

            // 优先按轨道上的场景标注铺 BGM（起止时间 = TrackMark.Start / Dur）
            var marks = chapter.Track?.Scenes ?? new List<TrackMark>();
            foreach (var mark in marks)
            {
                var scene = project.Scenes.FirstOrDefault(s => s.Id == mark.RefId);
                var track = BgmCatalog.Find(scene?.BgmId);
                if (scene is null || track is null) continue;
                bgms.Add(new BgmSpan(
                    Math.Max(0, mark.Start), Math.Max(0.5, mark.Dur), Pcm(track, pcmCache),
                    Math.Clamp(scene.BgmVolume, 0, 1), scene.BgmLoop, scene.BgmFade));
            }

            // 场景只关联了章节、没在轨道上标注：整章铺底
            if (bgms.Count == 0)
            {
                foreach (var scene in project.Scenes.Where(s => s.ChapterIds.Contains(chapter.Id)))
                {
                    var track = BgmCatalog.Find(scene.BgmId);
                    if (track is null) continue;
                    bgms.Add(new BgmSpan(
                        0, -1, Pcm(track, pcmCache),
                        Math.Clamp(scene.BgmVolume, 0, 1), scene.BgmLoop, scene.BgmFade));
                }
            }

            return new ChapterPlan(chapter.Title, speeches, bgms);
        }

        // ———————————————————— 解码与混音 ————————————————————

        /// <summary>把 edge-tts 的 MP3 解码为 44.1kHz / mono / float PCM。</summary>
        private static float[] DecodeMp3(string path)
        {
            using var reader = new AudioFileReader(path);
            ISampleProvider provider = reader;
            if (provider.WaveFormat.Channels == 2)
                provider = new StereoToMonoSampleProvider(provider);
            if (provider.WaveFormat.SampleRate != SampleRate)
                provider = new WdlResamplingSampleProvider(provider, SampleRate);

            var samples = new List<float>();
            var buffer = new float[8192];
            int read;
            while ((read = provider.Read(buffer, 0, buffer.Length)) > 0)
            {
                for (var i = 0; i < read; i++) samples.Add(buffer[i]);
            }
            return samples.ToArray();
        }

        private static float[] Mix(
            List<ChapterPlan> plans, float[][] speechPcms, CancellationToken ct)
        {
            var voices = new List<(int Offset, float[] Data)>();
            var bgms = new List<(int Offset, BgmSpan Span)>();
            var speechIndex = 0;
            var chapterOffset = 0;

            foreach (var plan in plans)
            {
                ct.ThrowIfCancellationRequested();
                double cursor = 0;
                double voiceEnd = 0;

                foreach (var speech in plan.Speeches)
                {
                    var data = speechPcms[speechIndex++];
                    var dur = data.Length / (double)SampleRate;
                    // 按链顺序首尾相接：不早于轨道标称起点，也不早于上一段实际结束，
                    // 即使 TTS 合成时长超过按字数折算的 Dur，也不会与下一段重叠
                    var start = Math.Max(speech.Start >= 0 ? speech.Start : cursor, cursor);
                    cursor = start + dur + SequentialGapSeconds;
                    voiceEnd = Math.Max(voiceEnd, start + dur);
                    voices.Add((chapterOffset + (int)(start * SampleRate), data));
                }

                foreach (var span in plan.Bgms)
                {
                    var duration = span.Duration >= 0
                        ? span.Duration
                        : Math.Max(0, voiceEnd - span.Start);
                    if (duration <= 0) continue;
                    bgms.Add((chapterOffset, span with { Duration = duration }));
                }

                var bgmEnd = bgms.Where(b => b.Offset == chapterOffset)
                    .Select(b => b.Span.Start + (b.Span.Loop
                        ? b.Span.Duration
                        : Math.Min(b.Span.Duration, b.Span.Pcm.Length / (double)SampleRate)))
                    .DefaultIfEmpty(0).Max();
                var chapterDuration = Math.Max(voiceEnd, bgmEnd) + TailSeconds;
                chapterOffset += (int)(chapterDuration * SampleRate)
                                 + (int)(ChapterGapSeconds * SampleRate);
            }

            var mix = new float[chapterOffset];
            foreach (var (offset, data) in voices)
            {
                for (var i = 0; i < data.Length; i++)
                {
                    var pos = offset + i;
                    if (pos >= mix.Length) break;
                    if (pos >= 0) mix[pos] += data[i];
                }
            }

            foreach (var (offset, span) in bgms)
            {
                AddBgm(mix, offset + (int)(span.Start * SampleRate), span, ct);
            }

            for (var i = 0; i < mix.Length; i++)
                mix[i] = Math.Clamp(mix[i], -1f, 1f);
            return mix;
        }

        private static void AddBgm(float[] mix, int offset, BgmSpan span, CancellationToken ct)
        {
            var length = (int)(span.Duration * SampleRate);
            var loopLength = span.Pcm.Length;
            if (loopLength == 0 || length <= 0) return;

            var fade = span.Fade ? (int)(SampleRate * 1.2) : 0;
            for (var i = 0; i < length; i++)
            {
                if ((i & 0xFFFFF) == 0) ct.ThrowIfCancellationRequested();
                if (!span.Loop && i >= loopLength) break;
                var pos = offset + i;
                if (pos >= mix.Length) break;
                if (pos < 0) continue;

                var envelope = 1.0;
                if (fade > 0)
                {
                    if (i < fade) envelope = i / (double)fade;
                    else if (i > length - fade) envelope = Math.Max(0, (length - i) / (double)fade);
                }
                mix[pos] += span.Pcm[i % loopLength] / 32768f
                            * (float)(span.Volume * BgmGain * envelope);
            }
        }

        // ———————————————————— WAV 输出 ————————————————————

        private static void WriteWav(string path, float[] mix)
        {
            using var stream = File.Create(path);
            using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            writer.Write("RIFF"u8);
            writer.Write(36 + mix.Length * 2);
            writer.Write("WAVE"u8);
            writer.Write("fmt "u8);
            writer.Write(16);
            writer.Write((short)1);   // PCM
            writer.Write((short)1);   // mono
            writer.Write(SampleRate);
            writer.Write(SampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(mix.Length * 2);

            var buffer = new byte[65536];
            var used = 0;
            for (var i = 0; i < mix.Length; i++)
            {
                var value = (short)Math.Clamp(mix[i] * 32767, short.MinValue, short.MaxValue);
                buffer[used++] = (byte)(value & 0xFF);
                buffer[used++] = (byte)((value >> 8) & 0xFF);
                if (used == buffer.Length)
                {
                    writer.Write(buffer);
                    used = 0;
                }
            }
            if (used > 0) writer.Write(buffer, 0, used);
        }
    }
}
