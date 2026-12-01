using Novel.Models;

namespace Novel.Services;

/// <summary>
/// 轨道自动适配：对话 / 旁白片段时长按「1 秒 3 个字」由台词折算；
/// 第三方生成端常把密集短台词塞进同一泳道，胶囊有最小可视宽度，
/// 因此打开文件时再把每条泳道的片段按时间顺序依次排开，保证互不重叠并按需延长时间轴。
/// 折算只改 dur，排布只改 start，均不改 text，也不动不同泳道之间的对戏关系。
/// </summary>
public static class TrackLayoutService
{
    /// <summary>胶囊最小可视占位（秒）：96px ÷ (1600px / 60s) = 3.6s，与 TrackPage.MinClipSeconds / BasePps 对应。</summary>
    public const double MinOccupancySeconds = 3.6;

    /// <summary>朗读速率：1 秒 3 个字，对话 / 旁白片段时长按此折算。</summary>
    public const double CharsPerSecond = 3.0;

    /// <summary>不足 3 字的短句至少按 1 秒计，避免时长过小导致片段难以选中。</summary>
    private const double MinSpeechSeconds = 1.0;

    /// <summary>相邻片段之间保留的间隙（秒）。</summary>
    private const double GapSeconds = 0.25;

    /// <summary>台词有效字数：汉字 / 字母 / 数字计入，标点、空白与符号不发音不计。</summary>
    public static int SpeechCharCount(string? text) =>
        text?.Count(char.IsLetterOrDigit) ?? 0;

    /// <summary>按 1 秒 3 个字折算朗读时长（秒）；空台词返回 0，由调用方保留占位时长。</summary>
    public static double SpeechSeconds(string? text)
    {
        var chars = SpeechCharCount(text);
        return chars == 0 ? 0 : Math.Max(MinSpeechSeconds, chars / CharsPerSecond);
    }

    /// <summary>把单个对话 / 旁白片段的时长按台词字数折算；出场标记、空台词与手动拉伸过的片段不改动。</summary>
    public static bool ApplySpeechDuration(TrackClip clip)
    {
        if (clip.DurManual || clip.Type is not ("对话" or "旁白")) return false;
        var seconds = SpeechSeconds(clip.Text);
        if (seconds <= 0 || Math.Abs(clip.Dur - seconds) < 0.01) return false;
        clip.Dur = seconds;
        return true;
    }

    /// <summary>
    /// 整本工程统一折算，返回被改动的片段数。折算后若片段超出章节时间轴则按需延长。
    /// 载入工程 / 导入适配前调用，保证幂等。
    /// </summary>
    public static int ApplySpeechDurations(NovelProject project)
    {
        var changed = 0;
        foreach (var volume in project.Volumes)
        foreach (var chapter in volume.Chapters)
        {
            var track = chapter.Track;
            if (track is null) continue;
            var maxEnd = 0.0;
            foreach (var lane in track.Lanes)
            foreach (var clip in lane.Clips)
            {
                if (ApplySpeechDuration(clip)) changed++;
                maxEnd = Math.Max(maxEnd, clip.Start + Math.Max(clip.Dur, MinOccupancySeconds));
            }
            // 未显式设置的章节按 60 秒兜底，避免折算后反而把时间轴缩短
            var effectiveSeconds = track.TrackSeconds > 0 ? track.TrackSeconds : 60;
            if (maxEnd > effectiveSeconds)
                track.TrackSeconds = Math.Ceiling(maxEnd + 2);
        }
        return changed;
    }

    /// <summary>
    /// 规整整本工程的轨道；返回被推移的片段数。幂等：已排好的工程再次打开不会产生改动。
    /// </summary>
    public static int AdaptImported(NovelProject project)
    {
        var moved = 0;
        foreach (var volume in project.Volumes)
        {
            foreach (var chapter in volume.Chapters)
            {
                var track = chapter.Track;
                if (track is null || track.Lanes.Count == 0) continue;

                var chapterEnd = track.TrackSeconds;
                foreach (var lane in track.Lanes)
                {
                    if (lane.Clips.Count == 0) continue;

                    // 稳定排序：起点相同保持文件内原顺序。写回后渲染、朗读与导出的
                    // 遍历顺序都与时间轴一致，避免同一时刻多段的先后错乱。
                    var ordered = lane.Clips
                        .Select((clip, index) => (Clip: clip, Index: index))
                        .OrderBy(x => x.Clip.Start)
                        .ThenBy(x => x.Index)
                        .Select(x => x.Clip)
                        .ToList();
                    if (!ordered.SequenceEqual(lane.Clips))
                    {
                        lane.Clips.Clear();
                        lane.Clips.AddRange(ordered);
                    }

                    var cursor = 0.0;
                    foreach (var clip in ordered)
                    {
                        // 短片段按胶囊最小宽度占位，长片段按自身时长占位
                        var occupancy = Math.Max(clip.Dur, MinOccupancySeconds);
                        var start = Math.Max(clip.Start, cursor);
                        if (start > clip.Start + 0.001)
                        {
                            // 向上取整到 0.01 秒：保证新起点不小于游标，否则下次打开
                            // 会因同一段小数差被反复推后（不幂等）。
                            clip.Start = Math.Ceiling(start * 100 - 1e-6) / 100;
                            moved++;
                        }
                        cursor = clip.Start + occupancy + GapSeconds;
                    }
                    chapterEnd = Math.Max(chapterEnd, cursor);
                }

                // 被推后的片段不能落到时间轴之外
                if (chapterEnd > track.TrackSeconds + 0.001)
                    track.TrackSeconds = Math.Ceiling(chapterEnd + 2);
            }
        }
        return moved;
    }
}
