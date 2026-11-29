using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Novel.Models;
using Novel.Services;
using Novel.ViewModels;
using Windows.UI;
using GColors = Microsoft.UI.Colors;

namespace Novel.Views
{
    /// <summary>人物关系图：可拖拽节点 + 点击关系条目高亮。</summary>
    public sealed partial class RelationsPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        private bool _layoutSuspended;
        private bool _fillingFilter;
        private Guid _activeEventId = Guid.Empty;

        public RelationsPage()
        {
            InitializeComponent();
            NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            ActualThemeChanged += OnThemeChanged;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.Relationships.CollectionChanged += (_, _) => { ViewModel.RefreshRelScope(); BuildGraph(); };
            ViewModel.Characters.CollectionChanged += (_, _) => { ViewModel.RefreshRelScope(); BuildGraph(); };
            FillRelFilter();
            BuildGraph();
        }

        protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (IsLoaded)
            {
                FillRelFilter();
                BuildGraph();
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        private void OnThemeChanged(FrameworkElement sender, object args) => BuildGraph();

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(MainViewModel.ActiveRelationIndex)
                or nameof(MainViewModel.TimelineEvents)
                or nameof(MainViewModel.RelationFilter))
            {
                BuildGraph();
            }
        }

        // ———— 范围过滤 ————

        private void FillRelFilter()
        {
            _fillingFilter = true;
            try
            {
                RelFilterBox.Items.Clear();
                RelFilterBox.Items.Add(new ComboBoxItem { Content = "全部范围", Tag = "" });
                foreach (var volume in ViewModel.Volumes)
                {
                    RelFilterBox.Items.Add(new ComboBoxItem
                    {
                        Content = volume.Title,
                        Tag = $"v:{volume.Id}",
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    });
                    foreach (var chapter in volume.Chapters)
                    {
                        RelFilterBox.Items.Add(new ComboBoxItem
                        {
                            Content = "　└ " + chapter.Title,
                            Tag = $"c:{chapter.Id}",
                        });
                    }
                }

                var current = ViewModel.RelationFilter ?? "";
                var selected = 0;
                for (var i = 0; i < RelFilterBox.Items.Count; i++)
                {
                    if (RelFilterBox.Items[i] is ComboBoxItem item && (item.Tag as string ?? "") == current)
                    {
                        selected = i;
                        break;
                    }
                }
                RelFilterBox.SelectedIndex = selected;
            }
            finally
            {
                _fillingFilter = false;
            }
        }

        private void OnRelFilterChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_fillingFilter) return;
            var value = (RelFilterBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            ViewModel.RelationFilter = value;
            UpdateListState();
        }

        private bool IsEventMode => ModeEvent?.IsChecked == true;

        private void OnGraphModeClick(object sender, RoutedEventArgs e)
        {
            // 两个模式按钮互斥
            ModeChar.IsChecked = sender == ModeChar;
            ModeEvent.IsChecked = sender == ModeEvent;
            _activeEventId = Guid.Empty;
            BuildGraph();
        }

        private void OnRelationClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Relationship relation)
            {
                var index = ViewModel.Relationships.IndexOf(relation);
                ViewModel.ActiveRelationIndex = ViewModel.ActiveRelationIndex == index ? -1 : index;
            }
        }

        /// <summary>右键菜单（原型 9.9）：编辑 / 图谱聚焦 / 删除。</summary>
        private void OnRelationRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not Relationship relation) return;
            Novel.Services.ContextMenuService.Show(fe, e.GetPosition(fe), relation.Name,
                new[]
                {
                    new Novel.Services.CtxItem("✏️ 编辑关系", () => ViewModel.EditRelationCommand.Execute(relation), "双击"),
                    new Novel.Services.CtxItem("🕸️ 在图谱中聚焦", () =>
                    {
                        ViewModel.ActiveRelationIndex = ViewModel.Relationships.IndexOf(relation);
                        BuildGraph();
                        UpdateListState();
                    }),
                    Novel.Services.CtxItem.Line(),
                    new Novel.Services.CtxItem("🗑️ 删除关系", () => ViewModel.DeleteRelationCommand.Execute(relation), Danger: true),
                });
            e.Handled = true;
        }

        /// <summary>从右栏 / 右键菜单「在关系图聚焦」进入事件模式并高亮该事件。</summary>
        public void FocusEvent(Guid eventId)
        {
            ModeChar.IsChecked = false;
            ModeEvent.IsChecked = true;
            _activeEventId = eventId;
            BuildGraph();
            UpdateListState();
        }

        private void OnEventItemClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TimelineEvent evt)
            {
                _activeEventId = _activeEventId == evt.Id ? Guid.Empty : evt.Id;
                BuildGraph();
            }
        }

        /// <summary>同步副标题、图例、列表显隐与空状态。</summary>
        private void UpdateListState()
        {
            var isEvent = IsEventMode;
            var baseText = isEvent
                ? "方形节点为事件，圆形节点为人物，连线表示「该事件涉及该人物」· 点击节点或右侧条目高亮"
                : "拖动节点可调整布局 · 点击右侧条目可在图中定位与高亮 · 「编辑」在独立窗口中修改关系";
            var scope = ViewModel.RelFilterLabel;
            RelSub.Text = scope == "全部范围"
                ? baseText
                : baseText + " · 当前范围：" + scope;

            RelationsList.Visibility = isEvent ? Visibility.Collapsed : Visibility.Visible;
            EventList.Visibility = isEvent ? Visibility.Visible : Visibility.Collapsed;
            RelationsEmpty.Visibility = !isEvent && ViewModel.FilteredRelationships.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            EventsEmpty.Visibility = isEvent && ViewModel.FilteredTimelineEvents.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;

            BuildLegend(isEvent);
        }

        /// <summary>图例：人物模式显示关系类型色板，事件模式显示图形说明。</summary>
        private void BuildLegend(bool isEvent)
        {
            RelLegend.Children.Clear();
            if (!isEvent)
            {
                foreach (var type in ViewModel.RelationTypes)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
                    row.Children.Add(new Ellipse
                    {
                        Width = 8,
                        Height = 8,
                        VerticalAlignment = VerticalAlignment.Center,
                        Fill = new SolidColorBrush(HexColor(MainViewModel.TypeColor(type), Color.FromArgb(255, 91, 91, 214))),
                    });
                    row.Children.Add(new TextBlock
                    {
                        Text = type,
                        FontSize = 10.5,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = ThemeBrush("WenshuInkTertiaryBrush") ?? new SolidColorBrush(InkTertiary),
                    });
                    RelLegend.Children.Add(row);
                }
            }
            else
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
                line.Children.Add(new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Fill = new SolidColorBrush(GColors.Gray) });
                line.Children.Add(new TextBlock
                {
                    Text = "连线颜色 = 事件主题色",
                    FontSize = 10.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = ThemeBrush("WenshuInkTertiaryBrush") ?? new SolidColorBrush(InkTertiary),
                });
                RelLegend.Children.Add(line);
                RelLegend.Children.Add(new TextBlock
                {
                    Text = "方形 = 事件 · 圆形 = 人物",
                    FontSize = 10.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = ThemeBrush("WenshuInkTertiaryBrush") ?? new SolidColorBrush(InkTertiary),
                });
            }
        }

        private void OnEditRelationClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Relationship relation)
                ViewModel.EditRelationCommand.Execute(relation);
        }

        // ———————————————————— 绘图 ————————————————————

        private Color InkTertiary => App.Window.Content.XamlRoot is null
            ? Color.FromArgb(255, 154, 161, 173)
            : ThemeBrush("WenshuInkTertiaryBrush")?.Color ?? Color.FromArgb(255, 154, 161, 173);

        private SolidColorBrush? ThemeBrush(string key) =>
            Application.Current.Resources.TryGetValue(key, out var v) ? v as SolidColorBrush : null;

        private Color BrushColor(string key, Color fallback) => ThemeBrush(key)?.Color ?? fallback;

        private void BuildGraph()
        {
            Graph.Children.Clear();

            if (IsEventMode)
            {
                BuildEventGraph();
                return;
            }

            var nodeById = ViewModel.Characters.ToDictionary(c => c.Id, c => c);
            var highlight = ViewModel.ActiveRelationIndex >= 0 ? ViewModel.ActiveRelationIndex : -1;
            var scope = ViewModel.RelScopeIds;
            var inScope = ViewModel.Characters
                .Where(c => ViewModel.CharInScope(c, scope))
                .Select(c => c.Id)
                .ToHashSet();

            // 连线（先画线，后画节点，保证节点覆盖端点）
            for (var i = 0; i < ViewModel.Relationships.Count; i++)
            {
                var relation = ViewModel.Relationships[i];
                if (!nodeById.TryGetValue(relation.FromId, out var from)
                    || !nodeById.TryGetValue(relation.ToId, out var to)) continue;
                if (!inScope.Contains(from.Id) || !inScope.Contains(to.Id)) continue;

                var dimmed = highlight >= 0 && highlight != i;
                var color = HexColor(relation.Color, Color.FromArgb(255, 91, 91, 214));

                var line = new Line
                {
                    X1 = from.X,
                    Y1 = from.Y,
                    X2 = to.X,
                    Y2 = to.Y,
                    StrokeThickness = dimmed ? 1.5 : 2.5,
                    Opacity = dimmed ? 0.25 : 1,
                };
                if (highlight == i)
                {
                    line.Stroke = new SolidColorBrush(color);
                    line.StrokeThickness = 3.5;
                }
                else
                {
                    line.Stroke = new SolidColorBrush(color);
                    line.Opacity = dimmed ? 0.25 : 0.85;
                }
                Graph.Children.Add(line);

                // 连线中点的关系标签
                var midX = (from.X + to.X) / 2;
                var midY = (from.Y + to.Y) / 2;
                var label = new Border
                {
                    Background = ThemeBrush("WenshuCardBrush") ?? new SolidColorBrush(GColors.White),
                    BorderBrush = new SolidColorBrush(color),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(11),
                    Padding = new Thickness(8, 3, 8, 4),
                    Opacity = dimmed ? 0.25 : 1,
                };
                label.Child = new TextBlock
                {
                    Text = relation.Name,
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(color),
                };
                Canvas.SetLeft(label, midX);
                Canvas.SetTop(label, midY - 10);
                Canvas.SetZIndex(label, 1);
                Graph.Children.Add(label);
            }

            // 节点
            foreach (var character in ViewModel.Characters)
            {
                if (!inScope.Contains(character.Id)) continue;
                var dimmed = highlight >= 0
                    && !ViewModel.Relationships.Any(r =>
                        (r.FromId == character.Id || r.ToId == character.Id)
                        && ViewModel.Relationships.IndexOf(r) == highlight);
                DrawCharacterNode(character, dimmed);
            }

            if (inScope.Count == 0) AddGraphHint("当前范围内暂无出场人物");
            UpdateListState();
        }

        private void AddGraphHint(string text)
        {
            var hint = new TextBlock
            {
                Text = text,
                FontSize = 13,
                Foreground = ThemeBrush("WenshuInkTertiaryBrush") ?? new SolidColorBrush(InkTertiary),
            };
            Canvas.SetLeft(hint, 280);
            Canvas.SetTop(hint, 235);
            Graph.Children.Add(hint);
        }

        /// <summary>事件 → 人物图：事件节点连线到其出场角色。</summary>
        private void BuildEventGraph()
        {
            var nodeById = ViewModel.Characters.ToDictionary(c => c.Id, c => c);
            var scope = ViewModel.RelScopeIds;
            var events = ViewModel.TimelineEvents
                .Where(e => ViewModel.EventInScope(e, scope))
                .ToList();
            var shownChars = events.SelectMany(e => e.CharacterIds).ToHashSet();

            // 角色节点：仅显示范围内事件涉及的人物
            foreach (var character in ViewModel.Characters)
            {
                if (!shownChars.Contains(character.Id)) continue;
                var dimmed = _activeEventId != Guid.Empty
                    && !events.Any(e => e.Id == _activeEventId && e.CharacterIds.Contains(character.Id));
                DrawCharacterNode(character, dimmed);
            }

            // 事件节点：三列自动布局
            const double colWidth = 240;
            const double rowHeight = 110;
            var index = 0;
            foreach (var evt in events)
            {
                var dimEvent = _activeEventId != Guid.Empty && _activeEventId != evt.Id;
                var col = index % 3;
                var row = index / 3;
                var x = 120 + col * colWidth;
                var y = 70 + row * rowHeight;

                var color = HexColor(evt.Color, Color.FromArgb(255, 91, 91, 214));

                // 连线（先画线）
                foreach (var cid in evt.CharacterIds)
                {
                    if (!nodeById.TryGetValue(cid, out var character)) continue;
                    var line = new Line
                    {
                        X1 = x + 62,
                        Y1 = y + 26,
                        X2 = character.X,
                        Y2 = character.Y,
                        Stroke = new SolidColorBrush(color),
                        StrokeThickness = dimEvent ? 1.2 : (_activeEventId == evt.Id ? 2.6 : 1.6),
                        Opacity = dimEvent ? 0.15 : 0.7,
                    };
                    Graph.Children.Add(line);
                }

                // 事件节点
                var node = new Border
                {
                    Width = 124,
                    Padding = new Thickness(10, 8, 10, 9),
                    CornerRadius = new CornerRadius(12),
                    Background = ThemeBrush("WenshuCardBrush") ?? new SolidColorBrush(GColors.White),
                    BorderBrush = new SolidColorBrush(color),
                    BorderThickness = _activeEventId == evt.Id ? new Thickness(2.6) : new Thickness(1.6),
                    Opacity = dimEvent ? 0.3 : 1,
                };
                var stack = new StackPanel { Spacing = 3 };
                stack.Children.Add(new TextBlock
                {
                    Text = evt.Date,
                    FontSize = 9.5,
                    Foreground = new SolidColorBrush(color),
                    TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
                });
                stack.Children.Add(new TextBlock
                {
                    Text = evt.DisplayTitle,
                    FontSize = 11.5,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = ThemeBrush("WenshuInkBrush") ?? new SolidColorBrush(GColors.Black),
                    MaxLines = 2,
                    TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                });
                node.Child = stack;

                Canvas.SetLeft(node, x);
                Canvas.SetTop(node, y);
                Canvas.SetZIndex(node, 2);
                Graph.Children.Add(node);
                index++;
            }

            if (events.Count == 0) AddGraphHint("当前范围内暂无事件");
            UpdateListState();
        }

        /// <summary>绘制角色节点（两种模式共用）。</summary>
        private void DrawCharacterNode(Character character, bool dimmed)
        {
            var color = HexColor(character.Color, Color.FromArgb(255, 91, 91, 214));
            var node = new StackPanel
            {
                Width = 84,
                Opacity = dimmed ? 0.3 : 1,
                ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY,
            };
            var circle = new Ellipse
            {
                Width = 62,
                Height = 62,
                Fill = new SolidColorBrush(color),
                Stroke = ThemeBrush("WenshuCardBrush") ?? new SolidColorBrush(GColors.White),
                StrokeThickness = 3,
            };
            var glyph = Services.AvatarCatalog.GlyphOf(character.Avatar);
            var nameText = new TextBlock
            {
                Text = glyph.Length > 0 ? glyph : character.Name,
                FontSize = glyph.Length > 0 ? 24 : 12.5,
                FontWeight = glyph.Length > 0 ? Microsoft.UI.Text.FontWeights.Normal : Microsoft.UI.Text.FontWeights.Bold,
                Foreground = new SolidColorBrush(GColors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxLines = 1,
                TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
            };
            var circleGrid = new Grid { Width = 62, Height = 62 };
            circleGrid.Children.Add(circle);
            // 图片头像（插画组）直接显示圆形图片，emoji / 无头像走原字形与首字回退
            circleGrid.Children.Add(Services.AvatarCatalog.IsImageAvatar(character.Avatar)
                ? new Ellipse { Fill = Services.AvatarCatalog.ImageBrushOf(character.Avatar, 124) }
                : nameText);
            node.Children.Add(circleGrid);

            if (!string.IsNullOrWhiteSpace(character.Role))
            {
                node.Children.Add(new TextBlock
                {
                    Text = character.Role,
                    FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
                    Foreground = ThemeBrush("WenshuInkTertiaryBrush") ?? new SolidColorBrush(Color.FromArgb(255, 154, 161, 173)),
                    MaxLines = 1,
                    TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
                });
            }

            Canvas.SetLeft(node, character.X - 42);
            Canvas.SetTop(node, character.Y - 34);
            Canvas.SetZIndex(node, 2);

            node.ManipulationDelta += OnNodeDragDelta;
            node.ManipulationCompleted += (_, _) => BuildGraph();
            node.DataContext = character;
            Graph.Children.Add(node);
        }

        private void OnNodeDragDelta(object sender, ManipulationDeltaRoutedEventArgs e)
        {
            if (_layoutSuspended) return;
            if (sender is not FrameworkElement node || node.DataContext is not Character character) return;

            character.X = Math.Clamp(character.X + e.Delta.Translation.X, 40, 720);
            character.Y = Math.Clamp(character.Y + e.Delta.Translation.Y, 40, 460);

            _layoutSuspended = true;
            try
            {
                Canvas.SetLeft(node, character.X - 42);
                Canvas.SetTop(node, character.Y - 34);
            }
            finally
            {
                _layoutSuspended = false;
            }

            // 更新与该节点相连的连线端点
            var index = 0;
            foreach (var child in Graph.Children)
            {
                if (child is Line line && index < ViewModel.Relationships.Count)
                {
                    var relation = ViewModel.Relationships[index];
                    if (relation.FromId == character.Id)
                    {
                        line.X1 = character.X;
                        line.Y1 = character.Y;
                    }
                    if (relation.ToId == character.Id)
                    {
                        line.X2 = character.X;
                        line.Y2 = character.Y;
                    }
                    index++;
                }
            }
            e.Handled = true;
        }

        private static Color HexColor(string? hex, Color fallback)
        {
            try
            {
                var value = (hex ?? "").TrimStart('#');
                if (value.Length == 6
                    && byte.TryParse(value[..2], System.Globalization.NumberStyles.HexNumber, null, out var r)
                    && byte.TryParse(value.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
                    && byte.TryParse(value.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
                {
                    return Color.FromArgb(255, r, g, b);
                }
            }
            catch { }
            return fallback;
        }
    }
}
