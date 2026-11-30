using Novel.ViewModels;

namespace Novel.Services;

/// <summary>
/// UI 壳服务：让 ViewModel / 各视图都能打开主窗口级的浮层（设计抽屉、关联弹窗、关系浮窗），
/// 避免各自持有 MainPage 引用。委托由 MainPage 构造时注册。
/// </summary>
public static class UiShell
{
    public static MainPage? Main { get; set; }

    public static Action<object>? DesignOpener { get; set; }
    public static Action<object>? AssocOpener { get; set; }
    public static Action<object?>? RelationOpener { get; set; }
    public static Action<Guid, Guid>? RelationEndpointsOpener { get; set; }

    public static MainViewModel Vm => App.MainViewModel;

    /// <summary>打开右侧滑入设计抽屉（角色 / 事件 / 场景）。</summary>
    public static void Design(object item) => DesignOpener?.Invoke(item);

    /// <summary>打开居中关联弹窗。</summary>
    public static void Assoc(object item) => AssocOpener?.Invoke(item);

    /// <summary>打开可拖动的关系编辑浮窗；null = 新建关系。</summary>
    public static void Relation(object? relation) => RelationOpener?.Invoke(relation);

    /// <summary>新建关系并预填两端人物（关系图牵线）。</summary>
    public static void RelationBetween(Guid fromId, Guid toId) => RelationEndpointsOpener?.Invoke(fromId, toId);

    /// <summary>当前轨道页（可能为 null；视图未处于轨道设计时）。</summary>
    public static Novel.Views.TrackPage? Track => Main?.TrackView;

    public static void SwitchView(string key) => Vm.SwitchViewCommand.Execute(key);
}
