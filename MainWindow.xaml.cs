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
        private const int MinWindowWidth = 1080;
        private const int MinWindowHeight = 720;

        /// <summary>首次启动的普通窗口尺寸（远小于工作区，不接近全屏）。</summary>
        private const int DefaultWindowWidth = 1200;
        private const int DefaultWindowHeight = 780;

        /// <summary>恢复窗口时最多占工作区的比例，避免记住最大化尺寸后启动几乎全屏。</summary>
        private const double MaxWorkAreaRatio = 0.85;

        private bool _boundsRestored;

        public MainWindow()
        {
            InitializeComponent();

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            // 标题栏按钮区与左侧 Mica 标题栏底色一致（#F2F2F8）：深灰图标，悬停略深、按下标志蓝
            var bar = AppWindow.TitleBar;
            bar.BackgroundColor = Windows.UI.Color.FromArgb(255, 242, 242, 248);
            bar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(255, 242, 242, 248);
            bar.ButtonForegroundColor = Windows.UI.Color.FromArgb(255, 31, 31, 31);
            bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(255, 229, 229, 236);
            bar.ButtonHoverForegroundColor = Windows.UI.Color.FromArgb(255, 31, 31, 31);
            bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(255, 0, 120, 212);
            bar.ButtonPressedForegroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255);
            bar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(255, 242, 242, 248);
            bar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(255, 157, 157, 157);

            AppWindow.SetIcon("Assets/AppIcon.ico");

            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.PreferredMinimumWidth = MinWindowWidth;
                presenter.PreferredMinimumHeight = MinWindowHeight;
            }

            // 窗口几何实时缓存：普通窗口下移动 / 缩放写回偏好库
            AppWindow.Changed += OnAppWindowChanged;
            Closed += (_, _) => PreferencesService.Save();

            // 窗口完全就绪后再恢复几何（避免初始化早期 DPI / 位置被系统调整）
            Activated += OnFirstActivated;

            // 先进启动台（最近项目 / 样例工程 / 打开 / 新建），选择项目后再导航到 MainPage
            RootFrame.Navigate(typeof(Views.LaunchPage));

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
            // 启动一律用普通窗口：不再恢复上次的最大化状态，避免一打开就铺满屏幕。
            // 旧偏好里残留的 IsMaximized=true 一并清掉。
            prefs.IsMaximized = false;
            PreferencesService.Save();
        }

        private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            // 首次激活前跳过，避免系统初始化的中间位置覆盖记录
            if (!_boundsRestored) return;
            // 最大化时窗口尺寸等于整个工作区，写回偏好会导致下次启动几乎全屏；
            // 因此只在普通窗口状态下记录几何（用户手动最大化仍可用，只是不被记忆）。
            if ((sender.Presenter as OverlappedPresenter)?.State == OverlappedPresenterState.Maximized) return;

            var prefs = PreferencesService.Current;
            if (args.DidPositionChange) { prefs.WindowX = sender.Position.X; prefs.WindowY = sender.Position.Y; }
            if (args.DidSizeChange) { prefs.WindowWidth = sender.Size.Width; prefs.WindowHeight = sender.Size.Height; }
            PreferencesService.Save();
        }

        /// <summary>
        /// 按偏好数据库恢复普通窗口的大小与位置：
        /// 首次启动用居中默认尺寸；已记录的尺寸最多占工作区 85%，
        /// 避免旧偏好里残留的最大化尺寸让应用一启动就接近全屏。
        /// </summary>
        private void RestoreBounds(AppPreferences prefs)
        {
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
            // 上限不低于窗口最小尺寸，避免 Resize 与 PreferredMinimum 冲突
            var maxWidth = Math.Max(MinWindowWidth, (int)(area.Width * MaxWorkAreaRatio));
            var maxHeight = Math.Max(MinWindowHeight, (int)(area.Height * MaxWorkAreaRatio));
            var requestedWidth = prefs.WindowWidth is > 400 and < 8000 ? prefs.WindowWidth : DefaultWindowWidth;
            var requestedHeight = prefs.WindowHeight is > 300 and < 6000 ? prefs.WindowHeight : DefaultWindowHeight;
            var width = Math.Clamp(requestedWidth, MinWindowWidth, maxWidth);
            var height = Math.Clamp(requestedHeight, MinWindowHeight, maxHeight);

            var x = prefs.WindowX;
            var y = prefs.WindowY;
            var positionValid = x > -32000
                && x >= area.X - 8
                && y >= area.Y - 8
                && x + width <= area.X + area.Width + 8
                && y + height <= area.Y + area.Height + 8;
            // 尺寸被上限收敛（旧偏好残留最大化尺寸）或位置越界时，重新居中
            var sizeAdjusted = requestedWidth != width || requestedHeight != height;
            if (!positionValid || sizeAdjusted)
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
