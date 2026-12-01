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
// 隐式 usings 里的 System.IO.Path 会与本页曲线连线的 Shapes.Path 冲突，显式指认后者
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Novel.Views
{
    /// <summary>人物关系图：可拖拽节点 + 头像边缘触点牵线建关系 + 点击关系条目高亮。</summary>
    public sealed partial class RelationsPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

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
            ViewModel.CharacterCreated += OnCharacterCreated;
            ViewModel.Relationships.CollectionChanged += (_, _) => { ViewModel.RefreshRelScope(); BuildGraph(); };
            ViewModel.Characters.CollectionChanged += (_, _) => { ViewModel.RefreshRelScope(); BuildGraph(); };
            FillRelFilter();
            BuildGraph();
            UpdateGraphClip();
            DragLog($"page loaded viewport={GraphViewport.ActualWidth:F0}x{GraphViewport.ActualHeight:F0} clip={GraphClip.Rect.Width:F0}x{GraphClip.Rect.Height:F0} allowDrop={GraphViewport.AllowDrop} zoom={_zoom:F2}");
            if (!_viewInitialized)
            {
                _viewInitialized = true;
                FitGraphToViewport();
                SaveCurrentView();
            }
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
            ViewModel.CharacterCreated -= OnCharacterCreated;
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
        }

        private bool IsEventMode => ModeEvent?.IsChecked == true;

        private void OnGraphModeClick(object sender, RoutedEventArgs e)
        {
            SaveCurrentView();
            // 两个模式按钮互斥
            ModeChar.IsChecked = sender == ModeChar;
            ModeEvent.IsChecked = sender == ModeEvent;
            _activeEventId = Guid.Empty;
            CancelLink();
            BuildGraph();
            RestoreView();
        }

        /// <summary>从右键菜单「在关系图聚焦」进入事件模式并高亮该事件。</summary>
        public void FocusEvent(Guid eventId)
        {
            SaveCurrentView();
            ModeChar.IsChecked = false;
            ModeEvent.IsChecked = true;
            _activeEventId = eventId;
            CancelLink();
            BuildGraph();
            RestoreView();
        }

        /// <summary>保存当前画布的缩放 / 平移，供两个模式各自恢复。</summary>
        private void SaveCurrentView()
        {
            var v = new GraphViewState(_zoom, GraphTransform.TranslateX, GraphTransform.TranslateY);
            // 按「当前画布实际绘制的模式」保存：切换按钮时 IsChecked 已先变化，
            // 直接用 IsEventMode 会把旧画布的视图误存到新模式
            if (_builtInEventMode) { _eventView = v; _eventViewReady = true; }
            else { _charView = v; _charViewReady = true; }
        }

        /// <summary>恢复目标画布自己的视图；首次进入时按内容适配一次。</summary>
        private void RestoreView()
        {
            var ready = IsEventMode ? _eventViewReady : _charViewReady;
            if (!ready)
            {
                // 事件画布首次进入保持 100% 并居中，展开后的内容可溢出视野，用导航小视图查看全局
                if (IsEventMode)
                {
                    _zoom = 1;
                    GraphTransform.ScaleX = GraphTransform.ScaleY = 1;
                    ZoomText.Content = "100%";
                    CenterGraphContent();
                }
                else FitGraphToViewport();
                SaveCurrentView();
                return;
            }
            var v = IsEventMode ? _eventView : _charView;
            _zoom = v.Zoom;
            GraphTransform.ScaleX = GraphTransform.ScaleY = v.Zoom;
            GraphTransform.TranslateX = v.TranslateX;
            GraphTransform.TranslateY = v.TranslateY;
            ZoomText.Content = $"{_zoom * 100:0}%";
            UpdateMiniMap();
        }

        // ———————————————————— 绘图 ————————————————————

        private Color InkTertiary => App.Window.Content.XamlRoot is null
            ? Color.FromArgb(255, 154, 161, 173)
            : ThemeBrush("WenshuInkTertiaryBrush")?.Color ?? Color.FromArgb(255, 154, 161, 173);

        private SolidColorBrush? ThemeBrush(string key) =>
            Application.Current.Resources.TryGetValue(key, out var v) ? v as SolidColorBrush : null;

        private Color BrushColor(string key, Color fallback) => ThemeBrush(key)?.Color ?? fallback;

        private Path? _gridLayer;

        /// <summary>浅色方格背景：置于画布最底层，随缩放 / 平移一起变换；不参与命中与内容包围盒。</summary>
        private void AddGraphGrid()
        {
            if (_gridLayer is null)
            {
                _gridLayer = new Path
                {
                    IsHitTestVisible = false,
                    StrokeThickness = 1,
                    Tag = "graph-grid",
                    Data = BuildGridGeometry(),
                };
            }
            var ink = BrushColor("WenshuInkTertiaryBrush", Color.FromArgb(255, 154, 161, 173));
            _gridLayer.Stroke = new SolidColorBrush(Color.FromArgb(34, ink.R, ink.G, ink.B));
            Canvas.SetZIndex(_gridLayer, -10);
            Graph.Children.Add(_gridLayer);
        }

        /// <summary>固定范围的方格几何，覆盖常见画布坐标（节点可拖到较远处仍有网格）。</summary>
        private static PathGeometry BuildGridGeometry()
        {
            const int step = 40;
            const int extent = 6000;
            var geo = new PathGeometry();
            for (var x = -extent; x <= extent; x += step)
            {
                var fig = new PathFigure { StartPoint = new Windows.Foundation.Point(x, -extent) };
                fig.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(x, extent) });
                geo.Figures.Add(fig);
            }
            for (var y = -extent; y <= extent; y += step)
            {
                var fig = new PathFigure { StartPoint = new Windows.Foundation.Point(-extent, y) };
                fig.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(extent, y) });
                geo.Figures.Add(fig);
            }
            return geo;
        }

        private void BuildGraph()
        {
            _builtInEventMode = IsEventMode;
            if (_linkSource is not null) CancelLink();   // 重绘会清掉预览线
            Graph.Children.Clear();
            _shownCharacters.Clear();
            _shownEvents.Clear();
            _linkPorts.Clear();
            AddGraphGrid();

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
                var selected = highlight == i;
                var fromP = new Windows.Foundation.Point(from.X, from.Y);
                var toP = new Windows.Foundation.Point(to.X, to.Y);
                var bend = CurveBend(i);
                var ctrl = CurveCtrl(fromP, toP, bend);

                // 关系连线：虚线曲线错开绘制；被选中的关系高亮为实线
                var curve = new Path
                {
                    Stroke = new SolidColorBrush(color),
                    StrokeThickness = selected ? 3.2 : dimmed ? 1.5 : 2,
                    Opacity = selected ? 1 : dimmed ? 0.25 : 0.85,
                    StrokeDashArray = selected ? null : new DoubleCollection { 4, 3 },
                    StrokeLineJoin = Microsoft.UI.Xaml.Media.PenLineJoin.Round,
                    StrokeStartLineCap = Microsoft.UI.Xaml.Media.PenLineCap.Round,
                    StrokeEndLineCap = Microsoft.UI.Xaml.Media.PenLineCap.Round,
                    Data = CurveGeometry(fromP, ctrl, toP),
                    Tag = new RelLinkTag(i, relation.FromId, relation.ToId, bend),
                };
                ToolTipService.SetToolTip(curve, "点击选中关系 · 再次点击取消");
                Canvas.SetZIndex(curve, 0);
                Graph.Children.Add(curve);

                // 曲线中点的关系标签：点击直接编辑，✕ 直接删除，右键更多操作
                var mid = CurveMid(fromP, toP, ctrl);
                var midX = mid.X;
                var midY = mid.Y;
                var label = new Border
                {
                    Background = ThemeBrush("WenshuCardBrush") ?? new SolidColorBrush(GColors.White),
                    BorderBrush = new SolidColorBrush(color),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(11),
                    Padding = new Thickness(8, 3, 4, 4),
                    Opacity = dimmed ? 0.25 : 1,
                    Tag = "graph-node",
                };
                var labelRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 4,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                labelRow.Children.Add(new TextBlock
                {
                    Text = relation.Name,
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(color),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                var editButton = new Button
                {
                    Content = "✎",
                    FontSize = 10,
                    Width = 16,
                    Height = 16,
                    MinWidth = 0,
                    MinHeight = 0,
                    Padding = new Thickness(0),
                    BorderThickness = new Thickness(0),
                    Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
                    Foreground = new SolidColorBrush(color),
                    CornerRadius = new CornerRadius(8),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTipService.SetToolTip(editButton, "编辑该关系");
                editButton.PointerEntered += (_, _) =>
                    editButton.Foreground = ThemeBrush("WenshuAccentBrush")
                        ?? new SolidColorBrush(Color.FromArgb(255, 0, 120, 212));
                editButton.PointerExited += (_, _) =>
                    editButton.Foreground = new SolidColorBrush(color);
                editButton.Click += (_, _) => ViewModel.EditRelationCommand.Execute(relation);
                labelRow.Children.Add(editButton);
                label.Child = labelRow;
                ToolTipService.SetToolTip(label, "点击编辑关系 · ✎ 编辑 · 右键删除 / 聚焦");
                label.Tapped += (_, e) =>
                {
                    if (IsInSubtree(e.OriginalSource as DependencyObject, editButton)) return;
                    ViewModel.EditRelationCommand.Execute(relation);
                    e.Handled = true;
                };
                Canvas.SetLeft(label, midX);
                Canvas.SetTop(label, midY - 10);
                Canvas.SetZIndex(label, 1);
                label.DataContext = relation;
                label.RightTapped += OnRelationLabelRightTapped;
                label.Loaded += (_, _) => Canvas.SetLeft(label, midX - label.ActualWidth / 2);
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
            UpdateMiniMap();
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

        /// <summary>事件 → 人物独立画布：边缘触点牵线建立 / 断开参演关联。</summary>
        private void BuildEventGraph()
        {
            var nodeById = ViewModel.Characters.ToDictionary(c => c.Id, c => c);
            var scope = ViewModel.RelScopeIds;
            var events = ViewModel.TimelineEvents
                .Where(e => ViewModel.EventInScope(e, scope))
                .ToList();

            // 首次进入 / 换工程 / 新增节点时自动展开；已有坐标则保留用户手动拖动的位置
            if (events.Any(e => !_eventNodePos.ContainsKey(e.Id))
                || ViewModel.Characters.Any(c => !_eventCharPos.ContainsKey(c.Id)))
                AutoSpreadLayout();

            // 显示所有人物（含尚未参演的），未关联的人物以淡化状态作为牵线源
            foreach (var character in ViewModel.Characters)
            {
                var linked = events.Any(e => e.CharacterIds.Contains(character.Id));
                var dimmed = !linked || (_activeEventId != Guid.Empty
                    && !events.Any(e => e.Id == _activeEventId && e.CharacterIds.Contains(character.Id)));
                DrawCharacterNode(character, dimmed);
            }

            var index = 0;
            var linkIndex = 0;
            foreach (var evt in events)
            {
                var dimEvent = _activeEventId != Guid.Empty && _activeEventId != evt.Id;
                var pos = EventNodePos(evt, index);
                var x = pos.X;
                var y = pos.Y;
                var color = HexColor(evt.Color, Color.FromArgb(255, 91, 91, 214));

                // 连线（先画线）：虚线曲线错开绘制；聚焦事件的参演连线高亮为实线
                foreach (var cid in evt.CharacterIds)
                {
                    if (!nodeById.TryGetValue(cid, out var character)) continue;
                    var cp = EventCharPos(character);
                    var fromP = new Windows.Foundation.Point(x + 62, y + 26);
                    var bend = CurveBend(linkIndex++);
                    var ctrl = CurveCtrl(fromP, cp, bend);
                    var focused = _activeEventId == evt.Id;
                    var curve = new Path
                    {
                        Stroke = new SolidColorBrush(color),
                        StrokeThickness = focused ? 2.8 : dimEvent ? 1.2 : 1.6,
                        Opacity = focused ? 1 : dimEvent ? 0.15 : 0.7,
                        StrokeDashArray = focused ? null : new DoubleCollection { 4, 3 },
                        StrokeLineJoin = Microsoft.UI.Xaml.Media.PenLineJoin.Round,
                        StrokeStartLineCap = Microsoft.UI.Xaml.Media.PenLineCap.Round,
                        StrokeEndLineCap = Microsoft.UI.Xaml.Media.PenLineCap.Round,
                        Data = CurveGeometry(fromP, ctrl, cp),
                        Tag = new EventLinkTag(evt.Id, cid, bend),
                    };
                    ToolTipService.SetToolTip(curve, "点击聚焦该事件参演关联 · 再次点击取消");
                    Graph.Children.Add(curve);
                }

                // 事件节点：卡片 + 四向边缘触点
                var holder = new Grid
                {
                    Width = 124,
                    Opacity = dimEvent ? 0.3 : 1,
                    Tag = "graph-node",
                    // 透明背景让整个卡片区域都能命中拖动，避免点到圆角外空隙变成平移
                    Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
                };
                var card = new Border
                {
                    Padding = new Thickness(10, 8, 10, 9),
                    CornerRadius = new CornerRadius(12),
                    Background = ThemeBrush("WenshuCardBrush") ?? new SolidColorBrush(GColors.White),
                    BorderBrush = new SolidColorBrush(color),
                    BorderThickness = _activeEventId == evt.Id ? new Thickness(2.6) : new Thickness(1.6),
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
                card.Child = stack;
                holder.Children.Add(card);

                for (var dir = 0; dir < 4; dir++)
                {
                    var port = new Ellipse
                    {
                        Width = 9,
                        Height = 9,
                        Fill = ThemeBrush("WenshuCardBrush") ?? new SolidColorBrush(GColors.White),
                        Stroke = new SolidColorBrush(color),
                        StrokeThickness = 1.5,
                        Tag = new LinkPortTag(evt, dir, true),
                        HorizontalAlignment = dir switch
                        {
                            1 => HorizontalAlignment.Right,
                            3 => HorizontalAlignment.Left,
                            _ => HorizontalAlignment.Center,
                        },
                        VerticalAlignment = dir switch
                        {
                            0 => VerticalAlignment.Top,
                            2 => VerticalAlignment.Bottom,
                            _ => VerticalAlignment.Center,
                        },
                        Margin = dir switch
                        {
                            0 => new Thickness(0, -5, 0, 0),
                            1 => new Thickness(0, 0, -5, 0),
                            2 => new Thickness(0, 0, 0, -5),
                            _ => new Thickness(-5, 0, 0, 0),
                        },
                    };
                    ToolTipService.SetToolTip(port, "按住拖到人物头像：建立 / 断开参演关联");
                    port.PointerEntered += (_, _) => SetPortHover(port, true);
                    port.PointerExited += (_, _) => SetPortHover(port, false);
                    holder.Children.Add(port);
                    _linkPorts.Add(port);
                }

                holder.DataContext = evt;
                holder.RightTapped += OnEventNodeRightTapped;
                Canvas.SetLeft(holder, x);
                Canvas.SetTop(holder, y);
                Canvas.SetZIndex(holder, 2);
                Graph.Children.Add(holder);
                _shownEvents.Add(evt);
                index++;
            }

            if (events.Count == 0) AddGraphHint("当前范围内暂无事件");
            UpdateMiniMap();
        }

        /// <summary>事件画布中的人物坐标：首次取 Character 坐标快照，之后完全独立。</summary>
        private Windows.Foundation.Point EventCharPos(Character character)
        {
            if (!_eventCharPos.TryGetValue(character.Id, out var p))
            {
                p = new Windows.Foundation.Point(character.X, character.Y);
                _eventCharPos[character.Id] = p;
            }
            return p;
        }

        /// <summary>事件画布中的事件节点坐标：按三列自动布局初始化一次后独立保存。</summary>
        private Windows.Foundation.Point EventNodePos(TimelineEvent evt, int index)
        {
            if (!_eventNodePos.TryGetValue(evt.Id, out var p))
            {
                p = new Windows.Foundation.Point(120 + (index % 3) * 240, 70 + (index / 3) * 110);
                _eventNodePos[evt.Id] = p;
            }
            return p;
        }

        /// <summary>绘制角色节点（两种模式共用）。</summary>
        private void DrawCharacterNode(Character character, bool dimmed)
        {
            var color = HexColor(character.Color, Color.FromArgb(255, 91, 91, 214));
            var node = new StackPanel
            {
                Width = 84,
                Opacity = dimmed ? 0.3 : 1,
                Tag = "graph-node",
                // 透明背景让整个节点区域都可命中，避免点在头像旁的空隙变成拖动画布
                Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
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

            // 头像圆周四向触点：两个画布共用同一套拖拽牵线交互，但各自独立作用
            for (var dir = 0; dir < 4; dir++)
            {
                var port = new Ellipse
                {
                    Width = 9,
                    Height = 9,
                    Fill = ThemeBrush("WenshuCardBrush") ?? new SolidColorBrush(GColors.White),
                    Stroke = ThemeBrush("WenshuAccentBrush")
                        ?? new SolidColorBrush(Color.FromArgb(255, 0, 120, 212)),
                    StrokeThickness = 1.5,
                    Tag = new LinkPortTag(character, dir, IsEventMode),
                    HorizontalAlignment = dir switch
                    {
                        1 => HorizontalAlignment.Right,
                        3 => HorizontalAlignment.Left,
                        _ => HorizontalAlignment.Center,
                    },
                    VerticalAlignment = dir switch
                    {
                        0 => VerticalAlignment.Top,
                        2 => VerticalAlignment.Bottom,
                        _ => VerticalAlignment.Center,
                    },
                    Margin = dir switch
                    {
                        0 => new Thickness(0, -5, 0, 0),
                        1 => new Thickness(0, 0, -5, 0),
                        2 => new Thickness(0, 0, 0, -5),
                        _ => new Thickness(-5, 0, 0, 0),
                    },
                };
                ToolTipService.SetToolTip(port, IsEventMode
                    ? "按住拖到事件卡片：建立 / 断开参演关联"
                    : "按住拖到另一个人物头像：建立关系");
                port.PointerEntered += (_, _) => SetPortHover(port, true);
                port.PointerExited += (_, _) => SetPortHover(port, false);
                circleGrid.Children.Add(port);
                _linkPorts.Add(port);
            }
            node.Children.Add(circleGrid);
            _shownCharacters.Add(character);

            if (!string.IsNullOrWhiteSpace(character.RoleGenderText))
            {
                node.Children.Add(new TextBlock
                {
                    Text = character.RoleGenderText,
                    FontSize = 10,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center,
                    Foreground = ThemeBrush("WenshuInkTertiaryBrush") ?? new SolidColorBrush(Color.FromArgb(255, 154, 161, 173)),
                    MaxLines = 1,
                    TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
                });
            }

            var pos = IsEventMode
                ? EventCharPos(character)
                : new Windows.Foundation.Point(character.X, character.Y);
            Canvas.SetLeft(node, pos.X - 42);
            Canvas.SetTop(node, pos.Y - 34);
            Canvas.SetZIndex(node, 2);

            node.DataContext = character;
            node.RightTapped += OnNodeRightTapped;
            Graph.Children.Add(node);
        }

        /// <summary>按拖动起点与当前指针位置设置角色坐标（屏幕位移 / 缩放 = 画布逻辑位移）。</summary>
        private void MoveCharacterNode(FrameworkElement node, Character character,
            Windows.Foundation.Point start, double originX, double originY, Windows.Foundation.Point current)
        {
            // 真正无边画布：节点坐标不设边界，只防止极端无效值
            var x = Math.Clamp(originX + (current.X - start.X) / _zoom, -100000, 100000);
            var y = Math.Clamp(originY + (current.Y - start.Y) / _zoom, -100000, 100000);
            // 事件画布只写自己的坐标字典，不改动人物关系画布使用的 Character.X/Y
            if (IsEventMode) _eventCharPos[character.Id] = new Windows.Foundation.Point(x, y);
            else { character.X = x; character.Y = y; }
            Canvas.SetLeft(node, x - 42);
            Canvas.SetTop(node, y - 34);
            UpdateConnectedLines(character);
        }

        /// <summary>拖动事件节点：只写事件画布独立坐标，并同步该事件所有连线的起点。</summary>
        private void MoveEventNode(FrameworkElement node, TimelineEvent evt,
            Windows.Foundation.Point start, double originX, double originY, Windows.Foundation.Point current)
        {
            var x = Math.Clamp(originX + (current.X - start.X) / _zoom, -100000, 100000);
            var y = Math.Clamp(originY + (current.Y - start.Y) / _zoom, -100000, 100000);
            _eventNodePos[evt.Id] = new Windows.Foundation.Point(x, y);
            Canvas.SetLeft(node, x);
            Canvas.SetTop(node, y);
            foreach (var child in Graph.Children)
            {
                if (child is not Path path || path.Tag is not EventLinkTag tag
                    || tag.EventId != evt.Id) continue;
                if (!_eventCharPos.TryGetValue(tag.CharacterId, out var cp)) continue;
                var fromP = new Windows.Foundation.Point(x + 62, y + 26);
                UpdateCurve(path, fromP, CurveCtrl(fromP, cp, tag.Bend), cp);
            }
        }

        /// <summary>拖动人物节点时同步更新与该角色相连的曲线端点（按画布分别处理）。</summary>
        private void UpdateConnectedLines(Character character)
        {
            if (IsEventMode)
            {
                var p = EventCharPos(character);
                foreach (var child in Graph.Children)
                {
                    if (child is not Path path || path.Tag is not EventLinkTag tag
                        || tag.CharacterId != character.Id) continue;
                    if (!_eventNodePos.TryGetValue(tag.EventId, out var ep)) continue;
                    var fromP = new Windows.Foundation.Point(ep.X + 62, ep.Y + 26);
                    UpdateCurve(path, fromP, CurveCtrl(fromP, p, tag.Bend), p);
                }
                return;
            }

            foreach (var child in Graph.Children)
            {
                if (child is not Path path || path.Tag is not RelLinkTag tag) continue;
                var from = ViewModel.Characters.FirstOrDefault(c => c.Id == tag.FromId);
                var to = ViewModel.Characters.FirstOrDefault(c => c.Id == tag.ToId);
                if (from is null || to is null) continue;
                var fromP = new Windows.Foundation.Point(from.X, from.Y);
                var toP = new Windows.Foundation.Point(to.X, to.Y);
                UpdateCurve(path, fromP, CurveCtrl(fromP, toP, tag.Bend), toP);
            }
        }

        // ———————————————————— 无边画布：平移 / 缩放 / 归位 ————————————————————

        private const double MinZoom = 0.4;
        private const double MaxZoom = 2.5;
        private double _zoom = 1;
        private bool _viewInitialized;
        private bool _panning;
        private Windows.Foundation.Point _panStart;
        private double _panOriginX;
        private double _panOriginY;

        private FrameworkElement? _dragNode;
        private Character? _dragCharacter;
        private TimelineEvent? _dragEvent;
        private Windows.Foundation.Point _dragStart;
        private double _dragOriginX;
        private double _dragOriginY;

        private enum GraphHit { Empty, Character, Event, Other }

        private Windows.Foundation.Point ViewportCenter =>
            new(GraphViewport.ActualWidth / 2, GraphViewport.ActualHeight / 2);

        private void UpdateGraphClip() =>
            GraphClip.Rect = new Windows.Foundation.Rect(0, 0, GraphViewport.ActualWidth, GraphViewport.ActualHeight);

        private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateGraphClip();
            UpdateMiniMap();
        }

        // ———— 导航小视图 ————

        private const double MiniPad = 6;
        private double _miniScale;
        private double _miniOriginX;
        private double _miniOriginY;
        private bool _miniDragging;

        /// <summary>右下角导航小视图：缩略节点与连线，框出当前视野；内容溢出视野时用于定位。</summary>
        private void UpdateMiniMap()
        {
            var miniW = MiniMapCanvas.Width;
            var miniH = MiniMapCanvas.Height;
            if (miniW <= 0 || miniH <= 0) return;
            if (GraphViewport.ActualWidth <= 0 || GraphViewport.ActualHeight <= 0 || _zoom <= 0) return;

            // 世界坐标范围 = 内容包围盒 ∪ 当前视野
            var vpW = GraphViewport.ActualWidth / _zoom;
            var vpH = GraphViewport.ActualHeight / _zoom;
            var vpX = -GraphTransform.TranslateX / _zoom;
            var vpY = -GraphTransform.TranslateY / _zoom;
            var hasContent = GetContentBounds(out var cMinX, out var cMinY, out var cMaxX, out var cMaxY);
            var minX = hasContent ? Math.Min(cMinX, vpX) : vpX;
            var minY = hasContent ? Math.Min(cMinY, vpY) : vpY;
            var maxX = hasContent ? Math.Max(cMaxX, vpX + vpW) : vpX + vpW;
            var maxY = hasContent ? Math.Max(cMaxY, vpY + vpH) : vpY + vpH;
            var spanX = Math.Max(1, maxX - minX);
            var spanY = Math.Max(1, maxY - minY);

            _miniScale = Math.Min((miniW - MiniPad * 2) / spanX, (miniH - MiniPad * 2) / spanY);
            _miniOriginX = MiniPad + ((miniW - MiniPad * 2) - spanX * _miniScale) / 2 - minX * _miniScale;
            _miniOriginY = MiniPad + ((miniH - MiniPad * 2) - spanY * _miniScale) / 2 - minY * _miniScale;

            Windows.Foundation.Point Mini(Windows.Foundation.Point p) => new(
                p.X * _miniScale + _miniOriginX,
                p.Y * _miniScale + _miniOriginY);

            MiniMapCanvas.Children.Clear();
            var accent = ThemeBrush("WenshuAccentBrush")
                ?? new SolidColorBrush(Color.FromArgb(255, 0, 120, 212));

            // 人物 / 事件当前坐标（与主画布一致）
            var charPos = new Dictionary<Guid, Windows.Foundation.Point>();
            foreach (var c in _shownCharacters)
                charPos[c.Id] = IsEventMode ? EventCharPos(c) : new Windows.Foundation.Point(c.X, c.Y);
            var evtPos = new Dictionary<Guid, Windows.Foundation.Point>();
            foreach (var evt in _shownEvents)
            {
                var p = EventNodePos(evt, 0);
                evtPos[evt.Id] = new Windows.Foundation.Point(p.X + 62, p.Y + 26);
            }

            // 连线：直线示意（保留原色，弱化透明度）
            foreach (var child in Graph.Children)
            {
                if (child is not Path curve || curve.Data is not PathGeometry) continue;
                Windows.Foundation.Point? from = null, to = null;
                Color color = Color.FromArgb(255, 91, 91, 214);
                if (curve.Tag is RelLinkTag rel)
                {
                    color = rel.Index < ViewModel.Relationships.Count
                        ? HexColor(ViewModel.Relationships[rel.Index].Color, color) : color;
                    if (charPos.TryGetValue(rel.FromId, out var rf)) from = rf;
                    if (charPos.TryGetValue(rel.ToId, out var rt)) to = rt;
                }
                else if (curve.Tag is EventLinkTag link)
                {
                    var owner = _shownEvents.FirstOrDefault(x => x.Id == link.EventId);
                    if (owner is not null) color = HexColor(owner.Color, color);
                    if (evtPos.TryGetValue(link.EventId, out var ef)) from = ef;
                    if (charPos.TryGetValue(link.CharacterId, out var ct)) to = ct;
                }
                else continue;
                if (from is null || to is null) continue;
                var fa = Mini(from.Value);
                var ta = Mini(to.Value);
                MiniMapCanvas.Children.Add(new Line
                {
                    X1 = fa.X,
                    Y1 = fa.Y,
                    X2 = ta.X,
                    Y2 = ta.Y,
                    Stroke = new SolidColorBrush(color),
                    StrokeThickness = 1,
                    Opacity = 0.4,
                    IsHitTestVisible = false,
                });
            }

            // 事件节点：小色块；人物节点：圆点
            foreach (var evt in _shownEvents)
            {
                var p = Mini(evtPos[evt.Id]);
                var box = new Border
                {
                    Width = 13,
                    Height = 8,
                    CornerRadius = new CornerRadius(2),
                    Background = new SolidColorBrush(HexColor(evt.Color, Color.FromArgb(255, 91, 91, 214))),
                    Opacity = 0.9,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(box, p.X - 6.5);
                Canvas.SetTop(box, p.Y - 4);
                MiniMapCanvas.Children.Add(box);
            }
            foreach (var c in _shownCharacters)
            {
                var p = Mini(charPos[c.Id]);
                var dot = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = accent,
                    Stroke = new SolidColorBrush(GColors.White),
                    StrokeThickness = 1,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(dot, p.X - 4);
                Canvas.SetTop(dot, p.Y - 4);
                MiniMapCanvas.Children.Add(dot);
            }

            // 当前视野框
            var rect = new Border
            {
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Color.FromArgb(36, 0, 120, 212)),
                BorderBrush = accent,
                BorderThickness = new Thickness(1.4),
                IsHitTestVisible = false,
            };
            var vpMin = Mini(new Windows.Foundation.Point(vpX, vpY));
            rect.Width = Math.Max(14, vpW * _miniScale);
            rect.Height = Math.Max(10, vpH * _miniScale);
            Canvas.SetLeft(rect, vpMin.X);
            Canvas.SetTop(rect, vpMin.Y);
            Canvas.SetZIndex(rect, 10);
            MiniMapCanvas.Children.Add(rect);
        }

        private void OnMiniMapPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            _miniDragging = true;
            MiniMapCanvas.CapturePointer(e.Pointer);
            MoveViewportToMini(e.GetCurrentPoint(MiniMapCanvas).Position);
            e.Handled = true;
        }

        private void OnMiniMapPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_miniDragging) return;
            MoveViewportToMini(e.GetCurrentPoint(MiniMapCanvas).Position);
            e.Handled = true;
        }

        private void OnMiniMapPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_miniDragging) return;
            _miniDragging = false;
            try { MiniMapCanvas.ReleasePointerCapture(e.Pointer); }
            catch (System.Runtime.InteropServices.COMException) { }
            SaveCurrentView();
            e.Handled = true;
        }

        /// <summary>把小视图上的点设为主画布视野中心。</summary>
        private void MoveViewportToMini(Windows.Foundation.Point p)
        {
            if (_miniScale <= 0) return;
            var wx = (p.X - _miniOriginX) / _miniScale;
            var wy = (p.Y - _miniOriginY) / _miniScale;
            GraphTransform.TranslateX = GraphViewport.ActualWidth / 2 - wx * _zoom;
            GraphTransform.TranslateY = GraphViewport.ActualHeight / 2 - wy * _zoom;
            UpdateMiniMap();
        }

        /// <summary>命中判定：人物 / 事件节点 → 拖动；其它图谱元素 / 工具条 → 不启动平移；空白处 → 平移画布。</summary>
        private GraphHit HitTestGraph(DependencyObject? source, out FrameworkElement? node,
            out Character? character, out TimelineEvent? evt)
        {
            node = null;
            character = null;
            evt = null;
            while (source is not null)
            {
                if (ReferenceEquals(source, ZoomBar)) return GraphHit.Other;
                if (source is FrameworkElement fe && fe.Tag as string == "graph-node")
                {
                    if (fe.DataContext is Character c)
                    {
                        node = fe;
                        character = c;
                        return GraphHit.Character;
                    }
                    if (fe.DataContext is TimelineEvent e)
                    {
                        node = fe;
                        evt = e;
                        return GraphHit.Event;
                    }
                    return GraphHit.Other;
                }
                source = VisualTreeHelper.GetParent(source);
            }
            return GraphHit.Empty;
        }

        private void OnViewportPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(GraphViewport);
            if (point.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse
                && !point.Properties.IsLeftButtonPressed) return;

            // 遗留的牵线 / 拖动状态先清理，避免与新一轮拖动冲突
            if (_linkSource is not null) CancelLink();
            _dragNode = null;
            _dragCharacter = null;
            _dragEvent = null;

            // 从节点边缘触点按下：进入拖拽牵线，不再启动节点拖动
            if (TryHitLinkPort(e.OriginalSource as DependencyObject, out var port) && port is not null)
            {
                BeginLinkFrom(port, PortStart(port));
                _linkPointerId = e.Pointer.PointerId;
                _linkMoved = false;
                GraphViewport.CapturePointer(e.Pointer);
                e.Handled = true;
                return;
            }

            // 点在连线（曲线描边）上：选中关系 / 聚焦事件，再次点击同一条取消
            if (e.OriginalSource is FrameworkElement { Tag: RelLinkTag relTag })
            {
                ViewModel.ActiveRelationIndex =
                    ViewModel.ActiveRelationIndex == relTag.Index ? -1 : relTag.Index;
                BuildGraph();
                e.Handled = true;
                return;
            }
            if (e.OriginalSource is FrameworkElement { Tag: EventLinkTag evtTag })
            {
                _activeEventId = _activeEventId == evtTag.EventId ? Guid.Empty : evtTag.EventId;
                BuildGraph();
                e.Handled = true;
                return;
            }

            var hit = HitTestGraph(e.OriginalSource as DependencyObject, out var node, out var character, out var evt);
            DragLog($"press hit={hit} name={character?.Name ?? evt?.DisplayTitle ?? "-"} screen={point.Position.X:F0},{point.Position.Y:F0} zoom={_zoom:F2} pan={GraphTransform.TranslateX:F0},{GraphTransform.TranslateY:F0}");
            if (hit == GraphHit.Other) return;

            if (hit == GraphHit.Character && node is not null && character is not null)
            {
                _dragNode = node;
                _dragCharacter = character;
                _dragStart = point.Position;
                var origin = IsEventMode
                    ? EventCharPos(character)
                    : new Windows.Foundation.Point(character.X, character.Y);
                _dragOriginX = origin.X;
                _dragOriginY = origin.Y;
            }
            else if (hit == GraphHit.Event && node is not null && evt is not null)
            {
                _dragNode = node;
                _dragEvent = evt;
                _dragStart = point.Position;
                var origin = EventNodePos(evt, 0);
                _dragOriginX = origin.X;
                _dragOriginY = origin.Y;
            }
            else
            {
                _panning = true;
                _panStart = point.Position;
                _panOriginX = GraphTransform.TranslateX;
                _panOriginY = GraphTransform.TranslateY;
            }
            GraphViewport.CapturePointer(e.Pointer);
            e.Handled = true;
        }

        private void OnViewportPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            var p = e.GetCurrentPoint(GraphViewport).Position;
            if (_linkSource is not null)
            {
                if (e.Pointer.PointerId != _linkPointerId) { e.Handled = true; return; }
                _linkMoved = true;
                UpdateLinkPreview(p);
                SetLinkHover(HitLinkTargetAt(p, _linkSource));
                e.Handled = true;
                return;
            }
            if (_dragNode is not null && _dragCharacter is not null)
            {
                MoveCharacterNode(_dragNode, _dragCharacter, _dragStart, _dragOriginX, _dragOriginY, p);
                e.Handled = true;
                return;
            }
            if (_dragNode is not null && _dragEvent is not null)
            {
                MoveEventNode(_dragNode, _dragEvent, _dragStart, _dragOriginX, _dragOriginY, p);
                e.Handled = true;
                return;
            }
            if (!_panning) return;
            GraphTransform.TranslateX = _panOriginX + p.X - _panStart.X;
            GraphTransform.TranslateY = _panOriginY + p.Y - _panStart.Y;
            UpdateMiniMap();
            e.Handled = true;
        }

        private void EndInteraction(PointerRoutedEventArgs e, bool commit)
        {
            // 触点牵线：松开时按坐标命中目标人物，建立关系；取消 / 未拖动则只清理预览
            if (_linkSource is not null && e.Pointer.PointerId == _linkPointerId)
            {
                var source = _linkSource;
                var p = e.GetCurrentPoint(GraphViewport).Position;
                var target = commit && _linkMoved ? HitLinkTargetAt(p, source) : null;
                CancelLink();
                try
                {
                    if (GraphViewport.PointerCaptures.Any(x => x.PointerId == _linkPointerId))
                        GraphViewport.ReleasePointerCapture(e.Pointer);
                }
                catch (System.Runtime.InteropServices.COMException) { }
                e.Handled = true;
                if (target is not null) ApplyLink(source, target);
                return;
            }

            var wasDragging = _dragNode is not null;
            var wasPanning = _panning;
            DragLog($"release drag={wasDragging} pan={wasPanning} name={_dragCharacter?.Name ?? _dragEvent?.DisplayTitle ?? "-"}");
            _dragNode = null;
            _dragCharacter = null;
            _dragEvent = null;
            _panning = false;
            if (wasDragging || wasPanning)
            {
                // 抬笔时系统可能已自动释放捕获
                try { GraphViewport.ReleasePointerCapture(e.Pointer); }
                catch (System.Runtime.InteropServices.COMException) { }
            }
            if (wasDragging) BuildGraph();   // 重建以同步连线 / 关系标签位置
        }

        private void OnViewportPointerReleased(object sender, PointerRoutedEventArgs e) => EndInteraction(e, true);

        private void OnViewportPointerCanceled(object sender, PointerRoutedEventArgs e) => EndInteraction(e, false);

        private void OnViewportPointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(GraphViewport);
            var delta = point.Properties.MouseWheelDelta;
            if (delta == 0) return;
            SetZoomAt(_zoom * (delta > 0 ? 1.1 : 1 / 1.1), point.Position);
            e.Handled = true;
        }

        private void OnZoomOut(object sender, RoutedEventArgs e) => SetZoomAt(_zoom / 1.25, ViewportCenter);

        private void OnZoomIn(object sender, RoutedEventArgs e) => SetZoomAt(_zoom * 1.25, ViewportCenter);

        private void OnZoomPreset(object sender, RoutedEventArgs e)
        {
            var tag = (sender as MenuFlyoutItem)?.Tag as string ?? "1";
            if (tag == "fit")
            {
                FitGraphToViewport();
                return;
            }
            if (double.TryParse(tag, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var scale))
                SetZoomAt(scale, ViewportCenter);
        }

        /// <summary>以锚点为不动点缩放：p' = p × scale + translate。</summary>
        private void SetZoomAt(double value, Windows.Foundation.Point anchor)
        {
            var scale = Math.Clamp(value, MinZoom, MaxZoom);
            if (Math.Abs(scale - _zoom) < 0.0001) return;
            var wx = (anchor.X - GraphTransform.TranslateX) / _zoom;
            var wy = (anchor.Y - GraphTransform.TranslateY) / _zoom;
            _zoom = scale;
            GraphTransform.ScaleX = GraphTransform.ScaleY = scale;
            GraphTransform.TranslateX = anchor.X - wx * scale;
            GraphTransform.TranslateY = anchor.Y - wy * scale;
            ZoomText.Content = $"{_zoom * 100:0}%";
            UpdateMiniMap();
        }

        /// <summary>一键归位：先把挤在一起的节点自动分散排布，再恢复 100% 并居中。</summary>
        private void OnResetView(object sender, RoutedEventArgs e)
        {
            AutoSpreadLayout();
            BuildGraph();
            _zoom = 1;
            GraphTransform.ScaleX = GraphTransform.ScaleY = 1;
            ZoomText.Content = "100%";
            CenterGraphContent();
            SaveCurrentView();
        }

        /// <summary>事件卡片 / 人物节点的碰撞半尺寸（含四向触点与姓名文字余量），以及节点间最小空隙。</summary>
        private const double EventHalfW = 70;
        private const double EventHalfH = 44;
        private const double CharHalfW = 48;
        private const double CharHalfH = 50;
        private const double NodeGap = 30;

        /// <summary>
        /// 分层展开：事件沿外环均匀铺开、人物用黄金角螺旋填充内圈，再按矩形 AABB 碰撞松弛
        /// 推开残留重叠，保证事件卡片与人物头像互不遮挡。只做平移归中，不压缩回视口。
        /// 人物画布写回 Character.X/Y；事件画布只写回自己的独立坐标字典，不影响另一画布。
        /// </summary>
        private void AutoSpreadLayout()
        {
            var scope = ViewModel.RelScopeIds;
            var ids = new List<Guid>();
            var eventFlags = new List<bool>();
            var centers = new List<Windows.Foundation.Point>();
            var halfW = new List<double>();
            var halfH = new List<double>();
            var indexById = new Dictionary<Guid, int>();

            void Add(Guid id, bool isEvent, Windows.Foundation.Point center)
            {
                if (indexById.ContainsKey(id)) return;
                indexById[id] = centers.Count;
                ids.Add(id);
                eventFlags.Add(isEvent);
                centers.Add(center);
                halfW.Add(isEvent ? EventHalfW : CharHalfW);
                halfH.Add(isEvent ? EventHalfH : CharHalfH);
            }

            var events = ViewModel.TimelineEvents.Where(e => ViewModel.EventInScope(e, scope)).ToList();
            if (IsEventMode)
            {
                // 事件卡片以左上角定位，换算成中心点统一参与布局
                foreach (var c in ViewModel.Characters) Add(c.Id, false, EventCharPos(c));
                for (var i = 0; i < events.Count; i++)
                {
                    var p = EventNodePos(events[i], i);
                    Add(events[i].Id, true, new Windows.Foundation.Point(p.X + 62, p.Y + 26));
                }
            }
            else
            {
                foreach (var c in ViewModel.Characters.Where(c => ViewModel.CharInScope(c, scope)))
                    Add(c.Id, false, new Windows.Foundation.Point(c.X, c.Y));
            }

            var n = centers.Count;
            if (n < 2) return;

            // 布局区域允许溢出视野；按节点数自适应放大，保证放得下所有矩形碰撞盒
            var vpW = Math.Max(900, GraphViewport.ActualWidth);
            var vpH = Math.Max(620, GraphViewport.ActualHeight);
            var eventCount = eventFlags.Count(f => f);
            var charCount = n - eventCount;
            var width = Math.Max(vpW * 1.3, Math.Sqrt(n) * 260);
            var height = Math.Max(vpH * 1.3, Math.Sqrt(n) * 210);

            // 事件沿外环均匀铺开，半径按数量保证相邻卡片留得下间隙；人物用黄金角螺旋填内圈
            var rx = Math.Max(width * 0.45, eventCount * (EventHalfW * 2 + NodeGap) / (2 * Math.PI));
            var ry = Math.Max(height * 0.45, eventCount * (EventHalfH * 2 + NodeGap) / (2 * Math.PI));
            const double innerRatio = 0.5;

            var evtIdx = 0;
            var charIdx = 0;
            for (var i = 0; i < n; i++)
            {
                if (IsEventMode && eventFlags[i])
                {
                    var angle = -Math.PI / 2 + 2 * Math.PI * evtIdx / Math.Max(1, eventCount);
                    centers[i] = new Windows.Foundation.Point(Math.Cos(angle) * rx, Math.Sin(angle) * ry);
                    evtIdx++;
                }
                else if (IsEventMode)
                {
                    var angle = charIdx * 2.399963229728653;
                    var radius = Math.Sqrt((charIdx + 0.5) / Math.Max(1, charCount));
                    centers[i] = new Windows.Foundation.Point(
                        Math.Cos(angle) * rx * innerRatio * radius,
                        Math.Sin(angle) * ry * innerRatio * radius);
                    charIdx++;
                }
                else
                {
                    var angle = i * 2.399963229728653;
                    var radius = Math.Sqrt((i + 0.5) / n);
                    centers[i] = new Windows.Foundation.Point(
                        Math.Cos(angle) * rx * radius, Math.Sin(angle) * ry * radius);
                }
            }

            var anchors = centers.ToArray();   // 分层锚点：松弛时弱回拉，避免事件与人物跨层穿插

            // 矩形 AABB 碰撞松弛：沿重叠较小的轴分离，直到所有节点矩形互不相交
            for (var pass = 0; pass < 500; pass++)
            {
                var moved = false;
                for (var i = 0; i < n; i++)
                for (var j = i + 1; j < n; j++)
                {
                    var vx = centers[j].X - centers[i].X;
                    var vy = centers[j].Y - centers[i].Y;
                    var overlapX = halfW[i] + halfW[j] + NodeGap - Math.Abs(vx);
                    var overlapY = halfH[i] + halfH[j] + NodeGap - Math.Abs(vy);
                    if (overlapX <= 0 || overlapY <= 0) continue;   // 两轴同时重叠才算遮挡

                    moved = true;
                    if (overlapX < overlapY)
                    {
                        var sign = vx >= 0 ? 1 : -1;
                        var push = overlapX / 2 + 0.5;
                        centers[i] = new Windows.Foundation.Point(centers[i].X - sign * push, centers[i].Y);
                        centers[j] = new Windows.Foundation.Point(centers[j].X + sign * push, centers[j].Y);
                    }
                    else
                    {
                        var sign = vy >= 0 ? 1 : -1;
                        var push = overlapY / 2 + 0.5;
                        centers[i] = new Windows.Foundation.Point(centers[i].X, centers[i].Y - sign * push);
                        centers[j] = new Windows.Foundation.Point(centers[j].X, centers[j].Y + sign * push);
                    }
                }
                if (!moved) break;
                if (pass >= 380) continue;                         // 末段纯松弛，确保收敛到零重叠
                for (var i = 0; i < n; i++)
                    centers[i] = new Windows.Foundation.Point(
                        centers[i].X + (anchors[i].X - centers[i].X) * 0.015,
                        centers[i].Y + (anchors[i].Y - centers[i].Y) * 0.015);
            }

            // 只做平移归中，不再等比压缩：压缩会把散开的节点重新挤成一团
            var minX = double.MaxValue;
            var maxX = double.MinValue;
            var minY = double.MaxValue;
            var maxY = double.MinValue;
            for (var i = 0; i < n; i++)
            {
                minX = Math.Min(minX, centers[i].X - halfW[i]);
                maxX = Math.Max(maxX, centers[i].X + halfW[i]);
                minY = Math.Min(minY, centers[i].Y - halfH[i]);
                maxY = Math.Max(maxY, centers[i].Y + halfH[i]);
            }
            var cx = (minX + maxX) / 2;
            var cy = (minY + maxY) / 2;
            for (var i = 0; i < n; i++)
                centers[i] = new Windows.Foundation.Point(centers[i].X - cx, centers[i].Y - cy);

            var characterById = ViewModel.Characters.ToDictionary(c => c.Id);
            for (var i = 0; i < n; i++)
            {
                var p = centers[i];
                if (IsEventMode)
                {
                    if (eventFlags[i])
                        _eventNodePos[ids[i]] = new Windows.Foundation.Point(p.X - 62, p.Y - 26);
                    else
                        _eventCharPos[ids[i]] = p;
                }
                else if (characterById.TryGetValue(ids[i], out var c))
                {
                    c.X = p.X;
                    c.Y = p.Y;
                }
            }
        }

        /// <summary>按当前图谱内容包围盒计算适配比例并居中。</summary>
        private void FitGraphToViewport()
        {
            if (GraphViewport.ActualWidth <= 0 || GraphViewport.ActualHeight <= 0) return;
            if (!GetContentBounds(out var minX, out var minY, out var maxX, out var maxY))
            {
                CenterGraphContent();
                return;
            }
            var width = Math.Max(1, maxX - minX + 120);
            var height = Math.Max(1, maxY - minY + 120);
            var scale = Math.Clamp(Math.Min(GraphViewport.ActualWidth / width,
                GraphViewport.ActualHeight / height), MinZoom, 2.0);
            _zoom = scale;
            GraphTransform.ScaleX = GraphTransform.ScaleY = scale;
            ZoomText.Content = $"{_zoom * 100:0}%";
            CenterGraphContent();
        }

        private void CenterGraphContent()
        {
            if (GraphViewport.ActualWidth <= 0 || GraphViewport.ActualHeight <= 0) return;
            if (!GetContentBounds(out var minX, out var minY, out var maxX, out var maxY))
            {
                GraphTransform.TranslateX = GraphViewport.ActualWidth / 2 - 380;
                GraphTransform.TranslateY = GraphViewport.ActualHeight / 2 - 250;
                UpdateMiniMap();
                return;
            }
            GraphTransform.TranslateX = GraphViewport.ActualWidth / 2 - (minX + maxX) / 2 * _zoom;
            GraphTransform.TranslateY = GraphViewport.ActualHeight / 2 - (minY + maxY) / 2 * _zoom;
            UpdateMiniMap();
        }

        /// <summary>当前画布内容包围盒（连线端点 + 节点 / 标签位置，均为画布逻辑坐标）。</summary>
        private bool GetContentBounds(out double minX, out double minY, out double maxX, out double maxY)
        {
            var left = double.MaxValue;
            var top = double.MaxValue;
            var right = double.MinValue;
            var bottom = double.MinValue;

            void Add(double x, double y)
            {
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }

            foreach (var child in Graph.Children)
            {
                if (child is FrameworkElement { Tag: "graph-grid" }) continue;   // 背景网格不计入内容范围
                if (child is Line line)
                {
                    Add(line.X1, line.Y1);
                    Add(line.X2, line.Y2);
                }
                else if (child is Path { Data: PathGeometry pg })
                {
                    // 曲线连线：按几何包围盒计入适配范围
                    var b = pg.Bounds;
                    Add(b.X, b.Y);
                    Add(b.X + b.Width, b.Y + b.Height);
                }
                else if (child is FrameworkElement fe)
                {
                    var x = Canvas.GetLeft(fe);
                    var y = Canvas.GetTop(fe);
                    if (double.IsNaN(x) || double.IsNaN(y)) continue;
                    Add(x, y);
                    Add(x + (double.IsNaN(fe.Width) ? 0 : fe.Width),
                        y + (double.IsNaN(fe.Height) ? 0 : fe.Height));
                }
            }
            minX = left;
            minY = top;
            maxX = right;
            maxY = bottom;
            return left != double.MaxValue;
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

        // ———————————————————— 连线曲线辅助 ————————————————————

        /// <summary>二次贝塞尔控制点：连线中点沿法线偏移 bend。</summary>
        private static Windows.Foundation.Point CurveCtrl(
            Windows.Foundation.Point from, Windows.Foundation.Point to, double bend)
        {
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1) len = 1;
            return new Windows.Foundation.Point(
                (from.X + to.X) / 2 - dy / len * bend,
                (from.Y + to.Y) / 2 + dx / len * bend);
        }

        /// <summary>曲线中点（t = 0.5），供关系标签定位。</summary>
        private static Windows.Foundation.Point CurveMid(
            Windows.Foundation.Point from, Windows.Foundation.Point to, Windows.Foundation.Point ctrl) => new(
                (from.X + to.X) / 4 + ctrl.X / 2,
                (from.Y + to.Y) / 4 + ctrl.Y / 2);

        /// <summary>相邻连线交替弯向并逐级加大弧度，尽量错开减少交叉。</summary>
        private static double CurveBend(int index) =>
            (index % 2 == 0 ? 1 : -1) * (18 + index / 2 % 4 * 14);

        private static PathGeometry CurveGeometry(
            Windows.Foundation.Point from, Windows.Foundation.Point ctrl, Windows.Foundation.Point to)
        {
            var fig = new PathFigure { StartPoint = from, IsClosed = false, IsFilled = false };
            fig.Segments.Add(new QuadraticBezierSegment { Point1 = ctrl, Point2 = to });
            return new PathGeometry { Figures = { fig } };
        }

        /// <summary>拖动节点时原位更新曲线端点与控制点（不重建整条 Path）。</summary>
        private static void UpdateCurve(Path path,
            Windows.Foundation.Point from, Windows.Foundation.Point ctrl, Windows.Foundation.Point to)
        {
            if (path.Data is not PathGeometry g || g.Figures.Count == 0) return;
            var fig = g.Figures[0];
            fig.StartPoint = from;
            if (fig.Segments.Count > 0 && fig.Segments[0] is QuadraticBezierSegment seg)
            {
                seg.Point1 = ctrl;
                seg.Point2 = to;
            }
        }

        // ———————————————————— 画布上下文操作 ————————————————————

        private static void DragLog(string line)
        {
            try
            {
                File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NovelDragDebug.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
            }
            catch { }
        }

        /// <summary>右栏人物卡片拖到画布：给出可放置的光标反馈。</summary>
        private void OnGraphDragOver(object sender, DragEventArgs e)
        {
            DragLog($"over handled={e.Handled} formats=[{string.Join(",", e.DataView.AvailableFormats)}]");
            if (e.Handled) return;
            // 不再按格式过滤：先接受拖放，具体数据在 Drop 里解析
            e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            if (e.DragUIOverride is not null) e.DragUIOverride.Caption = "放到关系图";
            e.Handled = true;
        }

        /// <summary>把拖入的人物放到落点（已有节点则移动过去）。</summary>
        private async void OnGraphDrop(object sender, DragEventArgs e)
        {
            DragLog($"drop handled={e.Handled} formats=[{string.Join(",", e.DataView.AvailableFormats)}]");
            if (e.Handled) return;
            e.Handled = true;
            var deferral = e.GetDeferral();
            // 落点在 await 之前取，避免拖放事件参数失效后坐标拿不到
            var pos = e.GetPosition(GraphViewport);
            DragLog($"drop pos={pos.X:F0},{pos.Y:F0} zoom={_zoom:F2} pan={GraphTransform.TranslateX:F0},{GraphTransform.TranslateY:F0}");
            try
            {
                var view = e.DataView;
                string? idText = null;
                // 自定义属性是同步可得的，优先用；文本格式作为跨页面兜底
                if (view.Properties.TryGetValue("charId", out var prop))
                    idText = prop as string ?? prop?.ToString();
                if (string.IsNullOrWhiteSpace(idText))
                {
                    DragLog("drop no charId prop, reading text async");
                    idText = await view.GetTextAsync();
                }
                DragLog($"drop id=[{idText}]");
                if (!Guid.TryParse(idText?.Trim(), out var charId)) return;

                var character = ViewModel.Characters.FirstOrDefault(c => c.Id == charId);
                DragLog($"drop character={character?.Name ?? "NOT FOUND"}");
                if (character is null) return;

                var x = Math.Clamp((pos.X - GraphTransform.TranslateX) / _zoom, -100000, 100000);
                var y = Math.Clamp((pos.Y - GraphTransform.TranslateY) / _zoom, -100000, 100000);
                if (IsEventMode) _eventCharPos[character.Id] = new Windows.Foundation.Point(x, y);
                else { character.X = x; character.Y = y; }
                ViewModel.TtsStatus = $"已把「{character.Name}」放到当前画布";

                // 下一轮 UI 调度再重建，避免拖放派发期间销毁目标元素树
                if (App.DispatcherQueue is { } queue)
                    queue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, BuildGraph);
                else
                    BuildGraph();
            }
            finally
            {
                deferral.Complete();
            }
        }

        private Windows.Foundation.Point? _pendingCreatePoint;
        private readonly List<Character> _shownCharacters = new();
        private readonly List<TimelineEvent> _shownEvents = new();
        private readonly List<Ellipse> _linkPorts = new();

        // 事件 → 人物画布独立状态：节点坐标、视图与显示集合都不写入 Character.X/Y，
        // 与「人物 ⇄ 人物」画布互不干扰
        private readonly Dictionary<Guid, Windows.Foundation.Point> _eventCharPos = new();
        private readonly Dictionary<Guid, Windows.Foundation.Point> _eventNodePos = new();
        private sealed record GraphViewState(double Zoom, double TranslateX, double TranslateY);
        private GraphViewState _charView = new(1, 0, 0);
        private GraphViewState _eventView = new(1, 0, 0);
        private bool _charViewReady;
        private bool _eventViewReady;
        private bool _builtInEventMode;   // BuildGraph 实际绘制的模式，供 SaveCurrentView 判定归属

        /// <summary>事件连线标记：拖动 / 重绘时精确更新该曲线端点（Bend 为弯曲幅度）。</summary>
        private sealed record EventLinkTag(Guid EventId, Guid CharacterId, double Bend);

        /// <summary>人物关系连线标记：按 Id 精确更新曲线端点，Index 用于点击选中。</summary>
        private sealed record RelLinkTag(int Index, Guid FromId, Guid ToId, double Bend);

        // 节点边缘触点牵线：源触点、指针、预览线、目标高亮框
        private LinkPortTag? _linkSource;
        private Line? _linkPreview;
        private Border? _linkHoverRing;
        private uint _linkPointerId;
        private bool _linkMoved;

        /// <summary>触点标记：所属节点（人物 / 事件）+ 方向（0 上 / 1 右 / 2 下 / 3 左）+ 所属画布。</summary>
        private sealed record LinkPortTag(object Owner, int Direction, bool EventMode);

        /// <summary>牵线的目标节点及其高亮区域。</summary>
        private sealed record LinkTarget(object Owner, Windows.Foundation.Rect Bounds, double Radius);

        private void OnCharacterCreated(Character character)
        {
            if (_pendingCreatePoint is not { } p) return;
            _pendingCreatePoint = null;
            var x = Math.Clamp(p.X, -100000, 100000);
            var y = Math.Clamp(p.Y, -100000, 100000);
            if (IsEventMode) _eventCharPos[character.Id] = new Windows.Foundation.Point(x, y);
            else { character.X = x; character.Y = y; }
            BuildGraph();
        }

        /// <summary>画布空白处右键：新建人物，节点落在点击位置。</summary>
        private void OnViewportRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (_linkSource is not null) { CancelLink(); e.Handled = true; return; }
            var hit = HitTestGraph(e.OriginalSource as DependencyObject, out _, out _, out _);
            if (hit != GraphHit.Empty) return;   // 节点 / 标签 / 工具条有自己的菜单
            var pos = e.GetPosition(GraphViewport);
            var world = new Windows.Foundation.Point(
                (pos.X - GraphTransform.TranslateX) / _zoom,
                (pos.Y - GraphTransform.TranslateY) / _zoom);
            ContextMenuService.Show(GraphViewport, pos, IsEventMode ? "事件画布" : "关系画布",
                new CtxItem("➕ 新建人物", () =>
                {
                    _pendingCreatePoint = world;
                    ViewModel.AddCharacterCommand.Execute(null);
                }));
            e.Handled = true;
        }

        /// <summary>人物节点右键：角色设计 / 参演关联；关系编辑与删除在连线标签上直接进行。</summary>
        private void OnNodeRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (_linkSource is not null) { CancelLink(); e.Handled = true; return; }
            if (sender is not FrameworkElement fe || fe.DataContext is not Character character) return;
            ContextMenuService.Show(fe, e.GetPosition(fe), character.Name,
                new CtxItem("📇 打开角色设计", () => UiShell.Design(character)),
                new CtxItem("🔗 编辑参演关联", () => UiShell.Vm.LinkCharacterCommand.Execute(character)));
            e.Handled = true;
        }

        /// <summary>关系标签右键：编辑 / 聚焦 / 删除（标签本身已支持单击编辑与 ✕ 删除）。</summary>
        private void OnRelationLabelRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not Relationship relation) return;
            ContextMenuService.Show(fe, e.GetPosition(fe), relation.Name,
                new CtxItem("✏️ 编辑关系", () => ViewModel.EditRelationCommand.Execute(relation)),
                new CtxItem("🕸️ 在图谱中聚焦", () =>
                {
                    ViewModel.ActiveRelationIndex = ViewModel.Relationships.IndexOf(relation);
                    BuildGraph();
                }),
                CtxItem.Line(),
                new CtxItem("🗑️ 删除关系", () => ViewModel.DeleteRelationCommand.Execute(relation), Danger: true));
            e.Handled = true;
        }

        /// <summary>事件节点右键：打开事件设计 / 聚焦。</summary>
        private void OnEventNodeRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not TimelineEvent evt) return;
            ContextMenuService.Show(fe, e.GetPosition(fe), evt.DisplayTitle,
                new CtxItem("📇 打开事件设计", () => UiShell.Design(evt)),
                new CtxItem("🕸️ 在图谱中聚焦", () => FocusEvent(evt.Id)));
            e.Handled = true;
        }

        /// <summary>从触点进入拖拽牵线：预览线起点固定在触点，终点跟随指针。</summary>
        private void BeginLinkFrom(LinkPortTag source, Windows.Foundation.Point start)
        {
            CancelLink();
            _linkSource = source;
            _linkPreview = new Line
            {
                X1 = start.X,
                Y1 = start.Y,
                X2 = start.X,
                Y2 = start.Y,
                Stroke = ThemeBrush("WenshuAccentBrush")
                    ?? new SolidColorBrush(Color.FromArgb(255, 0, 120, 212)),
                StrokeThickness = 2.5,
                StrokeDashArray = new DoubleCollection { 5, 3 },
                IsHitTestVisible = false,
                Tag = "link-preview",
            };
            Canvas.SetZIndex(_linkPreview, 5);
            Graph.Children.Add(_linkPreview);
        }

        private void CancelLink()
        {
            if (_linkPreview is not null) Graph.Children.Remove(_linkPreview);
            if (_linkHoverRing is not null) Graph.Children.Remove(_linkHoverRing);
            _linkPreview = null;
            _linkHoverRing = null;
            _linkSource = null;
            _linkMoved = false;
            foreach (var port in _linkPorts) SetPortHover(port, false);
        }

        private void UpdateLinkPreview(Windows.Foundation.Point screen)
        {
            if (_linkPreview is null) return;
            _linkPreview.X2 = (screen.X - GraphTransform.TranslateX) / _zoom;
            _linkPreview.Y2 = (screen.Y - GraphTransform.TranslateY) / _zoom;
        }

        /// <summary>判断命中元素是否位于指定元素子树内（避免点删除按钮时冒泡触发编辑）。</summary>
        private static bool IsInSubtree(DependencyObject? source, DependencyObject root)
        {
            while (source is not null)
            {
                if (ReferenceEquals(source, root)) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        /// <summary>沿元素父链查找头像边缘触点（不越过人物节点）。</summary>
        private static bool TryHitLinkPort(DependencyObject? source, out LinkPortTag? port)
        {
            port = null;
            while (source is not null)
            {
                if (source is FrameworkElement fe)
                {
                    if (fe.Tag is LinkPortTag tag) { port = tag; return true; }
                    if (fe.Tag as string == "graph-node") break;
                }
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        /// <summary>圆周方向 → 相对人物中心的偏移（头像半径 31）。</summary>
        private static Windows.Foundation.Point PortOffset(int dir) => dir switch
        {
            0 => new Windows.Foundation.Point(0, -31),
            1 => new Windows.Foundation.Point(31, 0),
            2 => new Windows.Foundation.Point(0, 31),
            _ => new Windows.Foundation.Point(-31, 0),
        };

        /// <summary>触点在所属画布逻辑坐标中的起点。</summary>
        private Windows.Foundation.Point PortStart(LinkPortTag port)
        {
            if (port.Owner is Character c)
            {
                var off = PortOffset(port.Direction);
                var p = port.EventMode
                    ? EventCharPos(c)
                    : new Windows.Foundation.Point(c.X, c.Y);
                return new Windows.Foundation.Point(p.X + off.X, p.Y + off.Y);
            }
            if (port.Owner is TimelineEvent evt && _eventNodePos.TryGetValue(evt.Id, out var ep))
            {
                return port.Direction switch
                {
                    0 => new Windows.Foundation.Point(ep.X + 62, ep.Y - 5),
                    1 => new Windows.Foundation.Point(ep.X + 129, ep.Y + 26),
                    2 => new Windows.Foundation.Point(ep.X + 62, ep.Y + 57),
                    _ => new Windows.Foundation.Point(ep.X - 5, ep.Y + 26),
                };
            }
            return new Windows.Foundation.Point(0, 0);
        }

        /// <summary>按画布逻辑坐标命中合法目标：事件画布只接受「人物 ↔ 事件」，人物画布只接受人物。</summary>
        private LinkTarget? HitLinkTargetAt(Windows.Foundation.Point screen, LinkPortTag source)
        {
            var x = (screen.X - GraphTransform.TranslateX) / _zoom;
            var y = (screen.Y - GraphTransform.TranslateY) / _zoom;

            if (source.EventMode && source.Owner is Character)
            {
                for (var i = _shownEvents.Count - 1; i >= 0; i--)
                {
                    var evt = _shownEvents[i];
                    if (!_eventNodePos.TryGetValue(evt.Id, out var p)) continue;
                    if (x < p.X - 6 || x > p.X + 130 || y < p.Y - 6 || y > p.Y + 66) continue;
                    return new LinkTarget(evt,
                        new Windows.Foundation.Rect(p.X - 4, p.Y - 4, 132, 68), 12);
                }
                return null;
            }

            for (var i = _shownCharacters.Count - 1; i >= 0; i--)
            {
                var c = _shownCharacters[i];
                if (!source.EventMode && source.Owner is Character self && c.Id == self.Id) continue;
                var p = source.EventMode
                    ? EventCharPos(c)
                    : new Windows.Foundation.Point(c.X, c.Y);
                var dx = x - p.X;
                var dy = y - p.Y;
                if (dx * dx + dy * dy > 42 * 42) continue;
                return new LinkTarget(c,
                    new Windows.Foundation.Rect(p.X - 36, p.Y - 36, 72, 72), 36);
            }
            return null;
        }

        /// <summary>牵线落地：事件画布只改参演关联，人物画布只打开新建关系窗。</summary>
        private void ApplyLink(LinkPortTag source, LinkTarget target)
        {
            if (source.EventMode)
            {
                var evt = source.Owner as TimelineEvent ?? target.Owner as TimelineEvent;
                var character = source.Owner as Character ?? target.Owner as Character;
                if (evt is null || character is null) return;
                // 拖到已关联节点为断开，未关联节点为建立
                if (!evt.CharacterIds.Remove(character.Id)) evt.CharacterIds.Add(character.Id);
                ViewModel.RefreshPoolRefs();
                ViewModel.RefreshRelScope();
                ViewModel.SaveStatus = "未保存";
                BuildGraph();
                return;
            }
            if (source.Owner is Character a && target.Owner is Character b && a.Id != b.Id)
                UiShell.RelationBetween(a.Id, b.Id);
        }

        /// <summary>牵线时的目标节点高亮框（人物为圆、事件为圆角矩形）。</summary>
        private void SetLinkHover(LinkTarget? target)
        {
            if (target is null)
            {
                if (_linkHoverRing is not null) Graph.Children.Remove(_linkHoverRing);
                _linkHoverRing = null;
                return;
            }
            if (_linkHoverRing is null)
            {
                _linkHoverRing = new Border
                {
                    BorderBrush = ThemeBrush("WenshuAccentBrush")
                        ?? new SolidColorBrush(Color.FromArgb(255, 0, 120, 212)),
                    BorderThickness = new Thickness(2.5),
                    Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
                    IsHitTestVisible = false,
                };
                Canvas.SetZIndex(_linkHoverRing, 4);
                Graph.Children.Add(_linkHoverRing);
            }
            _linkHoverRing.Width = target.Bounds.Width;
            _linkHoverRing.Height = target.Bounds.Height;
            _linkHoverRing.CornerRadius = new CornerRadius(target.Radius);
            Canvas.SetLeft(_linkHoverRing, target.Bounds.X);
            Canvas.SetTop(_linkHoverRing, target.Bounds.Y);
        }

        private void SetPortHover(Ellipse port, bool on)
        {
            if (!on && _linkSource is not null) return;
            port.Width = port.Height = on ? 12 : 9;
            port.Fill = on
                ? ThemeBrush("WenshuAccentBrush") ?? new SolidColorBrush(Color.FromArgb(255, 0, 120, 212))
                : ThemeBrush("WenshuCardBrush") ?? new SolidColorBrush(GColors.White);
        }
    }
}
