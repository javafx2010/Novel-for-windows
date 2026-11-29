using Novel.Models;

namespace Novel.Services;

/// <summary>
/// 导入外部工程时的轨道自动适配。
/// 第三方生成端常按真实语音时长给出 start / dur（可精确到 0.1 秒），但轨道胶囊有
/// 168px 最小可视宽度（100% 缩放下约 6.3 秒），同一泳道里密集的短台词因此会互相盖住。
/// 打开文件时把每条泳道的片段按时间顺序依次排开，保证互不重叠，并按需延长章节时间轴。
/// 只改 start，不改 dur / text，也不动不同泳道之间的对戏关系。
/// </summary>
public static class TrackLayoutService
{
    /// <summary>胶囊最小可视占位（秒）：168px ÷ (1600px / 60s) = 6.3s，与 TrackPage.MinClipWidth / BasePps 对应。</summary>
    public const double MinOccupancySeconds = 6.3;

    /// <summary>相邻片段之间保留的间隙（秒）。</summary>
    private const double GapSeconds = 0.25;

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
