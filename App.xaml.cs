using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Novel
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        /// <summary>
        /// The main application window. Use <c>App.Window</c> from any class that needs
        /// the window reference (for dialogs, pickers, interop, etc.).
        /// </summary>
        public static Window Window { get; private set; } = null!;

        /// <summary>
        /// The UI thread dispatcher. Use <c>App.DispatcherQueue</c> to marshal calls
        /// to the UI thread. Fully qualified to avoid CS0104 ambiguity with
        /// <see cref="Windows.System.DispatcherQueue"/>.
        /// </summary>
        public static Microsoft.UI.Dispatching.DispatcherQueue DispatcherQueue { get; private set; } = null!;

        /// <summary>
        /// The native window handle (HWND). Use for file pickers,
        /// <c>DataTransferManager</c>, and any WinRT interop that requires
        /// <c>InitializeWithWindow</c>.
        /// </summary>
        public static nint WindowHandle =>
            WinRT.Interop.WindowNative.GetWindowHandle(Window);

        /// <summary>
        /// 应用级共享主视图模型（项目数据、人物与关系）。
        /// </summary>
        public static ViewModels.MainViewModel MainViewModel { get; } = new();

        /// <summary>
        /// 弹出工程文件格式规范摘要对话框（启动台与帮助菜单共用）。
        /// </summary>
        public static async System.Threading.Tasks.Task ShowFormatSpecDialogAsync()
        {
            var lines = new string[]
            {
                "墨匠工程文件（.mojiang）",
                "• 格式：UTF-8 编码的 JSON 文本，顶层对象即工程数据 NovelProject",
                "• 标识：format = \"mojiang-project\"，formatVersion = 1",
                "• 兼容：未知字段忽略，缺失字段取默认值；旧版 .json 工程可直接打开",
                "• 结构：Volumes（卷 / 章）+ Characters / Relationships / WorldTerms /",
                "   Notes / TimelineEvents / Scenes，章节内嵌轨道数据 ChapterTrack",
                "",
                "完整字段规范见仓库 docs/工程文件格式规范.md，其他应用可据此生成工程文件。",
            };
            var dialog = new ContentDialog
            {
                Title = "工程文件格式规范",
                PrimaryButtonText = "关闭",
                XamlRoot = Window.Content.XamlRoot,
                Content = new TextBlock
                {
                    FontSize = 12.5,
                    LineHeight = 21,
                    TextWrapping = TextWrapping.Wrap,
                    Text = string.Join('\n', lines),
                },
            };
            await dialog.ShowAsync();
        }

        /// <summary>
        /// Initializes the singleton application object.
        /// </summary>
        public App()
        {
            InitializeComponent();
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            Window = new MainWindow();
            DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            Window.Activate();
        }
    }
}
