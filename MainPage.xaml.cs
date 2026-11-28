using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Novel.Models;
using Novel.Services;
using Novel.ViewModels;

namespace Novel
{
    /// <summary>主页面：三栏创作台（项目树 / 中央视图 / 资料栏）。</summary>
    public sealed partial class MainPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        private bool _darkTheme;
        private bool _focusMode;

        public MainPage()
        {
            InitializeComponent();

            // 从偏好库恢复界面状态（夜间模式 / 专注模式 / 上次视图）
            var prefs = PreferencesService.Current;
            _darkTheme = prefs.IsDarkTheme;
            if (_darkTheme) RootGrid.RequestedTheme = ElementTheme.Dark;
            _focusMode = prefs.FocusMode;
            if (_focusMode) ApplyFocusMode();

            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewFrame.Navigate(typeof(Views.TrackPage));
        }

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.CurrentViewKey)) NavigateToView(ViewModel.CurrentViewKey);
            // 轨道页被缓存，切换章节时需要主动重建画布
            if (e.PropertyName == nameof(MainViewModel.CurrentChapter))
                (ViewFrame.Content as Views.TrackPage)?.RefreshChapter();
        }

        private void NavigateToView(string key)
        {
            var pageType = key switch
            {
                "track" => typeof(Views.TrackPage),
                "outline" => typeof(Views.OutlinePage),
                "timeline" => typeof(Views.TimelinePage),
                "search" => typeof(Views.SearchPage),
                "relations" => typeof(Views.RelationsPage),
                "pool" => typeof(Views.PoolPage),
                _ => typeof(Views.TrackPage),
            };
            if (ViewFrame.Content?.GetType() != pageType) ViewFrame.Navigate(pageType);
        }

        // ———— 顶栏页签 / 侧栏页签 ————

        private void OnTabClick(object sender, RoutedEventArgs e) =>
            ViewModel.SwitchViewCommand.Execute((sender as FrameworkElement)?.Tag as string);

        private void OnSideClick(object sender, RoutedEventArgs e) =>
            ViewModel.SwitchSideCommand.Execute((sender as FrameworkElement)?.Tag as string);

        // ———— 项目树 ————

        private void OnChapterClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Chapter chapter)
                ViewModel.OpenChapterCommand.Execute(chapter);
        }

        private void OnNewChapter(object sender, RoutedEventArgs e) => ViewModel.NewChapterCommand.Execute(null);

        private void OnDeleteNote(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Note note)
                ViewModel.DeleteNoteCommand.Execute(note);
        }

        // ———— 人物池拖拽源 / 场景 BGM ————

        private void OnPaletteDragStarting(object sender, DragStartingEventArgs e)
        {
            // x:Bind 模板中 DataContext 不保证可用，优先取 Tag；标准文本格式作为主通道
            var fe = sender as FrameworkElement;
            var id = fe?.Tag?.ToString()
                ?? (fe?.DataContext as Character)?.Id.ToString();
            if (id is null) return;
            SetCharacterDragData(e, id);
        }

        /// <summary>「旁白」拖拽源：Guid.Empty 表示旁白轨。</summary>
        private void OnNarrationDragStarting(object sender, DragStartingEventArgs e)
            => SetCharacterDragData(e, Guid.Empty.ToString());

        private static void SetCharacterDragData(DragStartingEventArgs e, string id)
        {
            e.Data.SetText(id);
            e.Data.Properties["charId"] = id;
            e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        }

        /// <summary>「··· 更多」：打开人物选择器（轨道页承载，按播放头位置加入）。</summary>
        private void OnMoreCharacters(object sender, RoutedEventArgs e)
            => (ViewFrame.Content as Views.TrackPage)?.OpenCharPicker();

        private void OnSceneBgmClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Scene scene)
                ViewModel.TrySceneBgmCommand.Execute(scene);
        }

        // ———— 菜单栏命令（轨道设计上下文） ————

        private Views.TrackPage? TrackView => ViewFrame.Content as Views.TrackPage;

        private void OnTrackInsertDialogue(object sender, RoutedEventArgs e) => TrackView?.InsertDialogue();
        private void OnTrackStopTts(object sender, RoutedEventArgs e) => Services.TtsService.Instance.Stop();
        private void OnTrackAddScene(object sender, RoutedEventArgs e) => TrackView?.AddFirstSceneMark();
        private void OnTrackAddEvent(object sender, RoutedEventArgs e) => TrackView?.AddFirstEventMark();
        private void OnTrackZoomOut(object sender, RoutedEventArgs e) => TrackView?.ZoomOut();
        private void OnTrackZoomIn(object sender, RoutedEventArgs e) => TrackView?.ZoomIn();
        private void OnTrackZoomReset(object sender, RoutedEventArgs e) => TrackView?.ZoomReset();

        private void OnSave(object sender, RoutedEventArgs e) => ViewModel.SaveProjectCommand.Execute(null);
        private void OnOpen(object sender, RoutedEventArgs e) => ViewModel.OpenProjectCommand.Execute(null);

        private async void OnAbout(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = "关于墨匠",
                PrimaryButtonText = "关闭",
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = "墨匠 · 小说创作台\n\n面向长篇小说的结构化写作工作台：轨道设计、大纲视图、故事时间线、全文检索、人物关系图谱与资源池。\n\n自动保存已开启，每 30 秒静默保存一次；也可随时按 Ctrl+S 手动保存。",
                },
            };
            await dialog.ShowAsync();
        }

        private async void OnShowHistory(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = "历史版本",
                PrimaryButtonText = "关闭",
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    Text = "应用每 30 秒自动保存一次，每次保存都是一个可回退的存档点；如需回到较早版本，可定期用「文件 → 另存」保留阶段性书稿。",
                },
            };
            await dialog.ShowAsync();
        }

        private void OnExport(object sender, RoutedEventArgs e) =>
            ViewModel.ExportCommand.Execute(null);

        // ———— 专注 / 夜间 ————

        private void OnToggleFocus(object sender, RoutedEventArgs e)
        {
            _focusMode = !_focusMode;
            ApplyFocusMode();
            PreferencesService.Current.FocusMode = _focusMode;
            PreferencesService.Save();
        }

        private void ApplyFocusMode()
        {
            LeftPanel.Visibility = _focusMode ? Visibility.Collapsed : Visibility.Visible;
            RightPanel.Visibility = _focusMode ? Visibility.Collapsed : Visibility.Visible;
            MenuBarRow.Visibility = _focusMode ? Visibility.Collapsed : Visibility.Visible;
        }

        private void OnToggleTheme(object sender, RoutedEventArgs e)
        {
            _darkTheme = !_darkTheme;
            RootGrid.RequestedTheme = _darkTheme ? ElementTheme.Dark : ElementTheme.Light;
            PreferencesService.Current.IsDarkTheme = _darkTheme;
            PreferencesService.Save();
        }

        // ———— 统计 ————

        private async void OnShowStats(object sender, RoutedEventArgs e)
        {
            var panel = new StackPanel { Spacing = 8 };
            foreach (var v in ViewModel.Volumes)
            {
                var sum = 0;
                foreach (var c in v.Chapters)
                {
                    c.EnsurePlainText();
                    sum += c.WordCount;
                }
                panel.Children.Add(new Grid
                {
                    ColumnSpacing = 12,
                    Children =
                    {
                        new TextBlock { Text = v.Title },
                        new TextBlock
                        {
                            Text = sum.ToString("N0"),
                            HorizontalAlignment = HorizontalAlignment.Right,
                            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["WenshuInkSecondaryBrush"],
                        },
                    },
                });
            }
            panel.Children.Add(new TextBlock
            {
                Text = $"全书合计：{ViewModel.BookWordsText} 字",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 6, 0, 0),
            });

            var dialog = new ContentDialog
            {
                Title = "字数统计",
                PrimaryButtonText = "关闭",
                XamlRoot = App.Window.Content.XamlRoot,
                Content = panel,
            };
            await dialog.ShowAsync();
        }
    }
}
