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
            ViewModel.Relationships.CollectionChanged += (_, _) => BuildGraph();
            ViewModel.Characters.CollectionChanged += (_, _) => BuildGraph();
            BuildGraph();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        private void OnThemeChanged(FrameworkElement sender, object args) => BuildGraph();

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.ActiveRelationIndex)) BuildGraph();
            if (e.PropertyName == nameof(MainViewModel.TimelineEvents)) BuildGraph();
        }

        private bool IsEventMode => ModeEvent?.IsChecked == true;

        private void OnGraphModeClick(object sender, RoutedEventArgs e)
        {
            // 两个模式按钮互斥
            ModeChar.IsChecked = sender == ModeChar;
            ModeEvent.IsChecked = sender == ModeEvent;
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

            // 连线（先画线，后画节点，保证节点覆盖端点）
            for (var i = 0; i < ViewModel.Relationships.Count; i++)
            {
                var relation = ViewModel.Relationships[i];
                if (!nodeById.TryGetValue(relation.FromId, out var from)
                    || !nodeById.TryGetValue(relation.ToId, out var to)) continue;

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
                var dimmed = highlight >= 0
                    && !ViewModel.Relationships.Any(r =>
                        (r.FromId == character.Id || r.ToId == character.Id)
                        && ViewModel.Relationships.IndexOf(r) == highlight);
                DrawCharacterNode(character, dimmed);
            }
        }

        /// <summary>事件 → 人物图：事件节点连线到其出场角色。</summary>
        private void BuildEventGraph()
        {
            var nodeById = ViewModel.Characters.ToDictionary(c => c.Id, c => c);

            // 角色节点（沿用人物关系图坐标）
            foreach (var character in ViewModel.Characters)
            {
                DrawCharacterNode(character, false);
            }

            // 事件节点：三列自动布局
            const double colWidth = 240;
            const double rowHeight = 110;
            var index = 0;
            foreach (var evt in ViewModel.TimelineEvents)
            {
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
                        StrokeThickness = 1.6,
                        Opacity = 0.7,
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
                    BorderThickness = new Thickness(1.6),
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
            var nameText = new TextBlock
            {
                Text = character.Name,
                FontSize = 12.5,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = new SolidColorBrush(GColors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MaxLines = 1,
                TextTrimming = Microsoft.UI.Xaml.TextTrimming.CharacterEllipsis,
            };
            var circleGrid = new Grid { Width = 62, Height = 62 };
            circleGrid.Children.Add(circle);
            circleGrid.Children.Add(nameText);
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
