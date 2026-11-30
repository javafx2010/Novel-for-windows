using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Novel.Services;

/// <summary>右键菜单条目（原型 ctxOpen 的 items 项）。</summary>
public sealed record CtxItem(
    string Text,
    Action? OnClick = null,
    string Hint = "",
    bool Danger = false,
    bool Separator = false)
{
    public static CtxItem Line() => new("", null, "", false, true);
}

/// <summary>
/// 原型风格右键菜单引擎：标题 + 图标文字 + 快捷键提示 + 分隔线 + 红色危险项，
/// 用 MenuFlyout.ShowAt 在指针位置弹出（系统自动做屏幕边缘钳制）。
/// </summary>
public static class ContextMenuService
{
    public static void Show(
        FrameworkElement anchor,
        Windows.Foundation.Point position,
        string title,
        params CtxItem[] items)
    {
        var flyout = new MenuFlyout();
        flyout.Items.Add(new MenuFlyoutItem
        {
            Text = title,
            IsEnabled = false,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
        });
        foreach (var item in items)
        {
            if (item.Separator)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
                continue;
            }
            var menuItem = new MenuFlyoutItem
            {
                Text = item.Text,
                Tag = item,
                FontSize = 12,
            };
            if (item.Hint.Length > 0) menuItem.KeyboardAcceleratorTextOverride = item.Hint;
            if (item.Danger)
            {
                menuItem.Foreground = new SolidColorBrush(Color.FromArgb(255, 227, 72, 68));
            }
            menuItem.Click += (_, _) =>
            {
                // 菜单关闭动画期间重建浮窗视觉树会让 WinUI 崩溃（0xc000027b）；
                // 先收起菜单，下一帧再执行操作。
                try { flyout.Hide(); } catch { }
                if (Novel.App.DispatcherQueue is { } queue)
                    queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                        () => item.OnClick?.Invoke());
                else
                    item.OnClick?.Invoke();
            };
            flyout.Items.Add(menuItem);
        }
        flyout.ShowAt(anchor, position);
    }

    /// <summary>菜单项集合：按对象类型生成原型中各类右键菜单（供多个页面复用）。</summary>
    public static CtxItem[] ChapterItems(Models.Chapter chapter) =>
        new[]
        {
            new CtxItem("✏️ 重命名章节", () => UiShell.Main?.RenameChapter(chapter)),
            CtxItem.Line(),
            new CtxItem("🎬 打开轨道设计", () => UiShell.Vm.OpenChapterCommand.Execute(chapter)),
            new CtxItem("🔍 在全文检索中定位", () =>
            {
                UiShell.Vm.SearchInput = chapter.Title;
                UiShell.Vm.SwitchViewCommand.Execute("search");
                UiShell.Vm.DoSearchCommand.Execute(null);
            }),
            CtxItem.Line(),
            new CtxItem("📋 复制章节标题", () => UiShell.Main?.CopyText(chapter.Title)),
        };

    public static CtxItem[] CharacterItems(Models.Character character) =>
        new[]
        {
            new CtxItem("📇 打开角色设计", () => UiShell.Design(character)),
            new CtxItem("🔗 编辑参演关联", () => UiShell.Vm.LinkCharacterCommand.Execute(character)),
            CtxItem.Line(),
            new CtxItem("➕ 加入当前轨道", () => UiShell.Track?.AddCharacterToTrack(character.Id)),
            new CtxItem("🎙️ 试听音色", () => Services.TtsService.Instance.Play(new[]
            {
                new Services.TtsSegment
                {
                    Text = $"你好，我是{character.Name}。",
                    Voice = VoiceCatalog.ResolveVoice(character),
                },
            })),
        };

    public static CtxItem[] EventItems(Models.TimelineEvent evt) =>
        new[]
        {
            new CtxItem("📇 打开事件设计", () => UiShell.Design(evt)),
            new CtxItem("🔗 编辑关联", () => UiShell.Vm.LinkEventCommand.Execute(evt)),
            new CtxItem("📌 标注到本章轨道", () => UiShell.Track?.AddEventMarkById(evt.Id)),
            CtxItem.Line(),
            new CtxItem("🕸️ 在关系图聚焦", () => UiShell.Main?.FocusEventInGraph(evt)),
        };

    public static CtxItem[] SceneItems(Models.Scene scene) =>
        new[]
        {
            new CtxItem("📇 打开场景设计", () => UiShell.Design(scene)),
            new CtxItem("🔗 编辑关联", () => UiShell.Assoc(scene)),
            CtxItem.Line(),
            new CtxItem("▶ 播放 / ⏹ 停止 BGM", () => BgmService.Instance.Toggle(scene)),
        };
}
