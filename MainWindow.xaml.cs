using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Novel
{
    /// <summary>
    /// 应用主窗口：自定义标题栏与根 Frame，内容由 MainPage 承载。
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            AppWindow.SetIcon("Assets/AppIcon.ico");
            AppWindow.Resize(new Windows.Graphics.SizeInt32(1440, 920));
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.PreferredMinimumWidth = 1080;
                presenter.PreferredMinimumHeight = 720;
            }

            RootFrame.Navigate(typeof(MainPage));
        }
    }
}
