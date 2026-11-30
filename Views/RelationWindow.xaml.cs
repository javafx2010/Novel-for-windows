using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Novel.Models;
using Novel.Services;
using Novel.ViewModels;

namespace Novel.Views;

/// <summary>原型 8.4：关系编辑浮动窗（新建 / 编辑 / 删除），标题栏可拖动。</summary>
public sealed partial class RelationWindow : UserControl
{
    private Relationship? _relation;
    private ComboBox? _comboA;
    private ComboBox? _comboB;
    private ComboBox? _type;
    private TextBox? _name;
    private TextBox? _desc;
    private readonly TranslateTransform _move = new();
    private double _grabX;
    private double _grabY;
    private double _originX;
    private double _originY;

    public RelationWindow()
    {
        InitializeComponent();
        WindowRoot.RenderTransform = _move;
    }

    public void Show(Relationship? relation)
    {
        _relation = relation;
        Host.Children.Clear();
        ErrorText.Visibility = Visibility.Collapsed;
        TitleText.Text = relation is null
            ? "人物关系编辑 · 新建"
            : $"人物关系编辑 · {relation.Name}";
        DeleteBtn.Visibility = relation is null ? Visibility.Collapsed : Visibility.Visible;

        var vm = UiShell.Vm;
        _comboA = new ComboBox
        {
            Header = "关系人物（A → B）",
            ItemsSource = vm.Characters,
            DisplayMemberPath = "Name",
            SelectedItem = vm.Characters.FirstOrDefault(c => c.Id == relation?.FromId),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
        };
        _comboB = new ComboBox
        {
            ItemsSource = vm.Characters,
            DisplayMemberPath = "Name",
            SelectedItem = vm.Characters.FirstOrDefault(c => c.Id == relation?.ToId)
                ?? vm.Characters.FirstOrDefault(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0,
        };
        var pair = new Grid { ColumnSpacing = 8 };
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(_comboA, 0);
        var arrow = new TextBlock { Text = "→", VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 8) };
        Grid.SetColumn(arrow, 1);
        Grid.SetColumn(_comboB, 2);
        pair.Children.Add(_comboA);
        pair.Children.Add(arrow);
        pair.Children.Add(_comboB);

        _name = new TextBox { PlaceholderText = "关系名称，如：青梅竹马、结拜兄弟", Text = relation?.Name ?? "" };
        _type = new ComboBox
        {
            Header = "关系类型",
            ItemsSource = vm.RelationTypes,
            SelectedItem = relation is not null && vm.RelationTypes.Contains(relation.Type)
                ? relation.Type
                : vm.RelationTypes.First(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _desc = new TextBox
        {
            Header = "关系备注 / 剧情说明",
            PlaceholderText = "这条关系背后的故事、秘密或发展走向…",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 96,
            Text = relation?.Description ?? "",
        };
        Host.Children.Add(pair);
        Host.Children.Add(_name);
        Host.Children.Add(_type);
        Host.Children.Add(_desc);
        Host.Children.Add(new TextBlock
        {
            Text = "保存后写入关系图谱；通过范围与图例可查看连线颜色。",
            FontSize = 10.5,
            Foreground = (Brush)Application.Current.Resources["WenshuInkTertiaryBrush"],
            TextWrapping = TextWrapping.Wrap,
        });

        _move.X = 0;
        _move.Y = 0;
        Layer.Visibility = Visibility.Visible;
    }

    /// <summary>新建关系并预填两端人物（关系图牵出连线后调用）。</summary>
    public void ShowWithEndpoints(Guid fromId, Guid toId)
    {
        Show(null);
        var vm = UiShell.Vm;
        if (_comboA is not null) _comboA.SelectedItem = vm.Characters.FirstOrDefault(c => c.Id == fromId);
        if (_comboB is not null) _comboB.SelectedItem = vm.Characters.FirstOrDefault(c => c.Id == toId);
    }

    public void Close() => Layer.Visibility = Visibility.Collapsed;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnMaskTapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.OriginalSource == Layer) Close();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        UiShell.Vm.SaveStatus = message;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (_comboA?.SelectedItem is not Character a || _comboB?.SelectedItem is not Character b)
        {
            ShowError("请选择关系双方的人物");
            return;
        }
        if (a.Id == b.Id)
        {
            ShowError("关系的两端不能是同一个人物");
            return;
        }
        var type = _type?.SelectedItem as string ?? "其他";
        // 名称留空时以关系类型命名，避免点保存看似「没反应」
        var name = _name?.Text.Trim() ?? "";
        if (name.Length == 0) name = type;
        var vm = UiShell.Vm;
        var relation = _relation ?? new Relationship();
        relation.FromId = a.Id;
        relation.ToId = b.Id;
        relation.Name = name;
        relation.Type = type;
        relation.Description = _desc?.Text.Trim() ?? "";
        relation.Color = MainViewModel.TypeColor(type);
        relation.EndpointsText = $"{a.Name} ⇄ {b.Name}";
        if (_relation is null) vm.Relationships.Add(relation);
        // 保存后不进入高亮模式，避免整张图其他节点与连线变灰；
        // 需要聚焦对照时用关系标签右键「在图谱中聚焦」。
        vm.ActiveRelationIndex = -1;
        vm.RefreshRelScope();
        vm.SaveStatus = "未保存";
        Close();
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_relation is null) return;
        UiShell.Vm.DeleteRelationCommand.Execute(_relation);
        Close();
    }

    // ———— 标题栏拖动 ————

    private void OnTitlePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Layer).Position;
        _grabX = point.X;
        _grabY = point.Y;
        _originX = _move.X;
        _originY = _move.Y;
        TitleBar.CapturePointer(e.Pointer);
    }

    private void OnTitlePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!TitleBar.PointerCaptures.Any()) return;
        var point = e.GetCurrentPoint(Layer).Position;
        _move.X = _originX + point.X - _grabX;
        _move.Y = _originY + point.Y - _grabY;
    }

    private void OnTitlePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (TitleBar.PointerCaptures.Any()) TitleBar.ReleasePointerCapture(e.Pointer);
    }
}
