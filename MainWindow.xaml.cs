using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Novel.Services;
using Novel.ViewModels;
using Windows.Graphics;

namespace Novel
{
    /// <summary>
    /// 应用主窗口：自定义标题栏与根 Frame，内容由 MainPage 承载。
    /// 窗口大小、位置与最大化状态记录在本地偏好数据库中，下次启动恢复。
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        private bool _boundsRestored;

        public MainWindow()
        {
            InitializeComponent();

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            AppWindow.SetIcon("Assets/AppIcon.ico");

            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.PreferredMinimumWidth = 1080;
                presenter.PreferredMinimumHeight = 720;
            }

            // 窗口几何实时缓存：移动 / 缩放 / 最大化切换均写回偏好库
            AppWindow.Changed += OnAppWindowChanged;
            Closed += (_, _) => PreferencesService.Save();

            // 窗口完全就绪后再恢复几何（避免初始化早期 DPI / 位置被系统调整）
            Activated += OnFirstActivated;

            RootFrame.Navigate(typeof(MainPage));

            // 标题栏显示小说书名：打开其他项目或切换章节时同步刷新
            var vm = App.MainViewModel;
            vm.PropertyChanged += OnViewModelPropertyChanged;
            Closed += (_, _) => vm.PropertyChanged -= OnViewModelPropertyChanged;
            UpdateBookTitle();
        }

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // BookTitle：打开其他项目；BreadcrumbText：切换 / 重命名章节与卷
            if (e.PropertyName is nameof(MainViewModel.BookTitle) or nameof(MainViewModel.BreadcrumbText))
                UpdateBookTitle();
        }

        /// <summary>标题栏副标题：《书名》(所在卷 / 当前章)，与原型头部一致。</summary>
        private void UpdateBookTitle()
        {
            var vm = App.MainViewModel;
            var title = string.IsNullOrWhiteSpace(vm.BookTitle) ? "未命名小说" : vm.BookTitle.Trim();
            var subtitle = $"《{title}》";
            if (vm.CurrentChapter is not null && !string.IsNullOrWhiteSpace(vm.BreadcrumbText))
                subtitle += $"({vm.BreadcrumbText})";

            AppTitleBar.Subtitle = subtitle;
            Title = $"墨匠 · 小说创作台 — {subtitle}";
        }

        private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
        {
            if (_boundsRestored) return;
            _boundsRestored = true;
            Activated -= OnFirstActivated;

            var prefs = PreferencesService.Current;
            RestoreBounds(prefs);
            if (AppWindow.Presenter is OverlappedPresenter presenter && prefs.IsMaximized)
            {
                presenter.Maximize();
            }
            PreferencesService.Save();
        }

        private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            // 首次激活前跳过，避免系统初始化的中间位置覆盖记录
            if (!_boundsRestored) return;
            var prefs = PreferencesService.Current;
            if (args.DidPositionChange) { prefs.WindowX = sender.Position.X; prefs.WindowY = sender.Position.Y; }
            if (args.DidSizeChange) { prefs.WindowWidth = sender.Size.Width; prefs.WindowHeight = sender.Size.Height; }
            if (args.DidPresenterChange)
            {
                var maximized = (sender.Presenter as OverlappedPresenter)?.State == OverlappedPresenterState.Maximized;
                prefs.IsMaximized = maximized;
            }
            PreferencesService.Save();
        }

        /// <summary>按偏好数据库恢复窗口大小与位置（窗口完整落在工作区外则回退默认值）。</summary>
        private void RestoreBounds(AppPreferences prefs)
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            var width = prefs.WindowWidth is > 400 and < 8000 ? prefs.WindowWidth : 1440;
            var height = prefs.WindowHeight is > 300 and < 6000 ? prefs.WindowHeight : 920;

            var x = prefs.WindowX;
            var y = prefs.WindowY;
            var positionValid = x > -32000
                && x >= area.X - 8
                && y >= area.Y - 8
                && x + width <= area.X + area.Width + 8
                && y + height <= area.Y + area.Height + 8;
            if (!positionValid)
            {
                x = area.X + Math.Max((area.Width - width) / 2, 0);
                y = area.Y + Math.Max((area.Height - height) / 2, 0);
            }

            AppWindow.Resize(new SizeInt32(width, height));
            AppWindow.Move(new PointInt32(x, y));

            // 以恢复意图为准回写偏好，避免启动期间的中间位置回调污染记录；
            // 用户之后真实移动 / 缩放窗口时仍由 Changed 事件正常更新。
            prefs.WindowWidth = width;
            prefs.WindowHeight = height;
            prefs.WindowX = x;
            prefs.WindowY = y;
            PreferencesService.Save();
        }
    }
}
