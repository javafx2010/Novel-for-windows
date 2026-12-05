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

        private const string SpecFileName = "工程文件格式规范.md";
        private const string SampleFileName = "sample-project.min.mojiang";
        private const string ReadmeFileName = "使用说明.txt";

        /// <summary>「下载全部」时随包生成的说明文本。</summary>
        private const string ReadmeText = """
            墨匠工程文件格式规范 · 下载包说明
            ================================
            版本 1 · 适用：墨匠 · 小说创作台 v1.0

            本文件夹包含 3 个文件：

            1. 工程文件格式规范.md
               完整字段规范与兼容策略：编码、顶层字段、卷/章/人物/关系/事件/场景/轨道数据、
               UUID 引用关系、版本兼容规则。其他应用按此文档即可生成 .mojiang 工程文件。

            2. sample-project.min.mojiang
               最小合法样例工程（UTF-8 JSON），含 1 卷 1 章、1 人物、1 场景、1 事件和一条
               带片段的轨道。可直接用墨匠「文件 → 打开项目文件」打开查看效果。

            3. 使用说明.txt
               本文件。

            快速开始
            --------
            1. 用墨匠打开 sample-project.min.mojiang，观察卷/章、人物、场景、轨道的呈现方式。
            2. 按 工程文件格式规范.md 的字段表构造自己的 JSON 对象，保存为 .mojiang 文件。
            3. 缺失字段可以省略（解析端取默认值），未知字段会被忽略。
            4. 顶层建议固定写：format = "mojiang-project"，formatVersion = 1。
            """;

        /// <summary>
        /// 弹出工程文件格式规范对话框（启动台与帮助菜单共用）：
        /// 展示格式说明与最小样例节选，并可下载规范文档、样例工程，
        /// 或一次性把规范 + 样例 + 使用说明保存到文件夹。
        /// </summary>
        public static async System.Threading.Tasks.Task ShowFormatSpecDialogAsync()
        {
            var intro = new TextBlock
            {
                FontSize = 12.5,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap,
                Text =
                    "墨匠工程文件（.mojiang）是 UTF-8 编码的 JSON 文本，顶层对象即工程数据 NovelProject。\n" +
                    "标识：format = mojiang-project，formatVersion = 1；未知字段忽略、缺失字段取默认值，旧版 .json 工程可直接打开。\n\n" +
                    "说明文档列出全部字段与兼容策略，样例工程是最小合法工程，可直接用墨匠打开。其他应用按规范生成工程文件即可被墨匠识别。",
            };

            var preview = new Border
            {
                Background = (Brush)Application.Current.Resources["WenshuFieldBrush"],
                BorderBrush = (Brush)Application.Current.Resources["WenshuStrokeBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 8),
                Child = new TextBlock
                {
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    Foreground = (Brush)Application.Current.Resources["WenshuInkSecondaryBrush"],
                    TextWrapping = TextWrapping.Wrap,
                    Text =
                        "最小合法工程（节选）\n" +
                        "{\n" +
                        "  \"format\": \"mojiang-project\",\n" +
                        "  \"formatVersion\": 1,\n" +
                        "  \"title\": \"示例工程\",\n" +
                        "  \"volumes\": [ { \"title\": \"第一卷\",\n" +
                        "       \"chapters\": [ { \"title\": \"第一章 下山\" } ] } ]\n" +
                        "}",
                },
            };

            var status = new TextBlock
            {
                FontSize = 11.5,
                Foreground = (Brush)Application.Current.Resources["WenshuInkSecondaryBrush"],
                TextWrapping = TextWrapping.Wrap,
                Text = "下载的文件来自应用内置资源，可离线获取。",
            };

            var btnSpec = new Button { Content = "⬇ 下载格式规范（.md）", HorizontalAlignment = HorizontalAlignment.Stretch };
            var btnSample = new Button { Content = "⬇ 下载样例工程（.mojiang）", HorizontalAlignment = HorizontalAlignment.Stretch };
            var btnAll = new Button
            {
                Content = "⬇ 下载全部（规范 + 样例 + 使用说明）",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            };

            btnSpec.Click += async (_, _) =>
            {
                status.Text = "正在选择保存位置…";
                status.Text = await SaveOneAsync(SpecFileName, "工程文件格式规范", "Markdown 文档", ".md");
            };
            btnSample.Click += async (_, _) =>
            {
                status.Text = "正在选择保存位置…";
                status.Text = await SaveOneAsync(SampleFileName, "sample-project.min", "墨匠工程", ".mojiang");
            };
            btnAll.Click += async (_, _) =>
            {
                status.Text = "正在选择保存文件夹…";
                status.Text = await SaveAllAsync();
            };

            var buttons = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            buttons.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(btnSpec, 0); Grid.SetColumn(btnSpec, 0);
            Grid.SetRow(btnSample, 0); Grid.SetColumn(btnSample, 1);
            Grid.SetRow(btnAll, 1); Grid.SetColumn(btnAll, 0); Grid.SetColumnSpan(btnAll, 2);
            buttons.Children.Add(btnSpec);
            buttons.Children.Add(btnSample);
            buttons.Children.Add(btnAll);

            var dialog = new ContentDialog
            {
                Title = "工程文件格式规范",
                CloseButtonText = "关闭",
                XamlRoot = Window.Content.XamlRoot,
                Content = new StackPanel
                {
                    Width = 460,
                    Spacing = 10,
                    Children = { intro, preview, buttons, status },
                },
            };
            await dialog.ShowAsync();
        }

        /// <summary>查找随应用打包的 docs 资源（兼容打包 / 非打包两种运行方式）。</summary>
        private static string? FindDocPath(string name)
        {
            var candidates = new List<string> { Path.Combine(AppContext.BaseDirectory, "docs", name) };
            try
            {
                candidates.Add(Path.Combine(
                    Windows.ApplicationModel.Package.Current.InstalledLocation.Path, "docs", name));
            }
            catch { /* 非打包环境没有 InstalledLocation */ }
            return candidates.FirstOrDefault(File.Exists);
        }

        private static async System.Threading.Tasks.Task<byte[]?> ReadDocAsync(string name)
        {
            var path = FindDocPath(name);
            if (path is null) return null;
            try { return await File.ReadAllBytesAsync(path); }
            catch { return null; }
        }

        /// <summary>把一份内置规范资源另存到用户指定路径。</summary>
        private static async System.Threading.Tasks.Task<string> SaveOneAsync(
            string sourceName, string suggestedName, string filterName, string extension)
        {
            var bytes = await ReadDocAsync(sourceName);
            if (bytes is null) return "下载失败：应用内缺少 docs/" + sourceName;
            try
            {
                var picker = new Windows.Storage.Pickers.FileSavePicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle);
                picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
                picker.SuggestedFileName = suggestedName;
                picker.FileTypeChoices.Add(filterName, new List<string> { extension });
                var file = await picker.PickSaveFileAsync();
                if (file is null) return "已取消下载";
                await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
                return "已保存：" + file.Name;
            }
            catch (Exception ex) { return "下载失败：" + ex.Message; }
        }

        /// <summary>一次性下载规范文档、样例工程与使用说明到用户选中的文件夹。</summary>
        private static async System.Threading.Tasks.Task<string> SaveAllAsync()
        {
            var spec = await ReadDocAsync(SpecFileName);
            var sample = await ReadDocAsync(SampleFileName);
            if (spec is null || sample is null) return "下载失败：应用内缺少规范文档或样例工程";
            try
            {
                var picker = new Windows.Storage.Pickers.FolderPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHandle);
                picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
                picker.FileTypeFilter.Add("*");
                var folder = await picker.PickSingleFolderAsync();
                if (folder is null) return "已取消下载";
                await WriteToFolderAsync(folder, SpecFileName, spec);
                await WriteToFolderAsync(folder, SampleFileName, sample);
                await WriteToFolderAsync(folder, ReadmeFileName, System.Text.Encoding.UTF8.GetBytes(ReadmeText));
                return $"已保存到「{folder.Name}」：规范文档 + 样例工程 + 使用说明";
            }
            catch (Exception ex) { return "下载失败：" + ex.Message; }
        }

        private static async System.Threading.Tasks.Task WriteToFolderAsync(
            Windows.Storage.StorageFolder folder, string name, byte[] bytes)
        {
            var file = await folder.CreateFileAsync(name, Windows.Storage.CreationCollisionOption.ReplaceExisting);
            await Windows.Storage.FileIO.WriteBytesAsync(file, bytes);
        }

        /// <summary>
        /// Initializes the singleton application object.
        /// </summary>
        public App()
        {
            UnhandledException += (_, e) => Services.DiagLog.Log($"UNHANDLED: {e.Message}\n{e.Exception?.StackTrace}");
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
