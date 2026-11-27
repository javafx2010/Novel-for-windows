using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Novel.Models;
using Novel.ViewModels;
using Windows.UI;

namespace Novel.Views
{
    /// <summary>人物关系页：关系表单、关系列表与可视化关系图（环形布局）。</summary>
    public sealed partial class RelationshipsPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        private const double GraphWidth = 820;
        private const double GraphHeight = 430;

        public RelationshipsPage()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            BuildGraph();
            ViewModel.Relationships.CollectionChanged += OnGraphDataChanged;
            ViewModel.Characters.CollectionChanged += OnGraphDataChanged;
            ActualThemeChanged += OnActualThemeChanged;
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            ViewModel.Relationships.CollectionChanged -= OnGraphDataChanged;
            ViewModel.Characters.CollectionChanged -= OnGraphDataChanged;
            ActualThemeChanged -= OnActualThemeChanged;
        }

        private void OnGraphDataChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
            BuildGraph();

        private void OnActualThemeChanged(FrameworkElement sender, object args) => BuildGraph();

        private void OnRefreshGraphClick(object sender, RoutedEventArgs e) => BuildGraph();

        private void OnDeleteRelationClick(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.DataContext is RelationRow row)
                ViewModel.DeleteRelationCommand.Execute(row);
        }

        // —— 关系图绘制 ——

        private static Color ThemeColor(string key, Color fallback)
        {
            if (Application.Current.Resources.TryGetValue(key, out var value))
            {
                if (value is Color color) return color;
                if (value is SolidColorBrush brush) return brush.Color;
            }
            return fallback;
        }

        private static SolidColorBrush ThemeSolid(string key, Color fallback) =>
            new(ThemeColor(key, fallback));

        private static SolidColorBrush TypeBrush(string type) => type switch
        {
            "亲属" => ThemeSolid("WenshuGraphKinColor", Color.FromArgb(255, 94, 122, 104)),
            "爱情" => ThemeSolid("WenshuGraphLoveColor", Color.FromArgb(255, 181, 106, 122)),
            "友情" => ThemeSolid("WenshuGraphFriendColor", Color.FromArgb(255, 90, 122, 154)),
            "敌对" => ThemeSolid("WenshuGraphRivalColor", Color.FromArgb(255, 168, 90, 74)),
            "师徒" or "同门" => ThemeSolid("WenshuGraphMentorColor", Color.FromArgb(255, 122, 106, 154)),
            "上下级" or "同事" => ThemeSolid("WenshuGraphWorkColor", Color.FromArgb(255, 176, 122, 58)),
            _ => ThemeSolid("WenshuGraphOtherColor", Color.FromArgb(255, 122, 115, 108)),
        };

        private static SolidColorBrush RoleBrush(string role) =>
            role.Contains("主角") ? ThemeSolid("WenshuGraphHeroColor", Color.FromArgb(255, 184, 149, 74))
            : role.Contains("反派") ? ThemeSolid("WenshuGraphVillainColor", Color.FromArgb(255, 139, 69, 64))
            : ThemeSolid("WenshuGraphSupportColor", Color.FromArgb(255, 90, 106, 120));

        private void BuildGraph()
        {
            GraphCanvas.Children.Clear();

            var ink = ThemeSolid("WenshuInkColor", Color.FromArgb(255, 42, 36, 28));
            var inkSecondary = ThemeSolid("WenshuInkSecondaryColor", Color.FromArgb(255, 111, 100, 88));
            var nodeStroke = ThemeSolid("WenshuGraphNodeStrokeColor", Color.FromArgb(255, 251, 247, 240));

            var characters = ViewModel.Characters.ToList();
            if (characters.Count == 0)
            {
                var uiFont = Application.Current.Resources["WenshuUiFont"] as FontFamily
                    ?? new FontFamily("Segoe UI Variable");
                var hint = new TextBlock
                {
                    Text = "暂无人物，请先在「人物设计」页添加",
                    FontSize = 16,
                    FontFamily = uiFont,
                    Foreground = inkSecondary,
                };
                hint.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(hint, (GraphWidth - hint.DesiredSize.Width) / 2);
                Canvas.SetTop(hint, (GraphHeight - hint.DesiredSize.Height) / 2);
                GraphCanvas.Children.Add(hint);
                return;
            }

            var positions = new Dictionary<Guid, (double X, double Y)>();
            var radiusX = GraphWidth / 2 - 90;
            var radiusY = GraphHeight / 2 - 60;
            for (var i = 0; i < characters.Count; i++)
            {
                var angle = 2 * Math.PI * i / characters.Count - Math.PI / 2;
                positions[characters[i].Id] = (
                    GraphWidth / 2 + radiusX * Math.Cos(angle),
                    GraphHeight / 2 + radiusY * Math.Sin(angle));
            }

            foreach (var r in ViewModel.Relationships)
            {
                if (!positions.TryGetValue(r.FromId, out var a)
                    || !positions.TryGetValue(r.ToId, out var b)) continue;

                var brush = TypeBrush(r.Type);
                var line = new Line
                {
                    X1 = a.X,
                    Y1 = a.Y,
                    X2 = b.X,
                    Y2 = b.Y,
                    Stroke = brush,
                    StrokeThickness = 1.6,
                    Opacity = 0.9,
                };
                ToolTipService.SetToolTip(line, $"{r.Name}（{r.Type}）");
                GraphCanvas.Children.Add(line);

                var label = new TextBlock
                {
                    Text = r.IsBidirectional ? r.Name : $"{r.Name} →",
                    FontSize = 11,
                    Foreground = brush,
                };
                label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, (a.X + b.X) / 2 - label.DesiredSize.Width / 2);
                Canvas.SetTop(label, (a.Y + b.Y) / 2 - label.DesiredSize.Height / 2);
                GraphCanvas.Children.Add(label);
            }

            foreach (var c in characters)
            {
                var (x, y) = positions[c.Id];
                var node = new Ellipse
                {
                    Width = 36,
                    Height = 36,
                    Fill = RoleBrush(c.Role),
                    Stroke = nodeStroke,
                    StrokeThickness = 2,
                };
                Canvas.SetLeft(node, x - 18);
                Canvas.SetTop(node, y - 18);
                var tip = string.IsNullOrWhiteSpace(c.Personality) ? $"{c.Name}（{c.Role}）" : $"{c.Name}（{c.Role}）\n{c.Personality}";
                ToolTipService.SetToolTip(node, tip);
                GraphCanvas.Children.Add(node);

                var name = new TextBlock
                {
                    Text = c.Name,
                    FontSize = 12,
                    Foreground = ink,
                    Width = 120,
                    TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Canvas.SetLeft(name, x - 60);
                Canvas.SetTop(name, y + 20);
                GraphCanvas.Children.Add(name);
            }
        }
    }
}
