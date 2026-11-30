using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Novel.Models;
using Novel.Services;
using Novel.ViewModels;
using Windows.ApplicationModel.DataTransfer;

namespace Novel
{
    /// <summary>主页面：三栏创作台（项目树 / 中央视图 / 资料栏）。</summary>
    public sealed partial class MainPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        private bool _darkTheme;

        public MainPage()
        {
            InitializeComponent();

            // 从偏好库恢复界面状态（夜间模式 / 上次视图）
            var prefs = PreferencesService.Current;
            _darkTheme = prefs.IsDarkTheme;
            if (_darkTheme) RootGrid.RequestedTheme = ElementTheme.Dark;

            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewFrame.Navigate(typeof(Views.TrackPage));

            // 注册窗口级浮层入口：ViewModel / 各视图通过 UiShell 打开设计抽屉与关系浮窗
            UiShell.Main = this;
            UiShell.DesignOpener = ShowDesignDrawer;
            UiShell.AssocOpener = ShowAssociation;
            UiShell.RelationOpener = ShowRelationWindow;
            UiShell.RelationEndpointsOpener = (from, to) => RelWindow.ShowWithEndpoints(from, to);
        }

        /// <summary>去往启动台时退订单例 ViewModel 的事件，避免旧实例残留刷新与引用泄漏。</summary>
        protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedFrom(e);
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        // ———— 窗口级浮层 / 上下文动作 ————

        public void ShowDesignDrawer(object item) => Drawer.Show(item);

        // ———— 左右侧栏收起 / 展开（菜单栏图标按钮控制） ————

        private const double LeftPanelWidth = 250;
        private const double RightPanelWidth = 280;
        private bool _leftPanelCollapsed;
        private bool _rightPanelCollapsed;

        private void OnLeftPanelToggle(object sender, RoutedEventArgs e)
        {
            _leftPanelCollapsed = !_leftPanelCollapsed;
            SetLeftPanelCollapsed(_leftPanelCollapsed);
            LeftSidebarIcon.Glyph = _leftPanelCollapsed ? "\uE76C" : "\uE76B";
            ToolTipService.SetToolTip(LeftSidebarBtn,
                _leftPanelCollapsed ? "展开左侧章节目录" : "收起左侧章节目录");
        }

        private void OnRightPanelToggle(object sender, RoutedEventArgs e)
        {
            _rightPanelCollapsed = !_rightPanelCollapsed;
            SetRightPanelCollapsed(_rightPanelCollapsed);
            RightSidebarIcon.Glyph = _rightPanelCollapsed ? "\uE76B" : "\uE76C";
            ToolTipService.SetToolTip(RightSidebarBtn,
                _rightPanelCollapsed ? "展开右侧人物池与本章信息" : "收起右侧人物池与本章信息");
        }

