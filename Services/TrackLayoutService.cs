using Novel.Models;

namespace Novel.Services;

/// <summary>
/// 轨道自动适配：对话 / 旁白片段时长按「1 秒 3 个字」由台词折算；
/// 全章所有片段跨泳道共用一条时间游标，按时间顺序首尾排开，任意两段在时间上都不重叠；
/// 有台词的片段按时间顺序组成「对话链」，作为虚线连接、轨道试听与语音导出的唯一配音顺序。
/// 折算只改 dur，串行只改 start，均不改 text。
/// </summary>
public static class TrackLayoutService
{
    /// <summary>对话链节点：片段、所属泳道、泳道序号与稳定排序序号。</summary>
    public sealed record DialogueNode(TrackClip Clip, TrackLane Lane, int LaneIndex, int Order);

    /// <summary>
    /// 全章按时间顺序的完整片段链（跨所有泳道，含空台词占位与出场标记）。
    /// 起点相同时按泳道 / 文件内原顺序稳定排列；虚线首尾相连、试听、导出共用此顺序，
    /// 其中空台词片段只占位、不参与配音。
    /// </summary>
    public static List<DialogueNode> OrderDialogues(ChapterTrack track)
    {
        var nodes = new List<DialogueNode>();
        var order = 0;
        for (var i = 0; i < track.Lanes.Count; i++)
        {
            var lane = track.Lanes[i];
            foreach (var clip in lane.Clips)
                nodes.Add(new DialogueNode(clip, lane, i, order++));
        }
        return nodes.OrderBy(n => n.Clip.Start).ThenBy(n => n.Order).ToList();
    }

    /// <summary>
    /// 全章所有片段（含出场标记与空台词占位）按时间顺序跨泳道串行排开：
    /// 共用一个游标，任意两段在时间上都不重叠；起点大于游标时保留用户手动留白。
    /// 幂等，返回被推移的片段数；被推后的片段不会落到时间轴之外。
    /// </summary>
    public static int SerializeChapter(ChapterTrack track)
    {
        if (track.Lanes.Count == 0) return 0;
        var all = new List<(TrackClip Clip, int LaneIndex, int Order)>();
        var order = 0;
        for (var i = 0; i < track.Lanes.Count; i++)
            foreach (var clip in track.Lanes[i].Clips)
                all.Add((clip, i, order++));

        var ordered = all
            .OrderBy(x => x.Clip.Start)
            .ThenBy(x => x.LaneIndex)
            .ThenBy(x => x.Order)
            .ToList();

        // 写回每条泳道的时间顺序：渲染、朗读与导出的遍历顺序都与时间轴一致
        for (var i = 0; i < track.Lanes.Count; i++)
        {
            var lane = track.Lanes[i];
            var sorted = ordered.Where(x => x.LaneIndex == i).Select(x => x.Clip).ToList();
            if (!sorted.SequenceEqual(lane.Clips))
            {
                lane.Clips.Clear();
                lane.Clips.AddRange(sorted);
            }
        }

        var cursor = 0.0;
        var moved = 0;
        foreach (var x in ordered)
        {
            var clip = x.Clip;
            var occupancy = Math.Max(clip.Dur, MinOccupancySeconds);
            var start = Math.Max(clip.Start, cursor);
            if (start > clip.Start + 0.001)
            {
                // 向上取整到 0.01 秒：保证新起点不小于游标，否则下次会被反复推后（不幂等）
                clip.Start = Math.Ceiling(start * 100 - 1e-6) / 100;
                moved++;
            }
            cursor = clip.Start + occupancy + GapSeconds;
        }

        var effectiveSeconds = track.TrackSeconds > 0 ? track.TrackSeconds : 60;
        if (cursor > effectiveSeconds)
            track.TrackSeconds = Math.Ceiling(cursor + 2);
        return moved;
    }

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
    /// 规整整本工程的轨道（逐章跨泳道串行）；返回被推移的片段数。
    /// 幂等：已排好的工程再次打开不会产生改动。
    /// </summary>
    public static int AdaptImported(NovelProject project)
    {
        var moved = 0;
        foreach (var volume in project.Volumes)
        foreach (var chapter in volume.Chapters)
        {
            var track = chapter.Track;
            if (track is not null) moved += SerializeChapter(track);
        }
        return moved;
    }
}
