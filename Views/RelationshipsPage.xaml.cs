using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Novel.Models;
using Novel.ViewModels;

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
            ViewModel.Relationships.CollectionChanged += (_, _) => BuildGraph();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            // 页面随导航重建，事件随旧实例一起释放，无需额外清理。
        }

        private void OnRefreshGraphClick(object sender, RoutedEventArgs e) => BuildGraph();

        private void OnDeleteRelationClick(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.DataContext is RelationRow row)
                ViewModel.DeleteRelationCommand.Execute(row);
        }

        // —— 关系图绘制 ——

        private static Brush TypeBrush(string type) => type switch
        {
            "亲属" => new SolidColorBrush(Microsoft.UI.Colors.ForestGreen),
            "爱情" => new SolidColorBrush(Microsoft.UI.Colors.HotPink),
            "友情" => new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue),
            "敌对" => new SolidColorBrush(Microsoft.UI.Colors.IndianRed),
            "师徒" or "同门" => new SolidColorBrush(Microsoft.UI.Colors.MediumPurple),
            "上下级" or "同事" => new SolidColorBrush(Microsoft.UI.Colors.Orange),
            _ => new SolidColorBrush(Microsoft.UI.Colors.Gray),
        };

        private static Brush RoleBrush(string role) =>
            role.Contains("主角") ? new SolidColorBrush(Microsoft.UI.Colors.Goldenrod)
            : role.Contains("反派") ? new SolidColorBrush(Microsoft.UI.Colors.Firebrick)
            : new SolidColorBrush(Microsoft.UI.Colors.SteelBlue);

        private void BuildGraph()
        {
            GraphCanvas.Children.Clear();

            var characters = ViewModel.Characters.ToList();
            if (characters.Count == 0)
            {
                var hint = new TextBlock
                {
                    Text = "暂无人物，请先在“人物设计”页添加",
                    FontSize = 16,
                    Foreground = new SolidColorBrush(Microsoft.UI.Colors.Gray),
                };
                Canvas.SetLeft(hint, GraphWidth / 2 - 120);
                Canvas.SetTop(hint, GraphHeight / 2 - 12);
                GraphCanvas.Children.Add(hint);
                return;
            }

            // 人物环形布局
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

            // 连线（先画线，节点覆盖在上层）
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
                    StrokeThickness = 2,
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

            // 节点
            foreach (var c in characters)
            {
                var (x, y) = positions[c.Id];
                var node = new Ellipse
                {
                    Width = 40,
                    Height = 40,
                    Fill = RoleBrush(c.Role),
                    Stroke = new SolidColorBrush(Microsoft.UI.Colors.White),
                    StrokeThickness = 2,
                };
                Canvas.SetLeft(node, x - 20);
                Canvas.SetTop(node, y - 20);
                var tip = string.IsNullOrWhiteSpace(c.Personality) ? $"{c.Name}（{c.Role}）" : $"{c.Name}（{c.Role}）\n{c.Personality}";
                ToolTipService.SetToolTip(node, tip);
                GraphCanvas.Children.Add(node);

                var name = new TextBlock
                {
                    Text = c.Name,
                    FontSize = 12,
                    Width = 120,
                    TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Canvas.SetLeft(name, x - 60);
                Canvas.SetTop(name, y + 22);
                GraphCanvas.Children.Add(name);
            }
        }
    }
}
