using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Novel.Models;
using Novel.ViewModels;
using Windows.UI;

namespace Novel.Views
{
    /// <summary>章节编辑器：RichEditBox 正文编辑，与视图模型双向同步（RTF + 纯文本字数）。</summary>
    public sealed partial class EditorPage : Page
    {
        /// <summary>顶栏工具按钮转发的当前编辑器实例。</summary>
        public static EditorPage? Instance { get; private set; }

        public MainViewModel ViewModel => App.MainViewModel;

        private bool _loading;

        public EditorPage()
        {
            InitializeComponent();
            NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
            Instance = this;
            Loaded += OnLoaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            LoadCurrentChapter();
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ApplyExportLock();
        }

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.CurrentChapter)) LoadCurrentChapter();
            if (e.PropertyName is nameof(MainViewModel.TtsActive) or nameof(MainViewModel.TtsPaused))
            {
                UpdateTtsMenuState();
            }
            if (e.PropertyName == nameof(MainViewModel.IsChapterExportLocked)) ApplyExportLock();
        }

        /// <summary>后台导出期间只锁本次导出的章节：标题、格式工具行、正文编辑都不可改。</summary>
        private void ApplyExportLock()
        {
            var locked = ViewModel.IsChapterExportLocked;
            TitleBox.IsReadOnly = locked;
            foreach (var child in EditorTools.Children)
                if (child is Control control) control.IsEnabled = !locked;
            Editor.IsReadOnly = locked;
        }

        private void LoadCurrentChapter()
        {
            var chapter = ViewModel.CurrentChapter;
            _loading = true;
            try
            {
                if (chapter is null)
                {
                    Editor.Document.SetText(TextSetOptions.None, "");
                }
                else
                {
                    Editor.Document.SetText(TextSetOptions.FormatRtf, chapter.Rtf ?? "");
                }
            }
            catch
            {
                // RTF 异常时退回纯文本
                Editor.Document.SetText(TextSetOptions.None, chapter?.PlainText ?? "");
            }
            _loading = false;
        }

        private void OnEditorTextChanged(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            var chapter = ViewModel.CurrentChapter;
            if (chapter is null) return;

            Editor.Document.GetText(TextGetOptions.FormatRtf, out var rtf);
            Editor.Document.GetText(TextGetOptions.None, out var plain);
            chapter.Rtf = rtf;
            ViewModel.NotifyChapterEdited(chapter, plain);
        }

        // ———— 格式命令（顶栏与页内工具行共用） ————

        public void Undo() => Editor.Document.Undo();
        public void Redo() => Editor.Document.Redo();

        public void ToggleBold() => ToggleFormat(f => f.Bold = f.Bold == FormatEffect.On ? FormatEffect.Off : FormatEffect.On);
        public void ToggleItalic() => ToggleFormat(f => f.Italic = f.Italic == FormatEffect.On ? FormatEffect.Off : FormatEffect.On);
        public void ToggleUnderline() => ToggleFormat(f => f.Underline = f.Underline == UnderlineType.Single ? UnderlineType.None : UnderlineType.Single);

        private void OnBold(object sender, RoutedEventArgs e) => ToggleBold();
        private void OnItalic(object sender, RoutedEventArgs e) => ToggleItalic();
        private void OnUnderline(object sender, RoutedEventArgs e) => ToggleUnderline();

        private void ToggleFormat(Action<ITextCharacterFormat> apply)
        {
            var selection = Editor.Document.Selection;
            if (selection is null) return;
            var format = selection.CharacterFormat;
            apply(format);
            selection.CharacterFormat = format;
            Editor.Focus(FocusState.Programmatic);
        }

        /// <summary>段落格式（正文 / 标题 1 / 标题 2 / 引用）作用于当前选区。</summary>
        public void ApplyBlock(string tag)
        {
            var selection = Editor.Document.Selection;
            if (selection is null) return;

            var format = selection.CharacterFormat;
            var paragraph = selection.ParagraphFormat;
            switch (tag)
            {
                case "h1":
                    format.Size = 22;
                    format.Bold = FormatEffect.On;
                    format.Italic = FormatEffect.Off;
                    break;
                case "h2":
                    format.Size = 18;
                    format.Bold = FormatEffect.On;
                    format.Italic = FormatEffect.Off;
                    break;
                case "quote":
                    format.Size = 15;
                    format.Bold = FormatEffect.Off;
                    format.Italic = FormatEffect.On;
                    format.ForegroundColor = ThemeColor("WenshuInkSecondaryColor", Color.FromArgb(255, 107, 114, 128));
                    break;
                default: // 正文
                    format.Size = 16;
                    format.Bold = FormatEffect.Off;
                    format.Italic = FormatEffect.Off;
                    format.Underline = UnderlineType.None;
                    format.ForegroundColor = ThemeColor("WenshuEditorTextColor", Color.FromArgb(255, 43, 43, 43));
                    break;
            }
            selection.CharacterFormat = format;
            Editor.Focus(FocusState.Programmatic);
        }

        private void OnQuote(object sender, RoutedEventArgs e) => ApplyBlock("quote");

        public void InsertSeparator()
        {
            var selection = Editor.Document.Selection;
            if (selection is null) return;
            selection.Text = "\r—— * * * ——\r";
            Editor.Focus(FocusState.Programmatic);
        }

        private void OnSeparator(object sender, RoutedEventArgs e) => InsertSeparator();

        private void OnClearFormat(object sender, RoutedEventArgs e)
        {
            var selection = Editor.Document.Selection;
            if (selection is null) return;
            var format = selection.CharacterFormat;
            format.Size = 16;
            format.Bold = FormatEffect.Off;
            format.Italic = FormatEffect.Off;
            format.Underline = UnderlineType.None;
            format.ForegroundColor = ThemeColor("WenshuEditorTextColor", Color.FromArgb(255, 43, 43, 43));
            selection.CharacterFormat = format;
            Editor.Focus(FocusState.Programmatic);
        }

        private static Color ThemeColor(string key, Color fallback)
        {
            if (Application.Current.Resources.TryGetValue(key, out var value))
            {
                if (value is Color color) return color;
                if (value is SolidColorBrush brush) return brush.Color;
            }
            return fallback;
        }

        // ———— 朗读（edge-tts · 晓伊） ————

        /// <summary>划选文字时朗读选区，否则朗读本章全文；按句合成与高亮。</summary>
        public void TtsPlay()
        {
            Editor.Document.GetText(TextGetOptions.None, out var full);

            var start = 0;
            var end = full.Length;
            var selection = Editor.Document.Selection;
            if (selection is not null && selection.StartPosition != selection.EndPosition)
            {
                start = Math.Clamp(Math.Min(selection.StartPosition, selection.EndPosition), 0, full.Length);
                end = Math.Clamp(Math.Max(selection.StartPosition, selection.EndPosition), 0, full.Length);
            }

            var segments = Services.TtsService.MakeSegments(full, start, end);
            Services.TtsService.Instance.Play(segments);
        }

        public void TtsPauseOrResume() => Services.TtsService.Instance.PauseOrResume();
        public void TtsStop() => Services.TtsService.Instance.Stop();

        /// <summary>朗读推进到某句时在编辑器中高亮该句并滚动到可见。</summary>
        private void OnTtsSegmentRequested(Services.TtsSegment segment)
        {
            Editor.Document.Selection?.SetRange(segment.Start, segment.End);
            Editor.Document.Selection?.ScrollIntoView(Microsoft.UI.Text.PointOptions.None);
        }

        // ———— 右键菜单：朗读与文本命令 ————

        private void OnTtsMenuPlay(object sender, RoutedEventArgs e) => TtsPlay();
        private void OnTtsMenuPause(object sender, RoutedEventArgs e) => TtsPauseOrResume();
        private void OnTtsMenuStop(object sender, RoutedEventArgs e) => TtsStop();

        private void OnTtsRateClicked(object sender, RoutedEventArgs e)
        {
            if (sender is not ToggleMenuFlyoutItem item
                || item.Tag is not string tag
                || !double.TryParse(tag, System.Globalization.CultureInfo.InvariantCulture, out var rate))
            {
                return;
            }

            Services.TtsService.Instance.Rate = rate;
            foreach (var toggle in new[] { Rate050, Rate075, Rate100, Rate125, Rate150, Rate200 })
            {
                toggle.IsChecked = toggle == item;
            }
        }

        private async void OnMenuCut(object sender, RoutedEventArgs e)
        {
            await CopySelectionAsync();
            Editor.Document.Selection?.SetText(Microsoft.UI.Text.TextSetOptions.None, "");
        }

        private async void OnMenuCopy(object sender, RoutedEventArgs e) => await CopySelectionAsync();

        /// <summary>把当前选区以 RTF + 纯文本写入剪贴板。</summary>
        private async Task CopySelectionAsync()
        {
            var selection = Editor.Document.Selection;
            if (selection is null || selection.StartPosition == selection.EndPosition) return;
            selection.GetText(Microsoft.UI.Text.TextGetOptions.FormatRtf, out var rtf);
            selection.GetText(Microsoft.UI.Text.TextGetOptions.None, out var text);

            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            package.SetText(text);
            if (!string.IsNullOrEmpty(rtf)) package.SetRtf(rtf);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
            await Task.CompletedTask;
        }

        private async void OnMenuPaste(object sender, RoutedEventArgs e)
        {
            var selection = Editor.Document.Selection;
            if (selection is null) return;
            try
            {
                var view = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
                if (view.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Rtf))
                {
                    var rtf = await view.GetTextAsync(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Rtf);
                    selection.SetText(Microsoft.UI.Text.TextSetOptions.FormatRtf, rtf);
                }
                else
                {
                    var text = await view.GetTextAsync();
                    selection.SetText(Microsoft.UI.Text.TextSetOptions.None, text);
                }
            }
            catch
            {
                // 剪贴板内容不可读时静默失败
            }
        }

        private void OnMenuSelectAll(object sender, RoutedEventArgs e)
        {
            Editor.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            Editor.Document.GetText(Microsoft.UI.Text.TextGetOptions.None, out var full);
            Editor.Document.Selection?.SetRange(0, full.Length);
        }

        /// <summary>朗读状态变化时同步右键菜单文案与可用性。</summary>
        private void UpdateTtsMenuState()
        {
            var active = ViewModel.TtsActive;
            TtsMenuPlay.Text = active ? "重新开始朗读" : "开始朗读（划选段落时朗读选区）";
            TtsMenuPause.IsEnabled = active;
            TtsMenuPause.Text = ViewModel.TtsPaused ? "继续朗读" : "暂停朗读";
            TtsMenuStop.IsEnabled = active;
        }

        protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            if (Instance != this) Instance = this;
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.TtsSegmentRequested -= OnTtsSegmentRequested;
            ViewModel.TtsSegmentRequested += OnTtsSegmentRequested;
            LoadCurrentChapter();
            base.OnNavigatedTo(e);
        }

        protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            ViewModel.TtsSegmentRequested -= OnTtsSegmentRequested;
            Services.TtsService.Instance.Stop();
            if (Instance == this) Instance = null;
            base.OnNavigatedFrom(e);
        }
    }
}