        /// <summary>收起 / 展开左侧章节目录。</summary>
        public void SetLeftPanelCollapsed(bool collapsed)
        {
            LeftColumn.Width = collapsed ? new GridLength(0) : new GridLength(LeftPanelWidth);
            LeftPanel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>收起 / 展开右侧人物池与本章信息栏。</summary>
        public void SetRightPanelCollapsed(bool collapsed)
        {
            RightColumn.Width = collapsed ? new GridLength(0) : new GridLength(RightPanelWidth);
            RightPanel.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        }

        public void ShowAssociation(object item)
        {
            switch (item)
            {
                case Character c: ViewModel.LinkCharacterCommand.Execute(c); break;
                case TimelineEvent e: ViewModel.LinkEventCommand.Execute(e); break;
                case Scene s: ViewModel.LinkSceneCommand.Execute(s); break;
            }
        }

        public void ShowRelationWindow(object? item) => RelWindow.Show(item as Relationship);

        public async void RenameChapter(Chapter chapter)
        {
            if (ViewModel.IsChapterExportLocked) return;
            var input = new TextBox { Text = chapter.Title };
            var dialog = new ContentDialog
            {
                Title = "重命名章节",
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = input,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var title = input.Text.Trim();
            if (title.Length == 0 || title == chapter.Title) return;
            chapter.Title = title;
            ViewModel.RebuildTree();
            ViewModel.RefreshCounts();
            ViewModel.NotifyBreadcrumbChanged();
            ViewModel.SaveStatus = "未保存";
        }

        public void CopyText(string text)
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            ViewModel.SaveStatus = "已复制章节标题";
        }

        public void FocusEventInGraph(TimelineEvent evt)
        {
            ViewModel.SwitchViewCommand.Execute("relations");
            if (ViewFrame.Content is Views.RelationsPage page) page.FocusEvent(evt.Id);
        }

        private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.CurrentViewKey)) NavigateToView(ViewModel.CurrentViewKey);
            // 轨道页被缓存，切换章节时需要主动重建画布
            if (e.PropertyName == nameof(MainViewModel.CurrentChapter))
                (ViewFrame.Content as Views.TrackPage)?.RefreshChapter();
            if (e.PropertyName == nameof(MainViewModel.ActiveLaneCharId)
                || e.PropertyName == nameof(MainViewModel.ActiveLaneName))
                ApplyCharPoolFilter();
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

        // ———— 右键菜单 / 卡片点击（原型 9.1 / 9.3 / 9.4 / 9.5 / 9.6） ————

        private void OnChapterRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (ViewModel.IsChapterExportLocked) return;
            if (sender is not FrameworkElement fe || fe.DataContext is not Chapter chapter) return;
            ContextMenuService.Show(fe, e.GetPosition(fe), chapter.Title,
                ContextMenuService.ChapterItems(chapter));
            e.Handled = true;
        }

        private void OnCharCardTapped(object sender, TappedRoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Character c) UiShell.Design(c);
        }

        private void OnCharCardRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not Character c) return;
            ContextMenuService.Show(fe, e.GetPosition(fe), c.Name,
                ContextMenuService.CharacterItems(c));
            e.Handled = true;
        }

        private void OnCharChipRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not Character c) return;
            ContextMenuService.Show(fe, e.GetPosition(fe), c.Name,
                ContextMenuService.CharacterItems(c));
            e.Handled = true;
        }

        private void OnEventCardTapped(object sender, TappedRoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TimelineEvent evt) UiShell.Design(evt);
        }

        private void OnEventCardRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not TimelineEvent evt) return;
            ContextMenuService.Show(fe, e.GetPosition(fe), evt.DisplayTitle,
                ContextMenuService.EventItems(evt));
            e.Handled = true;
        }

        private void OnSceneCardTapped(object sender, TappedRoutedEventArgs e)
        {
            // 卡片内的「▶ BGM」按钮不应触发设计抽屉
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            if ((sender as FrameworkElement)?.DataContext is Scene scene) UiShell.Design(scene);
        }

        private void OnSceneCardRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not Scene scene) return;
            ContextMenuService.Show(fe, e.GetPosition(fe), scene.Name,
                ContextMenuService.SceneItems(scene));
            e.Handled = true;
        }

        private static bool IsInsideButton(DependencyObject? source)
        {
            while (source is not null)
            {
                if (source is Button) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        // ———— 章节树空白行：双击行内编辑，输入标题后自动新建章节 ————

        /// <summary>提交期间的防重入：RebuildTree 会销毁输入框并触发 LostFocus。</summary>
        private bool _chapterCommitting;

        private void OnChapterPlaceholderDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (_chapterCommitting) return;
            if (sender is not Border row || row.Child is not Grid grid
                || grid.Children.Count < 2
                || grid.Children[0] is not TextBlock hint
                || grid.Children[1] is not TextBox box) return;
            e.Handled = true;
            if (box.Visibility == Visibility.Visible) return; // 已在编辑，不打断输入
            // 把目标卷缓存在输入框上：RebuildTree 摘除元素后 TreeHelper 取不到父级
            box.Tag = row.Tag ?? (row.DataContext as VolumeNode)?.Source;
            hint.Visibility = Visibility.Collapsed;
            box.Visibility = Visibility.Visible;
            box.Focus(FocusState.Programmatic);
        }

        /// <summary>鼠标悬停时显现提示文字，平时保持空白行外观。</summary>
        private void OnChapterPlaceholderPointerEntered(object sender, PointerRoutedEventArgs e)
        {
            if (sender is Border row && row.Child is Grid grid
                && grid.Children.Count > 1
                && grid.Children[0] is TextBlock hint
                && grid.Children[1] is TextBox box
                && box.Visibility != Visibility.Visible)
                hint.Visibility = Visibility.Visible;
        }

        private void OnChapterPlaceholderPointerExited(object sender, PointerRoutedEventArgs e)
        {
            if (sender is Border row && row.Child is Grid grid
                && grid.Children.Count > 1
                && grid.Children[0] is TextBlock hint
                && grid.Children[1] is TextBox box
                && box.Visibility != Visibility.Visible)
                hint.Visibility = Visibility.Collapsed;
        }

        private void OnChapterPlaceholderKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (sender is not TextBox box) return;
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                CommitChapterPlaceholder(box);
            }
            else if (e.Key == Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                ResetChapterPlaceholder(box);
            }
        }

        private void OnChapterPlaceholderLostFocus(object sender, RoutedEventArgs e)
        {
            if (sender is TextBox box) CommitChapterPlaceholder(box);
        }

        private void CommitChapterPlaceholder(TextBox box)
        {
            if (_chapterCommitting || box.Visibility != Visibility.Visible) return;
            var title = box.Text.Trim();
            if (title.Length == 0)
            {
                ResetChapterPlaceholder(box);
                return;
            }

            _chapterCommitting = true;
            box.Text = ""; // 先清空，避免树重建时 LostFocus 二次提交
            try
            {
                ViewModel.AddChapterToVolume(box.Tag as Volume, title);
            }
            finally
            {
                // 树重建后元素可能已被摘除，这里仅作兜底复位
                ResetChapterPlaceholder(box);
                _chapterCommitting = false;
            }
        }

        private static void ResetChapterPlaceholder(TextBox box)
        {
            box.Text = "";
            box.Visibility = Visibility.Collapsed;
            if (VisualTreeHelper.GetParent(box) is Grid grid
                && grid.Children.Count > 0
                && grid.Children[0] is TextBlock hint)
                hint.Visibility = Visibility.Collapsed;
        }

        private void OnDeleteNote(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Note note)
                ViewModel.DeleteNoteCommand.Execute(note);
        }

        // ———— 人物池：按当前锁定轨道过滤 ————

        private readonly List<Border> _charChips = new();
        private readonly List<Border> _charCards = new();

        private void OnCharChipLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Border b && !_charChips.Contains(b)) _charChips.Add(b);
            ApplyCharPoolFilter();
        }

        private void OnCharChipUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Border b) _charChips.Remove(b);
        }

        private void OnCharCardLoaded(object sender, RoutedEventArgs e)
        {
            if (sender is Border b && !_charCards.Contains(b)) _charCards.Add(b);
            ApplyCharPoolFilter();
        }

        private void OnCharCardUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is Border b) _charCards.Remove(b);
        }

        /// <summary>
        /// 点击已有角色的轨道后，人物池只保留该人物可选：匹配 chip 高亮，其余置灰且禁止拖入；
        /// 未锁定（点击空白 / 再次点击该轨道 / 切换章节）时全部恢复。
        /// </summary>
        private void ApplyCharPoolFilter()
        {
            // 模板项 Loaded 可能早于页级命名元素完成初始化
            if (NarrationChip is null || MoreCharsBtn is null
                || CharPoolTitle is null || CharPoolHint is null) return;
            var locked = ViewModel.ActiveLaneCharId;
            var label = ActiveLaneLabel(locked);

            foreach (var chip in _charChips)
            {
                var enabled = locked is null || ChipId(chip) == locked.Value;
                var highlight = locked is not null && enabled;
                chip.CanDrag = enabled;
                chip.IsHitTestVisible = enabled;
                chip.Opacity = enabled ? 1 : 0.32;
                chip.BorderThickness = new Thickness(highlight ? 2 : 1);
            }

            var narrationEnabled = locked is null || locked == Guid.Empty;
            NarrationChip.CanDrag = narrationEnabled;
            NarrationChip.IsHitTestVisible = narrationEnabled;
            NarrationChip.Opacity = narrationEnabled ? 1 : 0.32;
            NarrationChip.BorderThickness = new Thickness(
                locked == Guid.Empty ? 2 : 1);

            // 本章出场人物卡也可拖入轨道：锁定后只保留资料查看，不再允许拖入
            foreach (var card in _charCards)
            {
                var enabled = locked is null || ChipId(card) == locked.Value;
                card.CanDrag = enabled;
                card.Opacity = enabled ? 1 : 0.55;
            }

            MoreCharsBtn.IsEnabled = locked is null;
            CharPoolTitle.Text = locked is null
                ? "人物池（拖入轨道）"
                : $"人物池 · 仅「{label}」可选";
            CharPoolHint.Text = locked is null
                ? "按住人物拖到中央轨道区域即可生成对话片段"
                : $"「{label}」轨道已锁定 · 一条轨道只放同一人物，点击标尺 / 场景带 / 事件轨道可解除";
        }

        private static Guid ChipId(Border chip) => chip.Tag is Guid g ? g : Guid.Empty;

        private string ActiveLaneLabel(Guid? id)
        {
            if (id is null) return "";
            if (id == Guid.Empty) return "旁白";
            return ViewModel.Characters.FirstOrDefault(c => c.Id == id)?.Name
                ?? ViewModel.ActiveLaneName;
        }

        // ———— 人物池拖拽源 / 场景 BGM ————

        private void OnPaletteDragStarting(object sender, DragStartingEventArgs e)
        {
            // x:Bind 模板中 DataContext 不保证可用，优先取 Tag；标准文本格式作为主通道
            var fe = sender as FrameworkElement;
            var id = fe?.Tag?.ToString()
                ?? (fe?.DataContext as Character)?.Id.ToString();
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "NovelDragDebug.log"), $"{DateTime.Now:HH:mm:ss.fff} source drag id=[{id}] view={ViewModel.CurrentViewKey}{Environment.NewLine}"); } catch { }
            if (id is null) return;
            // 源头兜底：即使视觉过滤被绕过，锁定轨道时也不允许拖出其他人物
            if (!CanDragCharacter(id))
            {
                e.Cancel = true;
                try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "NovelDragDebug.log"), $"{DateTime.Now:HH:mm:ss.fff} source CANCELLED by lane lock{Environment.NewLine}"); } catch { }
                return;
            }
            SetCharacterDragData(e, id);
        }

        /// <summary>「旁白」拖拽源：Guid.Empty 表示旁白轨。</summary>
        private void OnNarrationDragStarting(object sender, DragStartingEventArgs e)
        {
            if (!CanDragCharacter(Guid.Empty.ToString()))
            {
                e.Cancel = true;
                return;
            }
            SetCharacterDragData(e, Guid.Empty.ToString());
        }

        private bool CanDragCharacter(string idText)
        {
            // 轨道锁定只约束「轨道设计」页，关系图等视图的人物拖放不受影响
            if (ViewModel.CurrentViewKey != "track") return true;
            var locked = ViewModel.ActiveLaneCharId;
            if (locked is null) return true;
            if (Guid.TryParse(idText, out var id) && id == locked.Value) return true;
            ViewModel.TtsStatus = $"「{ActiveLaneLabel(locked)}」轨道已锁定 · 只能拖入该人物，点击标尺 / 场景带 / 事件轨道可解除";
            return false;
        }

        private static void SetCharacterDragData(DragStartingEventArgs e, string id)
        {
            e.Data.SetText(id);
            e.Data.Properties["charId"] = id;
            e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        }

        /// <summary>「··· 更多」：打开人物选择器（轨道页承载，按播放头位置加入）。</summary>
        private void OnMoreCharacters(object sender, RoutedEventArgs e)
        {
            if (ViewModel.ActiveLaneCharId is Guid locked)
            {
                ViewModel.TtsStatus = $"「{ActiveLaneLabel(locked)}」轨道已锁定 · 点击标尺 / 场景带 / 事件轨道可解除";
                return;
            }
            (ViewFrame.Content as Views.TrackPage)?.OpenCharPicker();
        }

        private void OnSceneBgmClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Scene scene)
                ViewModel.TrySceneBgmCommand.Execute(scene);
        }

        // ———— 菜单栏命令（轨道设计上下文） ————

        internal Views.TrackPage? TrackView => ViewFrame.Content as Views.TrackPage;

        private void OnTrackInsertDialogue(object sender, RoutedEventArgs e)
        {
            if (!ViewModel.IsChapterExportLocked) TrackView?.InsertDialogue();
        }
        private void OnTrackStopTts(object sender, RoutedEventArgs e) => Services.TtsService.Instance.Stop();
        private void OnTrackAddScene(object sender, RoutedEventArgs e)
        {
            if (!ViewModel.IsChapterExportLocked) TrackView?.AddFirstSceneMark();
        }
        private void OnTrackAddEvent(object sender, RoutedEventArgs e)
        {
            if (!ViewModel.IsChapterExportLocked) TrackView?.AddFirstEventMark();
        }
        private void OnTrackZoomOut(object sender, RoutedEventArgs e) => TrackView?.ZoomOut();
        private void OnTrackZoomIn(object sender, RoutedEventArgs e) => TrackView?.ZoomIn();
        private void OnTrackZoomReset(object sender, RoutedEventArgs e) => TrackView?.ZoomReset();

        private void OnSave(object sender, RoutedEventArgs e) => ViewModel.SaveProjectCommand.Execute(null);
        private void OnOpen(object sender, RoutedEventArgs e) => ViewModel.OpenProjectCommand.Execute(null);
        private void OnSaveAs(object sender, RoutedEventArgs e) => ViewModel.SaveProjectAsCommand.Execute(null);

        private async void OnNewProject(object sender, RoutedEventArgs e)
        {
            var input = new TextBox
            {
                PlaceholderText = "作品名称（如：雾都档案馆）",
                MaxLength = 24,
            };
            var dialog = new ContentDialog
            {
                Title = "新建工程",
                PrimaryButtonText = "创建并开始",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = input,
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                await ViewModel.NewProjectAsync(input.Text);
        }

        /// <summary>回到启动台（最近项目 / 样例工程 / 新建），不保留返回栈。</summary>
        private void OnLaunchpad(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(Views.LaunchPage));
            Frame.BackStack.Clear();
        }

        private async void OnFormatSpec(object sender, RoutedEventArgs e) =>
            await App.ShowFormatSpecDialogAsync();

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

        private void OnExport(object sender, RoutedEventArgs e) =>
            ViewModel.ExportCommand.Execute(null);

        // ———— 导出语音文件 ————

        /// <summary>
        /// 选择范围（当前章节 / 当前卷 / 全部），按角色配音并混入场景 BGM，输出单个 WAV。
        /// </summary>
        private async void OnExportAudio(object sender, RoutedEventArgs e)
        {
            var chapterRadio = new RadioButton { Content = "当前章节", IsChecked = true, GroupName = "AudioScope" };
            var volumeRadio = new RadioButton { Content = "当前卷", GroupName = "AudioScope" };
            var bookRadio = new RadioButton { Content = "全部", GroupName = "AudioScope" };
            var chapterName = ViewModel.CurrentChapter?.Title ?? "未选择";
            var intro = new TextBlock
            {
                FontSize = 12.5,
                LineHeight = 20,
                TextWrapping = TextWrapping.Wrap,
                Text = $"当前章节：{chapterName}\n\n" +
                       "按轨道泳道的角色音色逐段配音（未编排台词的章节按正文旁白朗读），" +
                       "并把场景中配置的 BGM 按时间轴混入。\n\n" +
                       "输出：单个 WAV 文件。需要已安装 edge-tts 且可联网，范围越大耗时越长。",
            };
            var rangeDialog = new ContentDialog
            {
                Title = "导出语音文件",
                PrimaryButtonText = "选择保存位置并导出",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new StackPanel
                {
                    Width = 420,
                    Spacing = 12,
                    Children =
                    {
                        intro,
                        new StackPanel { Spacing = 6, Children = { chapterRadio, volumeRadio, bookRadio } },
                    },
                },
            };
            if (await rangeDialog.ShowAsync() != ContentDialogResult.Primary) return;

            var scope = bookRadio.IsChecked == true ? AudioExportService.Scope.Book
                : volumeRadio.IsChecked == true ? AudioExportService.Scope.Volume
                : AudioExportService.Scope.Chapter;
            await ExportAudioAsync(scope);
        }

        /// <summary>轨道工具条「导出本章语音」：跳过范围选择，固定当前章节，仍让用户选保存位置。</summary>
        public async Task ExportChapterAudioAsync()
        {
            if (ViewModel.CurrentChapter is null)
            {
                await ShowExportMessageAsync("请先在左侧选择一个章节，再导出本章语音。");
                return;
            }
            await ExportAudioAsync(AudioExportService.Scope.Chapter);
        }

        private async Task ExportAudioAsync(AudioExportService.Scope scope)
        {
            if (ViewModel.IsAudioExporting)
            {
                await ShowExportMessageAsync("已有语音导出任务在后台进行，可点击轨道工具条上的进度按钮查看。");
                return;
            }
            if (scope != AudioExportService.Scope.Book && ViewModel.CurrentChapter is null)
            {
                await ShowExportMessageAsync("请先选择一个章节，或选择「全部」范围。");
                return;
            }

            var invalid = Path.GetInvalidFileNameChars();
            string Sanitize(string name) => string.Join('_', name.Split(invalid, StringSplitOptions.RemoveEmptyEntries));
            // 建议文件名按导出范围取：章节导出用章节名，卷导出用卷名，全部用书名
            var baseName = scope == AudioExportService.Scope.Chapter
                ? Sanitize(ViewModel.CurrentChapter?.Title ?? "")
                : scope == AudioExportService.Scope.Volume
                    ? Sanitize(ViewModel.Volumes.FirstOrDefault(
                        v => ViewModel.CurrentChapter is { } ch && v.Chapters.Contains(ch))?.Title ?? "")
                    : Sanitize(ViewModel.Project.Title);
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = Sanitize(ViewModel.Project.Title);
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = "未命名小说";
            var picker = new Windows.Storage.Pickers.FileSavePicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
            picker.SuggestedFileName = baseName + "-语音";
            picker.FileTypeChoices.Add("WAV 语音文件", new List<string> { ".wav" });
            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            // 后台导出：不再弹模态进度框。进度按钮与编辑锁只在本次导出覆盖的章节生效。
            HashSet<Guid>? exportChapterIds = scope switch
            {
                AudioExportService.Scope.Chapter => ViewModel.CurrentChapter is { } ch
                    ? new HashSet<Guid> { ch.Id } : null,
                AudioExportService.Scope.Volume => ViewModel.Volumes.FirstOrDefault(
                    v => ViewModel.CurrentChapter is { } cur && v.Chapters.Contains(cur))
                    ?.Chapters.Select(c => c.Id).ToHashSet(),
                _ => null, // 全书范围：所有章节都算在内
            };
            ViewModel.BeginAudioExport(exportChapterIds);
            var cts = ViewModel.AudioExportCts!;
            var progress = new Progress<AudioExportService.Progress>(ViewModel.ReportAudioExport);
            try
            {
                var result = await AudioExportService.ExportAsync(
                    new AudioExportService.Options(
                        file.Path, scope, ViewModel.Project,
                        ViewModel.Volumes.ToList(), ViewModel.Characters.ToList(),
                        ViewModel.CurrentChapter),
                    progress, cts.Token);
                ViewModel.SaveStatus = result;
                ViewModel.FinishAudioExport($"✓ {result}\n\n文件：{file.Path}", "✓ 导出完成");
            }
            catch (OperationCanceledException)
            {
                ViewModel.FinishAudioExport("导出已取消，未生成语音文件。", "导出已取消");
            }
            catch (Exception ex)
            {
                ViewModel.SaveStatus = "语音导出失败";
                ViewModel.FinishAudioExport("导出失败：" + ex.Message, "✕ 导出失败");
            }
        }

        private static async Task ShowExportMessageAsync(string message)
        {
            await new ContentDialog
            {
                Title = "导出语音文件",
                CloseButtonText = "关闭",
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = message },
            }.ShowAsync();
        }

        // ———— 夜间模式 ————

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
