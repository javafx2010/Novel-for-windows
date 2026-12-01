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
            FitGraphToViewport();
        }

        /// <summary>从右键菜单「在关系图聚焦」进入事件模式并高亮该事件。</summary>
        public void FocusEvent(Guid eventId)
        {
            ModeChar.IsChecked = false;
            ModeEvent.IsChecked = true;
            _activeEventId = eventId;
            BuildGraph();
            UpdateListState();
        }

        /// <summary>同步副标题；关系与事件的查看 / 编辑改为画布节点右键菜单。</summary>
        private void UpdateListState()
        {
            var baseText = IsEventMode
                ? "方形节点为事件，圆形节点为人物 · 右键节点查看详情 · 右键画布新建人物"
                : "右键画布新建人物 · 右键人物牵出连线建立关系 · 右键连线编辑关系";
            var scope = ViewModel.RelFilterLabel;
            RelSub.Text = scope == "全部范围" ? baseText : baseText + " · 当前范围：" + scope;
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
            if (_linkPreview is not null) CancelLink();   // 重绘会清掉预览线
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
                    Tag = "graph-node",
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
                label.DataContext = relation;
                label.RightTapped += OnRelationLabelRightTapped;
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
                    Tag = "graph-node",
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
                node.DataContext = evt;
                node.RightTapped += OnEventNodeRightTapped;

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
            node.Children.Add(circleGrid);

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

            Canvas.SetLeft(node, character.X - 42);
            Canvas.SetTop(node, character.Y - 34);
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
            character.X = Math.Clamp(originX + (current.X - start.X) / _zoom, -100000, 100000);
            character.Y = Math.Clamp(originY + (current.Y - start.Y) / _zoom, -100000, 100000);
            Canvas.SetLeft(node, character.X - 42);
            Canvas.SetTop(node, character.Y - 34);
            UpdateConnectedLines(character);
        }

        /// <summary>拖动人物节点时同步更新与该角色相连的连线端点。</summary>
        private void UpdateConnectedLines(Character character)
        {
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
        private Windows.Foundation.Point _dragStart;
        private double _dragOriginX;
        private double _dragOriginY;

        private enum GraphHit { Empty, Character, Other }

        private Windows.Foundation.Point ViewportCenter =>
            new(GraphViewport.ActualWidth / 2, GraphViewport.ActualHeight / 2);

        private void UpdateGraphClip() =>
            GraphClip.Rect = new Windows.Foundation.Rect(0, 0, GraphViewport.ActualWidth, GraphViewport.ActualHeight);

        private void OnViewportSizeChanged(object sender, SizeChangedEventArgs e) => UpdateGraphClip();

        /// <summary>命中判定：人物节点 → 拖动；其它图谱元素 / 工具条 → 不启动平移；空白处 → 平移画布。</summary>
        private GraphHit HitTestGraph(DependencyObject? source, out FrameworkElement? node, out Character? character)
        {
            node = null;
            character = null;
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

            if (_linkSource is not null)
            {
                // 牵线模式：点击目标人物完成，点击其它位置取消
                var source = _linkSource;
                var targetHit = HitTestGraph(e.OriginalSource as DependencyObject, out _, out var target);
                CancelLink();
                if (targetHit == GraphHit.Character && target is not null && target.Id != source.Id)
                    UiShell.RelationBetween(source.Id, target.Id);
                e.Handled = true;
                return;
            }

            var hit = HitTestGraph(e.OriginalSource as DependencyObject, out var node, out var character);
            DragLog($"press hit={hit} name={character?.Name ?? "-"} screen={point.Position.X:F0},{point.Position.Y:F0} zoom={_zoom:F2} pan={GraphTransform.TranslateX:F0},{GraphTransform.TranslateY:F0}");
            if (hit == GraphHit.Other) return;

            if (hit == GraphHit.Character && node is not null && character is not null)
            {
                _dragNode = node;
                _dragCharacter = character;
                _dragStart = point.Position;
                _dragOriginX = character.X;
                _dragOriginY = character.Y;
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
                UpdateLinkPreview(p);
                e.Handled = true;
                return;
            }
            if (_dragNode is not null && _dragCharacter is not null)
            {
                MoveCharacterNode(_dragNode, _dragCharacter, _dragStart, _dragOriginX, _dragOriginY, p);
                e.Handled = true;
                return;
            }
            if (!_panning) return;
            GraphTransform.TranslateX = _panOriginX + p.X - _panStart.X;
            GraphTransform.TranslateY = _panOriginY + p.Y - _panStart.Y;
            e.Handled = true;
        }

        private void EndInteraction(PointerRoutedEventArgs e)
        {
            var wasDragging = _dragNode is not null;
            var wasPanning = _panning;
            DragLog($"release drag={wasDragging} pan={wasPanning} name={_dragCharacter?.Name ?? "-"} X={_dragCharacter?.X:F0} Y={_dragCharacter?.Y:F0}");
            _dragNode = null;
            _dragCharacter = null;
            _panning = false;
            if (wasDragging || wasPanning)
            {
                // 抬笔时系统可能已自动释放捕获
                try { GraphViewport.ReleasePointerCapture(e.Pointer); }
                catch (System.Runtime.InteropServices.COMException) { }
            }
            if (wasDragging) BuildGraph();   // 重建以同步关系标签位置
        }

        private void OnViewportPointerReleased(object sender, PointerRoutedEventArgs e) => EndInteraction(e);

        private void OnViewportPointerCanceled(object sender, PointerRoutedEventArgs e) => EndInteraction(e);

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
        }

        /// <summary>一键归位：恢复 100% 并让关系图内容居中。</summary>
        private void OnResetView(object sender, RoutedEventArgs e)
        {
            _zoom = 1;
            GraphTransform.ScaleX = GraphTransform.ScaleY = 1;
            ZoomText.Content = "100%";
            CenterGraphContent();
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
                return;
            }
            GraphTransform.TranslateX = GraphViewport.ActualWidth / 2 - (minX + maxX) / 2 * _zoom;
            GraphTransform.TranslateY = GraphViewport.ActualHeight / 2 - (minY + maxY) / 2 * _zoom;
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
                if (child is Line line)
                {
                    Add(line.X1, line.Y1);
                    Add(line.X2, line.Y2);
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

                character.X = Math.Clamp((pos.X - GraphTransform.TranslateX) / _zoom, -100000, 100000);
                character.Y = Math.Clamp((pos.Y - GraphTransform.TranslateY) / _zoom, -100000, 100000);
                ViewModel.TtsStatus = $"已把「{character.Name}」放到关系图";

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
        private Character? _linkSource;
        private Line? _linkPreview;

        private void OnCharacterCreated(Character character)
        {
            if (_pendingCreatePoint is not { } p) return;
            _pendingCreatePoint = null;
            character.X = Math.Clamp(p.X, -100000, 100000);
            character.Y = Math.Clamp(p.Y, -100000, 100000);
            BuildGraph();
        }

        /// <summary>画布空白处右键：新建人物，节点落在点击位置。</summary>
        private void OnViewportRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (_linkSource is not null) { CancelLink(); e.Handled = true; return; }
            var hit = HitTestGraph(e.OriginalSource as DependencyObject, out _, out _);
            if (hit != GraphHit.Empty) return;   // 节点 / 标签 / 工具条有自己的菜单
            var pos = e.GetPosition(GraphViewport);
            var world = new Windows.Foundation.Point(
                (pos.X - GraphTransform.TranslateX) / _zoom,
                (pos.Y - GraphTransform.TranslateY) / _zoom);
            ContextMenuService.Show(GraphViewport, pos, "关系画布",
                new CtxItem("➕ 新建人物", () =>
                {
                    _pendingCreatePoint = world;
                    ViewModel.AddCharacterCommand.Execute(null);
                }));
            e.Handled = true;
        }

        /// <summary>人物节点右键：牵线建关系 / 角色设计 / 已有关系编辑。</summary>
        private void OnNodeRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not Character character) return;
            var items = new List<CtxItem>
            {
                new("➕ 牵出连线建立关系", () => BeginLinkFrom(character)),
                new("📇 打开角色设计", () => UiShell.Design(character)),
                new("🔗 编辑参演关联", () => UiShell.Vm.LinkCharacterCommand.Execute(character)),
            };
            var relations = ViewModel.Relationships
                .Where(r => r.FromId == character.Id || r.ToId == character.Id).ToList();
            if (relations.Count > 0)
            {
                items.Add(CtxItem.Line());
                foreach (var relation in relations.Take(8))
                    items.Add(new CtxItem("✏️ " + relation.Name, () => ViewModel.EditRelationCommand.Execute(relation)));
            }
            ContextMenuService.Show(fe, e.GetPosition(fe), character.Name, items.ToArray());
            e.Handled = true;
        }

        /// <summary>关系标签右键：编辑 / 聚焦 / 删除。</summary>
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

        /// <summary>进入牵线模式：预览线跟随鼠标，点击目标人物完成关系创建。</summary>
        private void BeginLinkFrom(Character source)
        {
            CancelLink();
            _linkSource = source;
            _linkPreview = new Line
            {
                X1 = source.X,
                Y1 = source.Y,
                X2 = source.X,
                Y2 = source.Y,
                Stroke = new SolidColorBrush(Color.FromArgb(255, 231, 76, 60)),
                StrokeThickness = 2.5,
                StrokeDashArray = new DoubleCollection { 5, 3 },
                IsHitTestVisible = false,
            };
            Canvas.SetZIndex(_linkPreview, 5);
            Graph.Children.Add(_linkPreview);
            GraphHintText.Text = "牵线中：点击目标人物完成关系创建 · 右键空白处取消";
        }

        private void CancelLink()
        {
            if (_linkPreview is not null) Graph.Children.Remove(_linkPreview);
            _linkPreview = null;
            _linkSource = null;
            GraphHintText.Text = "拖动空白处平移 · 右键画布新建人物 · 右键人物牵线 · 滚轮缩放";
        }

        private void UpdateLinkPreview(Windows.Foundation.Point screen)
        {
            if (_linkSource is null || _linkPreview is null) return;
            _linkPreview.X2 = (screen.X - GraphTransform.TranslateX) / _zoom;
            _linkPreview.Y2 = (screen.Y - GraphTransform.TranslateY) / _zoom;
        }
    }
}
