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
            ViewFrame.Navigate(typeof(Views.EditorPage));
        }

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.CurrentViewKey)) NavigateToView(ViewModel.CurrentViewKey);
            if (e.PropertyName == nameof(MainViewModel.TtsActive)) UpdateTtsPlayButton();
        }

        private void UpdateTtsPlayButton()
        {
            TtsPlayBtn.Foreground = ViewModel.TtsActive
                ? (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["WenshuAccentBrush"]
                : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["WenshuInkSecondaryBrush"];
        }

        private void NavigateToView(string key)
        {
            var pageType = key switch
            {
                "outline" => typeof(Views.OutlinePage),
                "timeline" => typeof(Views.TimelinePage),
                "search" => typeof(Views.SearchPage),
                "relations" => typeof(Views.RelationsPage),
                _ => typeof(Views.EditorPage),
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

        // ———— 编辑器命令转发 ————

        private Views.EditorPage? Editor => ViewFrame.Content as Views.EditorPage;

        private void OnUndo(object sender, RoutedEventArgs e) => Editor?.Undo();
        private void OnRedo(object sender, RoutedEventArgs e) => Editor?.Redo();
        private void OnBold(object sender, RoutedEventArgs e) => Editor?.ToggleBold();
        private void OnItalic(object sender, RoutedEventArgs e) => Editor?.ToggleItalic();
        private void OnUnderline(object sender, RoutedEventArgs e) => Editor?.ToggleUnderline();

        private void OnBlockChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ViewFrame is null) return; // InitializeComponent 期间的初始选中不处理
            if (Editor is null) return;
            var tag = ((sender as ComboBox)?.SelectedItem as ComboBoxItem)?.Tag as string;
            if (tag is not null) Editor.ApplyBlock(tag);
        }

        private void OnExport(object sender, RoutedEventArgs e) =>
            ViewModel.ExportCommand.Execute(null);

        // ———— 朗读（edge-tts · 晓伊） ————

        private void OnTtsPlay(object sender, RoutedEventArgs e) => Editor?.TtsPlay();
        private void OnTtsPause(object sender, RoutedEventArgs e) => Editor?.TtsPauseOrResume();
        private void OnTtsStop(object sender, RoutedEventArgs e) => Editor?.TtsStop();

        private void OnTtsRateChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TtsRateSelect is null) return; // InitializeComponent 期间的初始选中不处理
            if ((TtsRateSelect.SelectedItem as ComboBoxItem)?.Tag is string tag
                && double.TryParse(tag, System.Globalization.CultureInfo.InvariantCulture, out var rate))
            {
                Services.TtsService.Instance.Rate = rate;
            }
        }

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
            ToolbarRow.Visibility = _focusMode ? Visibility.Collapsed : Visibility.Visible;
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
