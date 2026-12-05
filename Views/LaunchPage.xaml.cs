using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Novel.Services;
using Novel.ViewModels;

namespace Novel.Views
{
    /// <summary>
    /// 应用启动台：最近项目、样例工程、打开 / 新建工程与快速导览，
    /// 布局与原型「墨匠 · 启动台」一致。选择项目后导航到 MainPage。
    /// </summary>
    public sealed partial class LaunchPage : Page
    {
        /// <summary>最近项目列表项。</summary>
        public sealed record RecentItem(string Path, string Title, string Meta, string Color);

        /// <summary>最近项目图标块的轮换配色（#RRGGBB）。</summary>
        private static readonly string[] RecentColors =
            { "#0067C0", "#5E5CE6", "#FF9F0A", "#2E9E6B", "#B56A7A", "#5A7A9A", "#7A6A9A", "#B07A3A" };

        public MainViewModel ViewModel => App.MainViewModel;

        private string _selectedTemplate = "blank";

        public LaunchPage()
        {
            InitializeComponent();
            Loaded += OnPageLoaded;
        }

        private void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            // 固定浅色，与标题栏按钮及主界面保持一致
            Root.RequestedTheme = ElementTheme.Light;

            var title = ViewModel.Project.Title;
            ContinueTitle.Text = $"继续创作《{title}》";
            var last = ViewModel.CurrentFilePath;
            ContinueMeta.Text = last.Length > 0
                ? $"{Path.GetFileName(last)} · 修改于 {File.GetLastWriteTime(last):yyyy-MM-dd HH:mm}"
                : "打开上次工程继续写作";
            ContinueCard.Visibility = last.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            BuildRecentList();
            ApplyTemplateStyle();
        }

        // ———— 最近项目（左栏） ————

        private void BuildRecentList()
        {
            RecentList.Children.Clear();
            var index = 0;
            foreach (var path in PreferencesService.Current.RecentProjects)
            {
                if (!File.Exists(path)) continue; // 文件已被移动 / 删除的条目不再展示
                if (index >= RecentColors.Length) break;
                RecentList.Children.Add(BuildRecentRow(new RecentItem(
                    path,
                    Path.GetFileNameWithoutExtension(path),
                    "修改于 " + File.GetLastWriteTime(path).ToString("MM-dd HH:mm"),
                    RecentColors[index])));
                index++;
            }
            if (RecentList.Children.Count == 0)
            {
                RecentList.Children.Add(new TextBlock
                {
                    Margin = new Thickness(2, 4, 0, 0),
                    FontSize = 11,
                    Foreground = ResBrush("WenshuInkTertiaryBrush"),
                    Text = "还没有打开过工程文件",
                    TextWrapping = TextWrapping.Wrap,
                });
            }
        }

        private Border BuildRecentRow(RecentItem item)
        {
            var color = Microsoft.UI.Colors.White;
            try { color = ConvertColor(item.Color); }
            catch { /* 颜色解析失败时用白色 */ }

            var row = new Border
            {
                Padding = new Thickness(10, 8, 10, 8),
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Children =
                    {
                        new Border
                        {
                            Width = 34,
                            Height = 34,
                            CornerRadius = new CornerRadius(8),
                            Background = new SolidColorBrush(color),
                            Child = new TextBlock
                            {
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center,
                                FontSize = 16,
                                Text = "📖",
                            },
                        },
                        new StackPanel
                        {
                            VerticalAlignment = VerticalAlignment.Center,
                            Children =
                            {
                                new TextBlock
                                {
                                    FontSize = 12.5,
                                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                                    Foreground = ResBrush("WenshuInkBrush"),
                                    TextTrimming = TextTrimming.CharacterEllipsis,
                                    Text = item.Title,
                                },
                                new TextBlock
                                {
                                    FontSize = 10.5,
                                    Foreground = ResBrush("WenshuInkTertiaryBrush"),
                                    Text = item.Meta,
                                },
                            },
                        },
                    },
                },
            };

            row.PointerEntered += (_, _) => row.Background = ResBrush("WenshuAccentSoftBrush");
            row.PointerExited += (_, _) =>
                row.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            row.Tapped += (_, _) =>
            {
                if (ViewModel.OpenProjectFromPath(item.Path))
                {
                    EnterMain();
                }
                else
                {
                    // 文件已失效：从最近列表移除并刷新
                    PreferencesService.Current.RecentProjects.Remove(item.Path);
                    PreferencesService.Save();
                    BuildRecentList();
                }
            };
            return row;
        }

        private static Windows.UI.Color ConvertColor(string hex)
        {
            var value = Convert.ToUInt32(hex.TrimStart('#'), 16);
            return Windows.UI.Color.FromArgb(
                255, (byte)(value >> 16 & 0xFF), (byte)(value >> 8 & 0xFF), (byte)(value & 0xFF));
        }

        private static Brush ResBrush(string key) =>
            (Brush)Application.Current.Resources[key];

        // ———— 入口卡片 ————

        /// <summary>继续上次工程：ViewModel 在启动时已装载，直接进入主界面。</summary>
        private void OnContinueClick(object sender, RoutedEventArgs e) => EnterMain();

        /// <summary>进入内置样例工程（星海拾遗）。</summary>
        private async void OnSampleClick(object sender, RoutedEventArgs e)
        {
            await ViewModel.LoadSampleProjectAsync();
            EnterMain();
        }

        private async void OnOpenClick(object sender, RoutedEventArgs e)
        {
            if (await ViewModel.OpenProjectInteractiveAsync()) EnterMain();
        }

        private async void OnSpecClick(object sender, RoutedEventArgs e) =>
            await App.ShowFormatSpecDialogAsync();

        // ———— 新建作品 ————

        private async void OnCreateClick(object sender, RoutedEventArgs e)
        {
            await ViewModel.NewProjectAsync(NameBox.Text, _selectedTemplate);
            EnterMain();
        }

        private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter) OnCreateClick(sender, e);
        }

        private void OnTemplateClick(object sender, RoutedEventArgs e)
        {
            _selectedTemplate = (sender as FrameworkElement)?.Tag as string ?? "blank";
            ApplyTemplateStyle();
        }

        /// <summary>刷新题材模板 chips 的选中态。</summary>
        private void ApplyTemplateStyle()
        {
            foreach (var child in TplRow.Children)
            {
                if (child is not Button chip) continue;
                var on = (chip.Tag as string) == _selectedTemplate;
                chip.Background = on ? ResBrush("WenshuAccentBrush") : ResBrush("WenshuFieldBrush");
                chip.BorderBrush = on ? ResBrush("WenshuAccentBrush") : ResBrush("WenshuStrokeStrongBrush");
                chip.Foreground = on
                    ? new SolidColorBrush(Microsoft.UI.Colors.White)
                    : ResBrush("WenshuInkBrush");
            }
        }

        // ———— 快速导览：进入样例工程并直跳对应视图 ————

        private async void OnTourClick(object sender, RoutedEventArgs e)
        {
            await ViewModel.LoadSampleProjectAsync((sender as FrameworkElement)?.Tag as string);
            EnterMain();
        }

        // ———— 进入主界面 ————

        private void EnterMain()
        {
            DiagLog.Log("LaunchPage.EnterMain begin");
            Frame.Navigate(typeof(MainPage));
            DiagLog.Log("LaunchPage.EnterMain navigated");
            Frame.BackStack.Clear();
        }
    }
}
