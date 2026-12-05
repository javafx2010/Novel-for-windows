using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Novel.Models;
using Novel.Services;
using Novel.ViewModels;
using Windows.UI;
using GColors = Microsoft.UI.Colors;

namespace Novel.Views
{
    /// <summary>
    /// 轨道设计：音频工作站式章节视图，交互按《轨道设计交互设计说明》实现——
    /// 标尺 / 场景带 / 人物泳道 / 下方统一事件轨道（事件标注平铺，从框上触点牵线关联对话）/ 播放头三态播放。
    /// 事件线索：按住事件框上缘触点拖到对话片段建立 / 断开连接；未手动连线时按关联角色自动推导。
    /// 片段点击选中、拖动移动、右缘拉伸、双击编辑台词；
    /// 右栏人物池可拖入（空轨道自动绑定）；「··· 更多」人物选择器按播放头加入。
    /// </summary>
    public sealed partial class TrackPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        private const double HeaderWidth = 160;
        private const double RulerHeight = 30;
        private const double SceneLaneHeight = 44;
        private const double LaneHeight = 54;
        private const double EventClipTop = 7;
        private const double EventClipHeight = LaneHeight - 14;
        /// <summary>事件轨道固定高度下限：与下方「空白抓手区」分割，不再弹性铺满。</summary>
        private const double EventTrackFixedHeight = 72;

        /// <summary>空白抓手区最小高度，保证小窗口下仍留有一块可拖动区域。</summary>
        private const double PanAreaMinHeight = 96;

        /// <summary>空白抓手区标记：该区域的点击不参与轨道聚焦等编辑态交互。</summary>
        private const string PanAreaTag = "pan-area";

        /// <summary>「插入时间段」每次新增的空白时长（秒），与场景 10 秒一格对齐。</summary>
        private const double InsertGapSeconds = 10;

        /// <summary>选区最小长度（秒）：拖动距离短于此视为单击，只保留插入点。</summary>
        private const double MinSelectionSeconds = 0.5;

        /// <summary>内容元素标记：片段 / 场景块 / 事件块等自带 Pointer 拖拽，选区不接管它们的按下。</summary>
        private const string TrackContentTag = "track-content";

        /// <summary>
        /// 时间轴总长（秒）：读自章节数据，可由「插入时间段」延长；默认 60 兼容旧存档。
        /// </summary>
        private double TrackSeconds
        {
            get
            {
                var track = ViewModel.CurrentChapter is { } chapter ? ViewModel.EnsureChapterTrack(chapter) : null;
                return track is { TrackSeconds: > 0 } ? track.TrackSeconds : 60;
            }
        }

        /// <summary>空台词片段的占位时长（秒）：填写台词后按 1 秒 3 个字自动折算。</summary>
        private const double DefaultClipDur = 8;

        /// <summary>折算后的片段若超出章节时间轴，按需延长，避免胶囊画到时间轴之外。</summary>
        private void EnsureTrackSecondsFor(TrackClip clip)
        {
            var needed = clip.Start + clip.Dur + 2;
            if (needed > TrackSeconds) Track.TrackSeconds = Math.Ceiling(needed);
        }

        /// <summary>右键菜单「插入片段」的空台词占位时长（秒）：填写台词后按 1 秒 3 字折算。</summary>
        private const double ContextClipDur = 8;

        /// <summary>新建事件标注的默认时长（秒）。</summary>
        private const double DefaultEventDur = 6;

        /// <summary>场景单元（秒）：场景块默认时长 / 场景带分格单位，一个场景占一格。</summary>
        private const int SceneUnitSeconds = 10;

        /// <summary>极短台词的最小占位（秒）：与导入排布的最小占位一致。</summary>
        private const double MinClipSeconds = TrackLayoutService.MinOccupancySeconds;

        /// <summary>低缩放下的绝对像素兜底，保证极短胶囊的头像与拉伸把手仍可见。</summary>
        private const double MinClipPixels = 84;

        /// <summary>胶囊宽度按「时长 × 像素/秒」换算，长度随折算时间成正比。</summary>
        private double ClipWidth(TrackClip clip) =>
            Math.Max(MinClipPixels, Math.Max(MinClipSeconds, clip.Dur) * Pps);

        /// <summary>事件框最小可视宽度（px），同上保证右缘拉伸把手可见。</summary>
        private const double MinEventWidth = 140;

        /// <summary>100% 缩放时的像素 / 秒（原型逻辑宽度 1600 / 60s）。</summary>
        private const double BasePps = 1600.0 / 60;

        /// <summary>缩放倍率 0.5–3.0，步长 0.25（50%–300%）。</summary>
        private double _zoomLevel = 1.0;

        private double Pps => BasePps * _zoomLevel;
        private double TrackWidth => TrackSeconds * Pps;

        /// <summary>画布列宽：时间轴宽度与视口宽取大者。短时间轴工程（如只有几秒的章节）也铺满整个视口。</summary>
        private double BoardTrackWidth => Math.Max(TrackWidth, TrackScroll.ViewportWidth - HeaderWidth);

        /// <summary>网格线 / 标尺绘制范围（秒）：随画布列宽延伸，时间轴之外的空白区同样有刻度。</summary>
        private double BoardSeconds => BoardTrackWidth / Pps;

        private static double Snap(double seconds) => Math.Round(seconds * 2, MidpointRounding.AwayFromZero) / 2;

        // 检查条：当前选中片段（点击片段选中）
        private TrackClip? _selectedClip;
        private TrackLane? _selectedLane;

        /// <summary>网格线独立层登记（层画布, 行高）：画布列宽变化后整体重绘。</summary>
        private readonly List<(Canvas Layer, double Height)> _gridLayers = new();
        private CursorCanvas? _rulerCanvas;

        // 轨道锁定：点击已有角色的轨道后，人物池只允许该人物；保存轨道头 / 整行引用以便局部刷新高亮
        private readonly Dictionary<TrackLane, Border> _laneHeads = new();
        private readonly Dictionary<TrackLane, Border> _laneCells = new();
        private long _laneDragEndTick;

        // 播放头
        private Rectangle? _playhead;
        private TextBlock? _playheadMarker;
        private CursorGrid? _playheadHit;
        private double _playheadTime = 2;
        /// <summary>播放头是否由用户手动定位（点标尺 / 拖红线）；朗读进度自动推进时清除。</summary>
        private bool _playheadUserMoved;
        private double _playheadGrabPointerX;
        private double _playheadGrabTime;
        private uint _playheadPointerId;
        private bool _playheadDragging;
        private double _playheadGrabOffset;
        private double _playheadScreenX;
        private double _playheadScrollX;
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _playheadScrollTimer;

        // 插入点竖线：点击空白处标记「插入时间段」的位置，独立于播放头，不随播放头移动
        private Line? _insertLine;
        private double _insertTime = 2;
        private bool _insertLineVisible;

        // 时间段选区：按住空白处向右拖出区间，右键可整段删除（与插入时间段互为逆操作）
        private Rectangle? _selectionRect;
        private double _selectionStart;
        private double _selectionEnd;
        private bool _selectionDragging;
        private uint _selectionPointerId;

        private double SelectionBegin => Math.Min(_selectionStart, _selectionEnd);
        private double SelectionEnd => Math.Max(_selectionStart, _selectionEnd);
        private bool HasSelection => Math.Abs(_selectionEnd - _selectionStart) >= MinSelectionSeconds;

        /// <summary>对话片段与当前选区是否有交集（哪怕只盖到一部分）。</summary>
        private bool IsClipTouchedBySelection(TrackClip clip) => HasSelection
            && clip.Start < SelectionEnd - 0.001
            && clip.Start + clip.Dur > SelectionBegin + 0.001;

        /// <summary>对话片段是否完整落在当前选区内（删除时会被移除）。</summary>
        private bool IsClipFullyInSelection(TrackClip clip) => HasSelection
            && clip.Start >= SelectionBegin - 0.001
            && clip.Start + clip.Dur <= SelectionEnd + 0.001;

        // 朗读高亮：TtsSegment 实例 → 片段与可视框
        private readonly Dictionary<TtsSegment, (TrackClip Clip, CursorGrid Box)> _ttsMap = new();
        private readonly Dictionary<TrackClip, CursorGrid> _clipBoxes = new();

        // 片段局部更新引用（检查条编辑台词 / 标签 / 类型时避免整表重绘）
        private readonly Dictionary<TrackClip, TextBlock> _clipTexts = new();
        private readonly Dictionary<TrackClip, TextBlock> _clipLabels = new();
        private readonly Dictionary<TrackClip, Border> _clipBadges = new();
        private readonly Dictionary<TrackClip, TextBlock> _clipBadgeGlyphs = new();
        private readonly Dictionary<TrackMark, double> _eventClipTops = new();
        private CursorGrid? _activeClipBox;

        private double _fixedRowsHeight;

        /// <summary>画布最小总高：固定行 + 事件轨道 + 空白抓手区。</summary>
        private double _boardMinHeight;
        private Canvas? _overlay;
        private Canvas? _links;
        private Canvas? _linkDraft;
        private Canvas? _dialogueChain;

        // 对话链曲线与播放特效
        private readonly List<ChainLink> _chainLinks = new();
        private Ellipse? _chainSpark;
        private Ellipse? _chainHalo;
        private Microsoft.UI.Dispatching.DispatcherQueueTimer? _chainFxTimer;
        private double _chainFxPhase;
        private TrackClip? _chainActiveClip;
        private double _chainRatio;
        /// <summary>重新起播时 TtsService.Play 会先 Stop 一次，抑制这次 Stopped 导致的特效中断。</summary>
        private bool _suppressNextStopFx;

        // 轨道头排序拖动中：整行以 RenderTransform 浮动，连线端点需同步加这个 Y 偏移
        private TrackLane? _floatingLane;
        private double _floatingLaneDy;

        private double LaneFloatOffset(TrackLane? lane) =>
            lane is not null && ReferenceEquals(lane, _floatingLane) ? _floatingLaneDy : 0;

        /// <summary>
        /// 一条首尾相连的对话曲线。保存底层 Figure / Segment / Arrow 引用，
        /// 拖动片段时只需原地改控制点即可让曲线跟随，无需重建画布或图元。
        /// </summary>
        private sealed class ChainLink
        {
            public Microsoft.UI.Xaml.Shapes.Path Dashed = null!;
            public Microsoft.UI.Xaml.Shapes.Path Glow = null!;
            public Polygon Arrow = null!;
            public TrackClip FromClip = null!;
            public Windows.Foundation.Point P0, P1, P2, P3;
        }

        // 画布空白处直接按住拖动即可平移（不再需要模式按钮）；Shift + 拖动仍为框选时间段
        private bool _panning;
        private uint _panPointerId;
        private double _panStartX;
        private double _panStartY;
        private double _panStartOffset;
        private double _panStartOffsetY;

        // 本章配音控制台 / 双波形泳道
        private Guid? _bgmSceneId;   // 当前同步的场景（单击场景带场景块设定）
        private List<(string Text, string Voice)> _voicePlan = new();

        // 波形图：高密度包络 / 已播放段裁剪 / 播放进度刷新
        private const int WaveBuckets = 420;
        private double[] _bgmWave = Array.Empty<double>();
        private readonly RectangleGeometry _bgmWaveClip = new();
        private readonly RectangleGeometry _dialogueWaveClip = new();
        private readonly Dictionary<TrackClip, string> _clipSpeaker = new();
        private readonly Dictionary<TrackClip, (Canvas Layer, double Width, string Voice)> _clipMiniWaves = new();
        private double _dialogueWaveDuration = 60;
        private double _bgmWaveDuration = 60;

        /// <summary>一根波形细柱：位置 / 宽度 / 归一化幅度 / 未播与已播画刷。</summary>
        private sealed record WaveBar(double X, double Width, double Amp, Brush Idle, Brush Played);

        // 事件线索手动牵线：拖拽源标注、指针、起点与当前悬停的对话片段
        private TrackMark? _linkSource;
        private uint _linkPointerId;
        private bool _linkMoved;
        private Windows.Foundation.Point _linkFrom;
        private Color _linkColor;
        private TrackClip? _linkHover;

        /// <summary>拖动 / 拉伸时的鼠标光标（WinUI 3 需通过 ProtectedCursor 设置）。</summary>
        internal static readonly InputCursor HandCursor =
            InputSystemCursor.Create(InputSystemCursorShape.Hand);
        internal static readonly InputCursor StretchCursor =
            InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);

        public TrackPage()
        {
            DiagLog.Log("TrackPage.ctor begin");
            InitializeComponent();
            DiagLog.Log("TrackPage.ctor after InitializeComponent");
            NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
            TrackScroll.SizeChanged += OnBoardSizeChanged;
            // 兜底拖放目标：若命中链路未落在某个单元格上，仍能由画布整体接收
            TrackGrid.Background = new SolidColorBrush(GColors.Transparent);
            TrackGrid.AllowDrop = true;
            TrackGrid.DragOver += OnBoardDragOver;
            TrackGrid.Drop += OnBoardDrop;
            InitBgmConsole();
            DiagLog.Log("TrackPage.ctor end");
        }

        private DateTimeOffset _lastBoardRebuild = DateTimeOffset.MinValue;

        private void OnBoardSizeChanged(object sender, SizeChangedEventArgs e)
        {
            DiagLog.Log($"OnBoardSizeChanged vp={TrackScroll.ViewportWidth:0}x{TrackScroll.ViewportHeight:0}");
            AdjustBoardHeight();
            // 防振荡：横向滚动条出现 / 消失会让视口宽度在相邻帧抖动，
            // AdjustBoardWidth 又会级联 BuildTrack 全量重建（长章节一次重建很重），250ms 内不重复
            if (DateTimeOffset.UtcNow - _lastBoardRebuild < TimeSpan.FromMilliseconds(250)) return;
            _lastBoardRebuild = DateTimeOffset.UtcNow;
            DiagLog.Log("OnBoardSizeChanged -> AdjustBoardWidth");
            AdjustBoardWidth();
        }

        private void AdjustBoardHeight()
        {
            if (TrackGrid.RowDefinitions.Count == 0) return;
            var viewport = TrackScroll.ViewportHeight;
            if (viewport <= 0) return;
            var target = Math.Max(_boardMinHeight, viewport);
            if (Math.Abs(TrackGrid.Height - target) < 4) return;
            TrackGrid.Height = target;
            if (_overlay is not null) _overlay.Height = target;
            if (_links is not null) _links.Height = target;
            if (_linkDraft is not null) _linkDraft.Height = target;
            if (_dialogueChain is not null) _dialogueChain.Height = target;
            if (_playhead is not null) _playhead.Height = target;
            if (_playheadHit is not null) _playheadHit.Height = target;
        }

        /// <summary>时间轴比视口窄时画布列也要铺满视口，避免右侧一大片空白（如只有几秒的章节）。</summary>
        private void AdjustBoardWidth()
        {
            if (TrackGrid.ColumnDefinitions.Count < 2 || TrackScroll.ViewportWidth <= 0) return;
            var target = HeaderWidth + BoardTrackWidth;
            if (Math.Abs(TrackGrid.Width - target) < 4) return;
            TrackGrid.Width = target;
            TrackGrid.ColumnDefinitions[1].Width = new GridLength(BoardTrackWidth);
            // 画布列变宽后整体重建，网格线 / 标尺 / 覆盖层随之铺满新宽度。
            // 只有短时间轴章节才会走到这里（长时间轴 target 恒等于原宽），重建开销可忽略。
            BuildTrack();
        }

        protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            DiagLog.Log("TrackPage.OnNavigatedTo begin");
            RefreshChapter();
            TtsService.Instance.SegmentStarted += OnTrackSegmentStarted;
            TtsService.Instance.Stopped += OnTrackTtsStopped;
            TtsService.Instance.ProgressChanged += OnTtsProgress;
            TtsService.Instance.PlaybackProgress += OnTtsPlaybackProgress;
            ViewModel.PropertyChanged += OnExportStateChanged;
            ApplyExportLock();
        }

        protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            TtsService.Instance.SegmentStarted -= OnTrackSegmentStarted;
            TtsService.Instance.Stopped -= OnTrackTtsStopped;
            TtsService.Instance.ProgressChanged -= OnTtsProgress;
            TtsService.Instance.PlaybackProgress -= OnTtsPlaybackProgress;
            TtsService.Instance.Stop();
            BgmService.Instance.Stop();
            _playheadScrollTimer?.Stop();
            _chainFxTimer?.Stop();
            _playheadDragging = false;
            ClearClipHighlight();
            ViewModel.PropertyChanged -= OnExportStateChanged;
            base.OnNavigatedFrom(e);
        }

        // ———— 后台语音导出：合并按钮 / 进度框 / 当前章节编辑锁 ————

        private ContentDialog? _exportDialog;

        private void OnExportStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.IsChapterExportLocked)) ApplyExportLock();
        }

        /// <summary>
        /// 合并后的导出按钮：当前章节有导出状态（进行中 / 结果）时点击调出进度框，
        /// 否则直接后台导出本章语音。
        /// </summary>
        private async void OnAudioExportBtnClick(object sender, RoutedEventArgs e)
        {
            if ((ViewModel.IsAudioExporting || ViewModel.HasAudioExportResult) && ViewModel.IsChapterInAudioExport)
            {
                await ShowAudioExportDialogAsync();
                return;
            }
            if (Services.UiShell.Main is { } main) _ = main.ExportChapterAudioAsync();
        }

        /// <summary>进度框：状态 / 进度条 / 取消导出（结束后变为再导出）；后台导出不因此中断。</summary>
        private async Task ShowAudioExportDialogAsync()
        {
            if (_exportDialog is not null) return;

            Binding Bind(string path) => new()
            {
                Source = ViewModel,
                Path = new PropertyPath(path),
                Mode = BindingMode.OneWay,
            };

            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            status.SetBinding(TextBlock.TextProperty, Bind(nameof(MainViewModel.AudioExportStatus)));

            var bar = new ProgressBar { Minimum = 0 };
            bar.SetBinding(ProgressBar.IsIndeterminateProperty, Bind(nameof(MainViewModel.AudioExportIndeterminate)));
            bar.SetBinding(ProgressBar.MaximumProperty, Bind(nameof(MainViewModel.AudioExportTotal)));
            bar.SetBinding(ProgressBar.ValueProperty, Bind(nameof(MainViewModel.AudioExportDone)));

            var actionButton = new Button { HorizontalAlignment = HorizontalAlignment.Center };
            actionButton.SetBinding(ContentControl.ContentProperty, Bind(nameof(MainViewModel.AudioExportActionText)));

            var dialog = new ContentDialog
            {
                Title = "语音导出进度",
                CloseButtonText = "关闭",
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new StackPanel
                {
                    Width = 400,
                    Spacing = 12,
                    Children = { status, bar, actionButton },
                },
            };
            actionButton.Click += (_, _) =>
            {
                if (ViewModel.IsAudioExporting)
                {
                    ViewModel.CancelAudioExport();
                    return;
                }
                dialog.Hide();
                if (Services.UiShell.Main is { } main) _ = main.ExportChapterAudioAsync();
            };
            dialog.Closed += (_, _) => _exportDialog = null;
            _exportDialog = dialog;
            await dialog.ShowAsync();
        }

        /// <summary>只锁定本次导出覆盖的章节：轨道画布不可点选 / 拖动，播放禁用；滚动条仍可查看。</summary>
        private void ApplyExportLock()
        {
            var locked = ViewModel.IsChapterExportLocked;
            TrackGrid.IsHitTestVisible = !locked;
            PlayBtn.IsEnabled = !locked;
            VoicePlayBtn.IsEnabled = !locked;
        }

        /// <summary>切换章节后由外部调用（当前页缓存时不会重新导航）。</summary>
        public void RefreshChapter()
        {
            // 不同章节的轨道人物不同，锁定状态不可跨章节沿用
            DiagLog.Log("RefreshChapter begin");
            ViewModel.ActiveLaneCharId = null;
            ViewModel.ActiveLaneName = "";
            var chapter = ViewModel.CurrentChapter;
            if (chapter is not null)
                EnsureSpareLane(ViewModel.EnsureChapterTrack(chapter));
            BuildTrack();
            RefreshBgmConsoleScenes();
        }

        private ChapterTrack Track
        {
            get
            {
                var chapter = ViewModel.CurrentChapter;
                if (chapter is null) throw new InvalidOperationException("当前没有章节");
                return ViewModel.EnsureChapterTrack(chapter);
            }
        }

        /// <summary>
        /// 人物泳道末尾常驻一条空白待绑定轨道，作为「新建轨道」入口（替代已移除的 ＋ 按钮）。
        /// 拖入人物后该轨被绑定成真实人物轨，下一次构建时自动补上一条新的空轨道；
        /// 旧数据里可能重复保存的空轨道会收敛为一条，避免每次加载累积。
        /// </summary>
        private static ChapterTrack EnsureSpareLane(ChapterTrack track)
        {
            var spares = track.Lanes
                .Where(l => l.Unbound && l.Clips.Count == 0)
                .ToList();
            var spare = spares.FirstOrDefault();
            if (spare is null)
            {
                track.Lanes.Add(new TrackLane
                {
                    CharId = Guid.Empty,
                    Name = "空轨道",
                    Color = "#8A94A6",
                    Unbound = true,
                });
                return track;
            }

            foreach (var extra in spares.Skip(1)) track.Lanes.Remove(extra);
            // 固定排在人物泳道末尾（事件轨道正上方）
            var index = track.Lanes.IndexOf(spare);
            if (index != track.Lanes.Count - 1)
            {
                track.Lanes.RemoveAt(index);
                track.Lanes.Add(spare);
            }
            return track;
        }

        private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

        private static Color AccentColor
        {
            get
            {
                try { return ((SolidColorBrush)Res("WenshuAccentBrush")).Color; }
                catch { return Color.FromArgb(255, 0, 122, 255); }
            }
        }

        private static string Clock(double seconds)
        {
            var m = (int)(seconds / 60);
            var s = (int)(seconds % 60);
            return $"{m:00}:{s:00}";
        }

        // ———————————————————— 构建轨道 ————————————————————

        private void BuildTrack()
        {
            TrackGrid.Children.Clear();
            TrackGrid.ColumnDefinitions.Clear();
            TrackGrid.RowDefinitions.Clear();
            _ttsMap.Clear();
            _clipBoxes.Clear();
            _clipTexts.Clear();
            _clipLabels.Clear();
            _clipBadges.Clear();
            _clipBadgeGlyphs.Clear();
            _clipMiniWaves.Clear();
            _eventClipTops.Clear();
            _overlay = null;
            _links = null;
            _linkDraft = null;
            _dialogueChain = null;
            _chainLinks.Clear();
            _chainSpark = null;
            _chainHalo = null;
            _floatingLane = null;
            _floatingLaneDy = 0;
            StopChainFx();
            _linkSource = null;
            _linkHover = null;
            _playhead = null;
            _playheadMarker = null;
            _playheadHit = null;
            _playheadDragging = false;
            _panning = false;
            _laneHeads.Clear();
            _laneCells.Clear();
            _gridLayers.Clear();
            _rulerCanvas = null;

            var chapter = ViewModel.CurrentChapter;
            if (chapter is null)
            {
                UpdatePlayButton();
                return;
            }
            var track = Track;
            DiagLog.Log($"BuildTrack begin \"{chapter.Title}\" lanes={track.Lanes.Count} clips={track.Lanes.Sum(l => l.Clips.Count)} seconds={track.TrackSeconds:0.#}");
            // 每次重建都按时间顺序跨泳道串行：任意两段对话不重叠，虚线链与配音顺序都取自这条链
            // 幂等；编辑入口已各自标记「未保存」，此处不改变保存状态
            TrackLayoutService.SerializeChapter(track);
            // 每次重建都保证末尾有一条预留空轨道：拖入人物绑定后会自动补上下一条
            EnsureSpareLane(track);

            var validEvents = track.Events
                .Where(m => ViewModel.TimelineEvents.Any(e => e.Id == m.RefId)).ToList();
            var validScenes = track.Scenes
                .Where(m => ViewModel.Scenes.Any(s => s.Id == m.RefId)).ToList();

            TrackGrid.Width = HeaderWidth + BoardTrackWidth;
            TrackGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(HeaderWidth) });
            TrackGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BoardTrackWidth) });

            var rows = new List<double> { RulerHeight, SceneLaneHeight };
            rows.AddRange(Enumerable.Repeat(LaneHeight, track.Lanes.Count));
            foreach (var h in rows)
            {
                TrackGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(h) });
            }
            _fixedRowsHeight = rows.Sum();
            var eventTrackHeight = EventTrackHeightFor(validEvents);
            // 内容区底 = 标尺 + 场景带 + 人物泳道 + 事件轨道；其下整行是空白抓手区
            var bodyHeight = _fixedRowsHeight + eventTrackHeight;
            // 事件轨道固定高度；其下独立一条弹性「空白抓手区」，两者明确分割
            TrackGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(eventTrackHeight) });
            TrackGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _boardMinHeight = _fixedRowsHeight + eventTrackHeight + PanAreaMinHeight;
            TrackGrid.Height = Math.Max(_boardMinHeight, TrackScroll.ViewportHeight);

            var row = 0;

            // 1 · 标尺 + 左上「轨道」角
            AddHeaderCell(row, new TextBlock
            {
                Text = "轨道",
                FontSize = 10.5,
                Foreground = Res("WenshuInkTertiaryBrush"),
                Margin = new Thickness(11, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            BuildRuler(row);
            row++;

            // 2 · 场景带
            AddHeaderCell(row, BuildSceneHead(track),
                Res("WenshuAccentSoftBrush"), new Thickness(0, 0, 1, 1), Res("WenshuAccentBrush"));
            BuildSceneLane(row, validScenes);
            row++;

            // 3 · 人物泳道
            foreach (var lane in track.Lanes)
            {
                DiagLog.Log($"BuildTrack lane \"{lane.Name}\" clips={lane.Clips.Count}");
                // 透明命中层铺满轨道头：ProtectedCursor 只能设在派生容器上，
                // 用 CursorGrid 让整块轨道头悬停即显示手型，并承接拖拽排序
                var host = new CursorGrid
                {
                    Background = new SolidColorBrush(GColors.Transparent),
                    Child = BuildCharLaneHeader(lane),
                };
                var head = AddHeaderCell(row, host);
                _laneHeads[lane] = head;
                BuildLaneCanvas(row, lane);
                // 画布单元格已入 Grid，此时才能把整行（头 + 画布）一起纳入浮动集合
                if (!lane.Unbound) AttachLaneHeadDrag(host, lane, row);
                row++;
            }

            // 4 · 事件轨道（固定高度，事件标注平铺其中）
            AddHeaderCell(row, BuildEventTrackHead(validEvents.Count),
                Res("WenshuAccentSoftBrush"), new Thickness(0, 1, 1, 1), Res("WenshuAccentBrush"));
            BuildEventTrackLane(row, validEvents, eventTrackHeight);
            row++;

            // 5 · 空白抓手区：与事件轨道明确分割，仅此区域鼠标呈手型、按住可拖动画布
            BuildPanArea(row);
            row++;

            // 场景分割线 + 播放头（覆盖画布列）
            BuildOverlay(rows.Count + 2, TrackGrid.Height, validScenes);
            // 事件 → 人物片段的虚线关联
            BuildEventLinks(validEvents, track.Lanes);
            // 对话链曲线（上层，播放时带流光特效；不拦截点击）
            BuildDialogueChain(rows.Count + 2);
            ClipOverlayLayersToBody(bodyHeight);   // 空白抓手区不留任何线 / 命中层
            DiagLog.Log("BuildTrack overlay/chain/links done");

            AdjustBoardHeight();
            ApplySelectionVisual();
            ApplyLaneLockVisual();
            UpdatePlayButton();
            // 播放过程中若画布被重建，恢复特效计时器（片段开始事件会重新定位流光）
            if (TtsService.Instance.IsActive) StartChainFx();
            // 轨道数据变化后重建人物对话波形（片段增删 / 台词编辑 / 拖动后保持同步）
            RefreshDialogueWave();
            DiagLog.Log("BuildTrack dialogue-wave done");
            RefreshBgmWave();   // 场景标注起止变化后重绘时间轴上的 BGM 波形
            DiagLog.Log("BuildTrack voice-prepare done");
            PrepareChapterVoice();   // 台词 / 音色变化后后台重新预制本章配音
            // 人物泳道是「本章出场人物」的权威来源：增删 / 重排轨道后同步右栏卡片
            ViewModel.SyncChapterCharactersFromTrack();
            DiagLog.Log("BuildTrack end");
        }

        private Border AddHeaderCell(
            int row,
            UIElement content,
            Brush? background = null,
            Thickness? borderThickness = null,
            Brush? borderBrush = null)
        {
            var border = new Border
            {
                Background = background ?? Res("WenshuPaneBrush"),
                BorderBrush = borderBrush ?? Res("WenshuStrokeBrush"),
                BorderThickness = borderThickness ?? new Thickness(0, 0, 1, 1),
                Child = content,
            };
            Grid.SetRow(border, row);
            Grid.SetColumn(border, 0);
            TrackGrid.Children.Add(border);
            return border;
        }

        private void AddRightCell(int row, FrameworkElement content)
        {
            Grid.SetRow(content, row);
            Grid.SetColumn(content, 1);
            // null 背景的元素不参与命中测试，会导致 AllowDrop 完全失效
            switch (content)
            {
                case Border b when b.Background is null:
                    b.Background = new SolidColorBrush(GColors.Transparent);
                    break;
                case Panel p when p.Background is null:
                    p.Background = new SolidColorBrush(GColors.Transparent);
                    break;
                case Control c when c.Background is null:
                    c.Background = new SolidColorBrush(GColors.Transparent);
                    break;
            }
            // 画布列每一个单元格都接收右栏人物池的拖入，避免必须精准落在窄泳道上
            content.AllowDrop = true;
            content.DragOver += OnBoardDragOver;
            content.Drop += OnBoardDrop;
            TrackGrid.Children.Add(content);
        }

        private void OnBoardDragOver(object sender, DragEventArgs args)
        {
            if (args.Handled) return;
            if (ViewModel.CurrentChapter is null)
            {
                args.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
                args.Handled = true;
                return;
            }
            args.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            if (args.DragUIOverride is not null)
            {
                args.DragUIOverride.Caption = "放入轨道，生成对话片段";
            }
            args.Handled = true;
        }

        private async void OnBoardDrop(object sender, DragEventArgs args)
        {
            if (args.Handled) return;
            args.Handled = true;
            if (ViewModel.CurrentChapter is null)
            {
                ViewModel.TtsStatus = "请先在左侧选择或新建一个章节";
                return;
            }
            var deferral = args.GetDeferral();
            try
            {
                string? idText = null;
                var view = args.DataView;
                // 标准文本格式最可靠；自定义 Properties 在部分拖放链路上不会传递
                if (view.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
                {
                    idText = await view.GetTextAsync();
                }
                if (string.IsNullOrWhiteSpace(idText)
                    && view.Properties.TryGetValue("charId", out var obj))
                {
                    idText = obj as string ?? obj?.ToString();
                }
                if (idText is null || !Guid.TryParse(idText.Trim(), out var charId))
                {
                    ViewModel.TtsStatus = "拖入失败：未识别到人物";
                    return;
                }

                var character = charId == Guid.Empty
                    ? null
                    : ViewModel.Characters.FirstOrDefault(c => c.Id == charId);
                if (charId != Guid.Empty && character is null)
                {
                    ViewModel.TtsStatus = "拖入失败：人物池中找不到该人物";
                    return;
                }

                // 落点相对整个画布计算，X 减去轨道头列宽即为时间轴坐标
                var position = args.GetPosition(TrackGrid);
                var start = Math.Min(
                    Math.Clamp(Snap((position.X - HeaderWidth) / Pps), 0, TrackSeconds),
                    TrackSeconds - DefaultClipDur);

                // 落在哪条人物泳道就用哪条；空白轨道在此绑定人物（旁白同理）
                TrackLane? hitLane = null;
                var bandTop = RulerHeight + SceneLaneHeight;
                var bandBottom = bandTop + Track.Lanes.Count * LaneHeight;
                if (position.Y >= bandTop && position.Y < bandBottom)
                {
                    var index = (int)((position.Y - bandTop) / LaneHeight);
                    if (index >= 0 && index < Track.Lanes.Count) hitLane = Track.Lanes[index];
                }

                // 一条轨道只放同一人物；拖到别人的轨道不再直接拒绝，
                // 而是自动改投到该人物自己的轨道（已有则复用，否则占用预留空轨道 / 新建一条）。
                // 这样「拖入」始终成功，也不会把不同人物混进同一条轨道。
                var mismatched = hitLane is not null && !hitLane.Unbound && hitLane.CharId != charId;
                TrackLane target;
                if (!mismatched && hitLane is not null)
                {
                    if (hitLane.Unbound) BindLane(hitLane, character);
                    target = hitLane;
                }
                else
                {
                    target = Track.Lanes.FirstOrDefault(l => !l.Unbound && l.CharId == charId)!;
                    if (target is null)
                    {
                        var spare = Track.Lanes.FirstOrDefault(l => l.Unbound);
                        if (spare is not null)
                        {
                            BindLane(spare, character);
                            target = spare;
                        }
                        else
                        {
                            target = charId == Guid.Empty
                                ? CreateNarrationLane()
                                : CreateCharacterLane(character!);
                        }
                    }
                }

                target.Clips.Add(new TrackClip
                {
                    Start = start,
                    Dur = DefaultClipDur,
                    Type = charId == Guid.Empty ? "旁白" : "对话",
                    Label = charId == Guid.Empty ? "旁白" : "对话",
                });
                ViewModel.SaveStatus = "未保存";
                var rerouted = mismatched && hitLane is not null
                    ? $" · 「{hitLane.Name}」轨道只放同一人物，已自动改投"
                    : "";
                ViewModel.TtsStatus = $"已把片段加入「{target.Name}」· {Clock(start)}{rerouted}";

                // 拖放事件派发期间不销毁目标元素树，下一轮 UI 调度再重建画布
                if (App.DispatcherQueue is not null)
                {
                    App.DispatcherQueue.TryEnqueue(
                        Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, BuildTrack);
                }
                else
                {
                    BuildTrack();
                }
            }
            finally
            {
                deferral.Complete();
            }
        }

        private TrackLane CreateNarrationLane()
        {
            var lane = new TrackLane { CharId = Guid.Empty, Name = "旁白", Color = "#5A6B7D" };
            Track.Lanes.Insert(0, lane);
            return lane;
        }

        private TrackLane CreateCharacterLane(Character character)
        {
            var lane = new TrackLane
            {
                CharId = character.Id,
                Name = character.Name,
                Color = character.Color,
            };
            Track.Lanes.Add(lane);
            return lane;
        }

        private static void BindLane(TrackLane lane, Character? character)
        {
            lane.Unbound = false;
            if (character is null)
            {
                lane.CharId = Guid.Empty;
                lane.Name = "旁白";
                lane.Color = "#5A6B7D";
            }
            else
            {
                lane.CharId = character.Id;
                lane.Name = character.Name;
                lane.Color = character.Color;
            }
        }

        /// <summary>时间网格线（每 5 秒一条，贯穿行高）。画在宿主内的独立层上，画布变宽后可整体重绘。</summary>
        private void AddGridLines(Canvas host, double height)
        {
            var layer = new Canvas { IsHitTestVisible = false };
            host.Children.Add(layer);
            _gridLayers.Add((layer, height));
            PaintGridLines(layer, height);
        }

        private void PaintGridLines(Canvas layer, double height)
        {
            layer.Children.Clear();
            if (height <= 0) return;
            // 长章节画布可达数万像素（每 5 秒一条线就是数百条），逐条 Line 会产生数千个 UI 元素；
            // 全部竖线合并进一个 Path，一条泳道的网格只剩 1 个元素
            var geometry = new PathGeometry { FillRule = FillRule.Nonzero };
            for (var s = 0; s <= BoardSeconds; s += 5)
                AddBarFigure(geometry, s * Pps, 1, height / 2, height / 2);
            layer.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = geometry,
                Fill = Res("WenshuStrokeBrush"),
                Opacity = 0.65,
                IsHitTestVisible = false,
            });
        }

        // ———— 标尺 ————

        private void BuildRuler(int row)
        {
            var canvas = new CursorCanvas
            {
                Width = BoardTrackWidth,
                Height = RulerHeight,
                Background = Res("WenshuPaneBrush"),
                PointerCursor = HandCursor,
            };
            _rulerCanvas = canvas;
            PaintRuler();
            // 点击 / 拖动标尺定位播放头
            canvas.PointerPressed += OnRulerPressed;
            canvas.PointerMoved += OnRulerMoved;
            canvas.PointerReleased += OnRulerReleased;
            canvas.PointerCanceled += OnRulerReleased;
            AddRightCell(row, canvas);
        }

        /// <summary>标尺刻度与时间标签，画满整个画布列宽。刻度竖线合并进 Path，只留时间标签为独立元素。</summary>
        private void PaintRuler()
        {
            if (_rulerCanvas is null) return;
            _rulerCanvas.Children.Clear();
            var major = new PathGeometry { FillRule = FillRule.Nonzero };
            var minor = new PathGeometry { FillRule = FillRule.Nonzero };
            var labels = new List<(double X, string Text)>();
            for (var s = 0; s <= BoardSeconds; s += 5)
            {
                var x = s * Pps;
                if (s % 10 == 0)
                {
                    AddBarFigure(major, x, 1, RulerHeight / 2, RulerHeight / 2);
                    labels.Add((x + 4, Clock(s)));
                }
                else
                {
                    AddBarFigure(minor, x, 1, 4, RulerHeight - 4);
                }
            }
            _rulerCanvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = major,
                Fill = Res("WenshuStrokeStrongBrush"),
                IsHitTestVisible = false,
            });
            _rulerCanvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = minor,
                Fill = Res("WenshuStrokeBrush"),
                IsHitTestVisible = false,
            });
            foreach (var (x, text) in labels)
            {
                var label = new TextBlock
                {
                    Text = text,
                    FontSize = 10,
                    Foreground = Res("WenshuInkTertiaryBrush"),
                };
                Canvas.SetLeft(label, x);
                Canvas.SetTop(label, 7);
                _rulerCanvas.Children.Add(label);
            }
        }

        private void OnRulerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not Canvas canvas) return;
            var point = e.GetCurrentPoint(canvas);
            if (!point.Properties.IsLeftButtonPressed) return; // 右键交给画布右键菜单，不移动播放头
            _playheadTime = ClampTime(point.Position.X / Pps);
            _playheadUserMoved = true;
            UpdatePlayhead();
            canvas.CapturePointer(e.Pointer);
        }

        private void OnRulerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not Canvas canvas) return;
            var point = e.GetCurrentPoint(canvas);
            if (!point.Properties.IsLeftButtonPressed) return;
            // 拖动过程连续跟手，松手时才吸附到 0.5 秒刻度
            _playheadTime = Math.Clamp(point.Position.X / Pps, 0, TrackSeconds);
            _playheadUserMoved = true;
            UpdatePlayhead();
        }

        private void OnRulerReleased(object sender, PointerRoutedEventArgs e)
        {
            _playheadTime = ClampTime(_playheadTime);
            _playheadUserMoved = true;
            UpdatePlayhead();
            ReleasePointer(sender, e);
        }

        private double ClampTime(double seconds) => Math.Clamp(Snap(seconds), 0, TrackSeconds);

        private void UpdatePlayhead()
        {
            var x = _playheadTime * Pps;
            if (_playhead is not null) Canvas.SetLeft(_playhead, x);
            if (_playheadMarker is not null) Canvas.SetLeft(_playheadMarker, x - 5);
            if (_playheadHit is not null) ((TranslateTransform)_playheadHit.RenderTransform).X = x - 7;
            UpdateDialogueWaveProgress();   // 朗读 / 拖动播放头时同步人物对话波形
            UpdateBgmWaveProgress();   // BGM 波形与对白共用同一个播放头
        }

        /// <summary>刷新插入点竖线的位置与可见性（独立于播放头，点击空白处才显示）。</summary>
        private void UpdateInsertLine()
        {
            if (_insertLine is null) return;
            Canvas.SetLeft(_insertLine, _insertTime * Pps);
            _insertLine.Visibility = _insertLineVisible ? Visibility.Visible : Visibility.Collapsed;
        }

        // ———— 时间段选区：按住空白处拖出区间，右键整段删除 ————

        /// <summary>刷新选区色带的位置与可见性。</summary>
        private void UpdateSelectionRect()
        {
            if (_selectionRect is not null)
            {
                if (SelectionEnd - SelectionBegin < 0.25)
                {
                    _selectionRect.Visibility = Visibility.Collapsed;
                }
                else
                {
                    Canvas.SetLeft(_selectionRect, SelectionBegin * Pps);
                    _selectionRect.Width = Math.Max(2, (SelectionEnd - SelectionBegin) * Pps);
                    _selectionRect.Visibility = Visibility.Visible;
                }
            }
            // 拖动 / 清除 / 重建时同步刷新对话的选中描边
            ApplySelectionVisual();
        }

        /// <summary>清除时间段选区（保留插入点竖线）。</summary>
        private void ClearSelection()
        {
            _selectionStart = 0;
            _selectionEnd = 0;
            UpdateSelectionRect();
        }

        /// <summary>按下位置是否在片段 / 场景块 / 事件块等内容元素上（它们自带拖拽，选区不接管）。</summary>
        private static bool IsTrackContent(DependencyObject? source)
        {
            while (source is not null)
            {
                if (source is FrameworkElement { Tag: string tag } && tag == TrackContentTag) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        private void OnTrackGridPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            if (IsTrackContent(e.OriginalSource as DependencyObject)) return;
            var point = e.GetCurrentPoint(TrackGrid);
            if (!point.Properties.IsLeftButtonPressed) return;
            var pos = point.Position;
            // 轨道头列与标尺不参与：标尺按下仍是播放头定位
            if (pos.X < HeaderWidth || pos.Y < RulerHeight) return;

            _selectionStart = _selectionEnd = Snap(Math.Max(0, (pos.X - HeaderWidth) / Pps));
            _selectionDragging = true;
            _selectionPointerId = e.Pointer.PointerId;
            _insertTime = _selectionStart;
            _insertLineVisible = true;
            UpdateInsertLine();
            UpdateSelectionRect();
            TrackGrid.CapturePointer(e.Pointer);
        }

        private void OnTrackGridPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_selectionDragging || e.Pointer.PointerId != _selectionPointerId) return;
            var pos = e.GetCurrentPoint(TrackGrid).Position;
            _selectionEnd = Math.Clamp((pos.X - HeaderWidth) / Pps, 0, TrackSeconds);
            UpdateSelectionRect();
        }

        private void OnTrackGridPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_selectionDragging || e.Pointer.PointerId != _selectionPointerId) return;
            _selectionDragging = false;
            if (TrackGrid.PointerCaptures.Any(p => p.PointerId == e.Pointer.PointerId))
                TrackGrid.ReleasePointerCapture(e.Pointer);
            var begin = Snap(SelectionBegin);
            var end = Snap(SelectionEnd);
            if (end - begin < MinSelectionSeconds)
            {
                ClearSelection(); // 拖动太短视为单击：只保留插入点竖线
                return;
            }
            _selectionStart = begin;
            _selectionEnd = end;
            UpdateSelectionRect();
            ViewModel.TtsStatus = $"已选中时间段 {Clock(begin)} – {Clock(end)} · 右键可删除";
        }

        private static void ReleasePointer(object sender, PointerRoutedEventArgs e)
        {
            if (sender is FrameworkElement fe) fe.ReleasePointerCapture(e.Pointer);
        }

        private void OnPlayheadPressed(object sender, PointerRoutedEventArgs e)
        {
            if (_playheadHit is null || _playheadDragging) return;
            var point = e.GetCurrentPoint(null); // 窗口坐标：命中层会跟着播放头移动，不能用相对它的坐标
            if (!point.Properties.IsLeftButtonPressed) return;
            // 记录抓取偏移，避免按下瞬间播放头跳变
            _playheadGrabPointerX = point.Position.X;
            _playheadGrabTime = _playheadTime;
            _playheadGrabOffset = TrackScroll.HorizontalOffset;
            _playheadScreenX = point.Position.X;
            _playheadScrollX = e.GetCurrentPoint(TrackScroll).Position.X;
            _playheadPointerId = e.Pointer.PointerId;
            _playheadDragging = true;
            if (_playheadScrollTimer is null)
            {
                _playheadScrollTimer = App.DispatcherQueue?.CreateTimer();
                if (_playheadScrollTimer is not null)
                {
                    _playheadScrollTimer.Interval = TimeSpan.FromMilliseconds(30);
                    _playheadScrollTimer.Tick += OnPlayheadScrollTick;
                }
            }
            _playheadScrollTimer?.Start();
            _playheadHit.CapturePointer(e.Pointer);
            e.Handled = true;
        }

        private void OnPlayheadMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_playheadDragging || e.Pointer.PointerId != _playheadPointerId) return;
            var point = e.GetCurrentPoint(null);
            if (!point.Properties.IsLeftButtonPressed) return;
            _playheadScreenX = point.Position.X;
            _playheadScrollX = e.GetCurrentPoint(TrackScroll).Position.X;
            UpdatePlayheadFromDrag();
            e.Handled = true;
        }

        /// <summary>播放头时间 = 抓取时刻 + 指针位移 / PPS + 拖动期间轨道滚动量 / PPS。</summary>
        private void UpdatePlayheadFromDrag()
        {
            var dx = (_playheadScreenX - _playheadGrabPointerX)
                     + (TrackScroll.HorizontalOffset - _playheadGrabOffset);
            // 拖动过程不吸附，保证播放头实时跟随鼠标；松手时再对齐刻度
            _playheadTime = Math.Clamp(_playheadGrabTime + dx / Pps, 0, TrackSeconds);
            _playheadUserMoved = true;
            UpdatePlayhead();
        }

        /// <summary>拖到视口左右边缘时持续滚动轨道（指针停在边缘也继续滚）。</summary>
        private void OnPlayheadScrollTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
        {
            if (!_playheadDragging) { sender.Stop(); return; }
            const double edge = 48;
            var x = _playheadScrollX;
            var viewport = TrackScroll.ViewportWidth;
            double speed = 0;
            if (x < edge) speed = -(edge - x) * 0.4;
            else if (x > viewport - edge) speed = (x - (viewport - edge)) * 0.4;
            if (Math.Abs(speed) < 0.5) return;

            var max = Math.Max(0, TrackScroll.ExtentWidth - TrackScroll.ViewportWidth);
            var target = Math.Clamp(TrackScroll.HorizontalOffset + speed, 0, max);
            if (Math.Abs(target - TrackScroll.HorizontalOffset) < 0.5) return;
            TrackScroll.ChangeView(target, TrackScroll.VerticalOffset, TrackScroll.ZoomFactor, true);
            UpdatePlayheadFromDrag();
        }

        private void OnPlayheadReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_playheadDragging || e.Pointer.PointerId != _playheadPointerId) return;
            _playheadDragging = false;
            _playheadScrollTimer?.Stop();
            _playheadTime = ClampTime(_playheadTime); // 松手吸附到 0.5 秒刻度
            _playheadUserMoved = true;
            UpdatePlayhead();
            ReleasePointer(sender, e);
            e.Handled = true;
        }

        // ———— 场景带 ————

        private StackPanel BuildSceneHead(ChapterTrack track)
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(11, 0, 6, 0),
            };
            panel.Children.Add(new TextBlock
            {
                Text = "🏞",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var name = new TextBlock
            {
                Text = "场景",
                FontSize = 10.5,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = Res("WenshuAccentBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(name, $"本章共 {track.Scenes.Count} 个场景标注");
            panel.Children.Add(name);
            var add = BuildMiniAddButton("添加本章场景到时间轴");
            var flyout = BuildSceneFlyout();
            add.Click += (_, _) => flyout.ShowAt(add);
            panel.Children.Add(add);
            return panel;
        }

        private static Button BuildMiniAddButton(string tooltip, string content = "＋")
        {
            var button = new Button
            {
                Content = content,
                FontSize = 11,
                Padding = new Thickness(4, 0, 4, 1),
                MinHeight = 0,
                MinWidth = 0,
                Background = new SolidColorBrush(GColors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(5),
                Foreground = Res("WenshuAccentBrush"),
            };
            ToolTipService.SetToolTip(button, tooltip);
            return button;
        }

        private void BuildSceneLane(int row, List<TrackMark> marks)
        {
            var canvas = new Canvas { Width = BoardTrackWidth, Height = SceneLaneHeight };
            AddGridLines(canvas, SceneLaneHeight);

            if (marks.Count == 0)
            {
                var empty = new TextBlock
                {
                    Text = "本章暂无场景 · 右键此处可直接添加（自动收入场景池）",
                    FontSize = 10.5,
                    Foreground = Res("WenshuInkTertiaryBrush"),
                };
                Canvas.SetLeft(empty, 12);
                Canvas.SetTop(empty, 14);
                canvas.Children.Add(empty);
            }

            foreach (var mark in marks)
            {
                var scene = ViewModel.Scenes.FirstOrDefault(s => s.Id == mark.RefId);
                if (scene is null) continue;
                var color = HexColor(scene.Color);
                var bgm = BgmCatalog.Find(scene.BgmId);
                var playing = BgmService.Instance.IsPlaying && BgmService.Instance.CurrentName == scene.Name;

                var box = new CursorGrid
                {
                    Width = Math.Max(50, mark.Dur * Pps),
                    Height = 34,
                    CornerRadius = new CornerRadius(9),
                    BorderBrush = new SolidColorBrush(color),
                    BorderThickness = new Thickness(1.5),
                    Background = new SolidColorBrush(Color.FromArgb(38, color.R, color.G, color.B)),
                    Padding = new Thickness(9, 0, 2, 0),
                    PointerCursor = HandCursor,
                    Tag = TrackContentTag,
                };
                ToolTipService.SetToolTip(box, $"{scene.Name} · 单击同步 BGM 控制台 · 拖动调整 · 右缘 ⇔ 拉长 · 双击编辑场景");

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 右缘拉伸把手

                var emoji = new TextBlock
                {
                    Text = scene.Emoji.Length > 0 ? scene.Emoji : "🏞",
                    FontSize = 17,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                };
                Grid.SetColumn(emoji, 0);
                grid.Children.Add(emoji);

                var name = new TextBlock
                {
                    Text = scene.Name,
                    FontSize = 11.5,
                    FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    Foreground = new SolidColorBrush(color),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(name, 1);
                grid.Children.Add(name);

                // BGM 胶囊：播放 / 停止该场景 BGM（独立按钮，不触发场景块拖动）
                var play = new Button
                {
                    Content = (playing ? "⏹" : "▶") + (bgm is null ? "" : " " + bgm.Emoji),
                    FontSize = 10,
                    Padding = new Thickness(6, 1, 6, 2),
                    MinHeight = 0,
                    MinWidth = 0,
                    Margin = new Thickness(6, 0, 0, 0),
                    Background = Res("WenshuCardBrush"),
                    BorderBrush = Res("WenshuStrokeBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Foreground = Res("WenshuAccentBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                ToolTipService.SetToolTip(play, "播放 / 停止该场景 BGM");
                play.Click += (_, _) =>
                {
                    BgmService.Instance.Toggle(scene);
                    BuildTrack();
                };
                Grid.SetColumn(play, 2);
                grid.Children.Add(play);

                // 右缘拉伸把手：与对话 / 事件片段一致，按住左右拖动改变场景时长
                var grip = new CursorGrid
                {
                    Width = 16,
                    CornerRadius = new CornerRadius(0, 9, 9, 0),
                    Background = new SolidColorBrush(Color.FromArgb(28, color.R, color.G, color.B)),
                    PointerCursor = StretchCursor,
                    Child = new TextBlock
                    {
                        Text = "⋮",
                        FontSize = 11,
                        Foreground = new SolidColorBrush(color),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                ToolTipService.SetToolTip(grip, "按住左右拖动：横向拉长 / 缩短场景时长");
                Grid.SetColumn(grip, 3);
                grid.Children.Add(grip);

                box.Child = grid;
                Canvas.SetLeft(box, mark.Start * Pps);
                Canvas.SetTop(box, 5);
                TrackDragHelpers.AttachDrag(box, () => mark, () => Pps, TrackSeconds,
                    () => { ViewModel.SaveStatus = "未保存"; RefreshTrackCurves(); }, () => BuildTrack());

                // 右缘拉伸改时长：Pointer 驱动，按抓取点增量计算，避免按下瞬间跳变
                double resizeGrabX = 0;
                double resizeOriginDur = 0;
                uint resizePointer = 0;
                bool resizing = false;
                bool resizeMoved = false;

                grip.PointerPressed += (_, e) =>
                {
                    if (resizing) return;
                    if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
                    resizeGrabX = e.GetCurrentPoint(null).Position.X;
                    resizeOriginDur = mark.Dur;
                    resizePointer = e.Pointer.PointerId;
                    resizing = true;
                    resizeMoved = false;
                    grip.CapturePointer(e.Pointer);
                    e.Handled = true;   // 不冒泡到场景块本体，避免同时触发左右拖动
                };
                grip.PointerMoved += (_, e) =>
                {
                    if (!resizing || e.Pointer.PointerId != resizePointer) return;
                    var dx = e.GetCurrentPoint(null).Position.X - resizeGrabX;
                    if (!resizeMoved && Math.Abs(dx) < 3) return;
                    resizeMoved = true;
                    var dur = Math.Clamp(resizeOriginDur + dx / Pps, 0.5, TrackSeconds - mark.Start);
                    if (Math.Abs(dur - mark.Dur) < 0.001) return;
                    mark.Dur = dur;
                    box.Width = Math.Max(50, mark.Dur * Pps);
                    ViewModel.SaveStatus = "未保存";
                    RefreshTrackCurves();
                    e.Handled = true;
                };
                void FinishResize(PointerRoutedEventArgs e)
                {
                    if (!resizing || e.Pointer.PointerId != resizePointer) return;
                    resizing = false;
                    if (grip.PointerCaptures.Any(p => p.PointerId == e.Pointer.PointerId))
                        grip.ReleasePointerCapture(e.Pointer);
                    if (resizeMoved)
                    {
                        mark.Dur = Math.Clamp(Snap(mark.Dur), 0.5, TrackSeconds - mark.Start);
                        BuildTrack();
                    }
                    resizeMoved = false;
                }
                grip.PointerReleased += (_, e) => FinishResize(e);
                grip.PointerCanceled += (_, e) => FinishResize(e);
                box.Tapped += (_, e) =>
                {
                    if (IsInsideButton(e.OriginalSource as DependencyObject)) return; // BGM 胶囊按钮自行处理
                    SelectBgmScene(scene);
                };
                box.DoubleTapped += (_, _) => ViewModel.EditSceneCommand.Execute(scene);
                // 右键菜单（原型 9.5）：直接添加 / 场景设计 / 关联 / BGM
                box.RightTapped += (sender, e) =>
                {
                    if (sender is not FrameworkElement fe) return;
                    var at = ClampTime(mark.Start + e.GetPosition(fe).X / Pps);
                    var items = new List<CtxItem>
                    {
                        new("⚡ 直接添加场景", () => QuickAddSceneAt(at), "收入场景池"),
                        CtxItem.Line(),
                    };
                    items.AddRange(ContextMenuService.SceneItems(scene));
                    ContextMenuService.Show(fe, e.GetPosition(fe), scene.Name, items.ToArray());
                    e.Handled = true;
                };
                canvas.Children.Add(box);
            }

            var cell = new Border
            {
                Width = BoardTrackWidth,
                Height = SceneLaneHeight,
                Background = Res("WenshuAccentSoftBrush"),
                BorderBrush = Res("WenshuAccentBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = canvas,
            };
            // 右键场景带：新建场景 / 从场景池添加（原型 9.5 的空白区补充）
            cell.RightTapped += (sender, e) =>
            {
                if (sender is not FrameworkElement fe) return;
                var at = ClampTime(e.GetPosition(fe).X / Pps);
                ShowSceneLaneMenu(fe, e.GetPosition(fe), at);
                e.Handled = true;
            };
            AddRightCell(row, cell);
        }

        /// <summary>
        /// 轨道画布空白区右键菜单（人物泳道 / 事件轨道 / 标尺）。
        /// 场景带、片段、事件标注各有专属菜单并已置 Handled，不会重复弹出。
        /// </summary>
        private void OnTrackGridRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (ViewModel.CurrentChapter is null) return;

            var pos = e.GetPosition(TrackGrid);
            if (pos.X < HeaderWidth) return; // 左侧轨道头列不弹画布菜单

            var at = ClampTime((pos.X - HeaderWidth) / Pps);
            // 右键同样把插入点竖线移到该时间点，菜单里的插入项以它为基准
            _insertTime = at;
            _insertLineVisible = true;
            UpdateInsertLine();

            var items = new List<CtxItem>
            {
                new CtxItem("⏱ 在此插入 10 秒时间段", () => InsertTimeGapAt(at), "后续内容后移 · 总长延长"),
            };
            if (HasSelection)
                items.Add(new CtxItem(
                    $"🗑 删除选中的时间段（{Clock(SelectionBegin)} – {Clock(SelectionEnd)}）",
                    DeleteSelectedTimeRange, "区间内容移除 · 后续前移"));
            items.Add(CtxItem.Line());
            items.Add(new CtxItem("▶ 从此处播放", () => PlayTrackFrom(at)));
            ContextMenuService.Show(TrackGrid, pos, $"轨道 · {Clock(at)}", items.ToArray());

            e.Handled = true;
        }

        /// <summary>
        /// 在右键时间点插入空台词占位片段（填写台词后按 1 秒 3 字折算）：起点吸附 0.5 秒刻度，
        /// 优先落在右键所在泳道，没有则回退到当前选中轨 / 第一条已绑定轨。
        /// </summary>
        private void InsertClipAt(double at, TrackLane? hitLane)
        {
            if (ViewModel.CurrentChapter is null) return;

            // 预留空轨未绑定人物，不能承载对话片段
            var lane = hitLane is { Unbound: false } ? hitLane
                : _selectedLane is { Unbound: false } selected ? selected
                : Track.Lanes.FirstOrDefault(l => !l.Unbound);
            if (lane is null)
            {
                ViewModel.TtsStatus = "还没有人物轨道 · 请先从右侧人物池拖入人物";
                return;
            }

            // 保证占位片段完整落在时间轴内，必要时把起点前移
            var start = Math.Min(ClampTime(at), Math.Max(0, TrackSeconds - ContextClipDur));
            var isNarration = lane.CharId == Guid.Empty;
            var clip = new TrackClip
            {
                Start = start,
                Dur = ContextClipDur,
                Type = isNarration ? "旁白" : "对话",
                Label = isNarration ? "旁白" : "对话",
            };
            lane.Clips.Add(clip);
            _selectedClip = clip;
            _selectedLane = lane;
            ViewModel.SaveStatus = "未保存";
            ViewModel.TtsStatus = $"已插入 {ContextClipDur:0} 秒片段 · {Clock(start)} ·「{lane.Name}」";
            BuildTrack();
        }

        /// <summary>
        /// 在插入点切进一段空白时间：起点在切点之后的场景 / 片段 / 事件整体后移一个插入时长；
        /// 跨过切点的场景 / 事件标注随空白一起延长，但对话 / 旁白片段时长固定、不拉长；
        /// 时间轴总长随之延长并随章节数据保存。
        /// </summary>
        private void InsertTimeGapAt(double at)
        {
            if (ViewModel.CurrentChapter is null) return;
            var track = Track;

            var cut = ClampTime(at);
            foreach (var lane in track.Lanes)
            {
                foreach (var clip in lane.Clips)
                {
                    // 对话 / 旁白是内容片段，时长固定：只把起点在切点之后的整段后移，
                    // 跨过切点的片段保持原时长原位，不因插入空白而被拉长
                    if (clip.Start >= cut) clip.Start += InsertGapSeconds;
                }
            }
            // 场景 / 事件标注是时间占位，跨过切点的可随插入的空白一起延长
            foreach (var mark in track.Scenes.Concat(track.Events))
            {
                if (mark.Start >= cut) mark.Start += InsertGapSeconds;
                else if (mark.Start + mark.Dur > cut) mark.Dur += InsertGapSeconds;
            }
            track.TrackSeconds += InsertGapSeconds;
            if (_playheadTime >= cut) _playheadTime = Math.Min(_playheadTime + InsertGapSeconds, track.TrackSeconds);
            if (_insertTime >= cut) _insertTime += InsertGapSeconds;
            UpdatePlayhead();
            UpdateInsertLine();
            ViewModel.SaveStatus = "未保存";
            ViewModel.TtsStatus = $"已在 {Clock(cut)} 插入 {InsertGapSeconds:0} 秒空白时间 · 时间轴总长 {Clock(track.TrackSeconds)}";
            BuildTrack();
        }

        /// <summary>
        /// 删除选中的时间段：区间内的片段 / 场景 / 事件移除，跨界裁剪，
        /// 之后的内容前移选区时长，时间轴总长相应缩短（与「插入时间段」互为逆操作）。
        /// </summary>
        private void DeleteSelectedTimeRange()
        {
            if (ViewModel.CurrentChapter is null) return;
            if (!HasSelection)
            {
                ViewModel.TtsStatus = "还没有选中的时间段 · 按住空白处拖出区间再右键删除";
                return;
            }
            var track = Track;
            var start = Snap(SelectionBegin);
            var end = Snap(SelectionEnd);
            var gap = end - start;
            if (gap < MinSelectionSeconds) return;

            var removedClips = new List<TrackClip>();
            foreach (var lane in track.Lanes)
            {
                // 对话只在「完整落在选区内」时删除；只被盖到一部分的对话不受影响，
                // 不裁剪、不缩短、也不改变起点（与插入时间段时对话时长固定保持一致）
                var inside = lane.Clips.Where(c => c.Start >= start && c.Start + c.Dur <= end).ToList();
                foreach (var c in inside)
                {
                    lane.Clips.Remove(c);
                    removedClips.Add(c);
                }
                // 完全在选区之后的对话仍前移，保证内容跟着缩短的时间轴对齐
                foreach (var c in lane.Clips)
                    if (c.Start >= end) c.Start -= gap;
            }
            if (removedClips.Count > 0)
            {
                foreach (var m in track.Events)
                    foreach (var c in removedClips)
                        m.LinkedClipIds?.Remove(c.Id);
                if (_selectedClip is not null && removedClips.Contains(_selectedClip))
                {
                    _selectedClip = null;
                    _selectedLane = null;
                }
            }

            var insideMarks = track.Scenes.Concat(track.Events)
                .Where(m => m.Start >= start && m.Start + m.Dur <= end).ToList();
            foreach (var m in insideMarks)
            {
                track.Scenes.Remove(m);
                track.Events.Remove(m);
            }
            foreach (var m in track.Scenes.Concat(track.Events))
            {
                if (m.Start >= end) { m.Start -= gap; }
                else if (m.Start < start && m.Start + m.Dur > end) { m.Dur -= gap; }
                else if (m.Start < start && m.Start + m.Dur > start) { m.Dur = start - m.Start; }
                else if (m.Start < end && m.Start + m.Dur > end) { m.Dur -= end - m.Start; m.Start = start; }
            }

            track.TrackSeconds = Math.Max(60, track.TrackSeconds - gap);
            if (_playheadTime >= end) _playheadTime = Math.Max(0, _playheadTime - gap);
            else if (_playheadTime > start) _playheadTime = start;
            if (_insertTime >= end) _insertTime = Math.Max(0, _insertTime - gap);
            else if (_insertTime > start) _insertTime = start;
            UpdatePlayhead();
            UpdateInsertLine();
            ClearSelection();
            ViewModel.SaveStatus = "未保存";
            ViewModel.TtsStatus = $"已删除 {gap:0} 秒时间段 · 时间轴总长 {Clock(track.TrackSeconds)}";
            BuildTrack();
        }

        /// <summary>场景带空白区右键菜单：直接添加场景（入池）/ 完整设计 / 标注场景池中已有场景。</summary>
        private void ShowSceneLaneMenu(FrameworkElement anchor, Windows.Foundation.Point position, double at)
        {
            // 场景带右键会吞掉冒泡，这里单独把插入点竖线对齐到菜单所在时间点
            _insertTime = ClampTime(at);
            _insertLineVisible = true;
            UpdateInsertLine();

            var items = new List<CtxItem>
            {
                new("⏱ 在此插入 10 秒时间段", () => InsertTimeGapAt(at), "后续内容后移 · 总长延长"),
            };
            if (HasSelection)
                items.Add(new CtxItem(
                    $"🗑 删除选中的时间段（{Clock(SelectionBegin)} – {Clock(SelectionEnd)}）",
                    DeleteSelectedTimeRange, "区间内容移除 · 后续前移"));
            items.Add(CtxItem.Line());
            items.Add(new CtxItem("⚡ 直接添加场景", () => QuickAddSceneAt(at), "自动收入场景池"));
            items.Add(new CtxItem("📝 新建场景（完整设计）", () => _ = CreateSceneAtAsync(at), "关联本章"));

            var available = ViewModel.Scenes
                .Where(s => Track.Scenes.All(m => m.RefId != s.Id))
                .ToList();
            if (available.Count > 0)
            {
                items.Add(CtxItem.Line());
                foreach (var scene in available)
                {
                    var id = scene.Id;
                    items.Add(new CtxItem("📌 " + scene.Name, () => AddSceneMark(id, at)));
                }
            }
            items.Add(CtxItem.Line());
            items.Add(new CtxItem("🏞 打开场景池", () =>
            {
                ViewModel.PoolView = "scenes";
                ViewModel.SwitchViewCommand.Execute("pool");
            }));
            ContextMenuService.Show(anchor, position, "场景带", items.ToArray());
        }

        /// <summary>
        /// 「直接添加场景」：一键创建场景 → 收入场景池 → 关联本章 → 标注到指定时间点。
        /// 不弹设计抽屉，命名按序自动生成，可双击场景块再补全信息。
        /// </summary>
        private void QuickAddSceneAt(double at)
        {
            if (ViewModel.CurrentChapter is not { } chapter) return;
            var scene = ViewModel.AddQuickScene(chapter.Id);
            AddSceneMark(scene.Id, at);
            ViewModel.TtsStatus = $"已添加场景「{scene.Name}」· 已收入场景池 · {Clock(at)}";
        }

        /// <summary>新建场景 → 关联本章 → 标注到右键时间点。</summary>
        private async Task CreateSceneAtAsync(double at)
        {
            if (ViewModel.CurrentChapter is not { } chapter) return;
            var scene = await ViewModel.CreateSceneAsync(chapter.Id);
            if (scene is null) return;
            if (!scene.ChapterIds.Contains(chapter.Id))
            {
                scene.ChapterIds.Add(chapter.Id);
                ViewModel.RefreshChapterSide();
                ViewModel.RefreshPoolRefs();
            }
            AddSceneMark(scene.Id, at);
        }

        // ———— 人物泳道 ————

        private StackPanel BuildCharLaneHeader(TrackLane lane)
        {
            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 6, 0),
            };
            panel.Children.Add(new TextBlock
            {
                Text = lane.Unbound ? "＋" : "⠿",
                FontSize = 13,
                Foreground = Res(lane.Unbound ? "WenshuAccentBrush" : "WenshuInkTertiaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var dotColor = lane.Unbound ? "#8A94A6" : lane.Color;
            panel.Children.Add(new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(HexColor(dotColor)),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var character = !lane.Unbound
                ? ViewModel.Characters.FirstOrDefault(c => c.Id == lane.CharId)
                : null;
            var avatar = character?.Avatar is string id ? AvatarCatalog.GlyphOf(id) : "";
            var name = new TextBlock
            {
                Text = (avatar.Length > 0 ? avatar + " " : "")
                    + (lane.Unbound ? "预留空轨道 · 拖入人物新建" : lane.Name),
                FontSize = 11.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Res(lane.Unbound ? "WenshuInkTertiaryBrush" : "WenshuInkBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 92,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            ToolTipService.SetToolTip(name, lane.Unbound
                ? "常驻预留轨道：从右侧人物池拖入人物，即自动创建该人物轨道"
                : "按住上下拖动排序 · 双击重命名轨道");
            panel.Children.Add(name);

            // 预留空轨道不可删除 / 重命名 / 排序，否则会被自动补回，徒增困惑
            if (lane.Unbound) return panel;
            name.DoubleTapped += (_, _) => _ = RenameLaneAsync(lane);

            var remove = BuildMiniAddButton("删除轨道", "×");
            remove.Foreground = Res("WenshuInkTertiaryBrush");
            remove.Click += (_, _) =>
            {
                if (_selectedLane == lane)
                {
                    _selectedLane = null;
                    _selectedClip = null;
                }
                Track.Lanes.Remove(lane);
                ViewModel.SaveStatus = "未保存";
                BuildTrack();
            };
            panel.Children.Add(remove);
            return panel;
        }

        private async Task RenameLaneAsync(TrackLane lane)
        {
            var input = new TextBox { Text = lane.Name };
            var dialog = new ContentDialog
            {
                Title = "重命名轨道",
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = input,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var value = input.Text.Trim();
            if (value.Length == 0 || value == lane.Name) return;
            lane.Name = value;
            ViewModel.SaveStatus = "未保存";
            BuildTrack();
        }

        /// <summary>
        /// 轨道头拖拽排序：悬停显示手型，按住上下拖动实时跟手，松手按插入线落点重排。
        /// 用 Pointer + CapturePointer（与片段拖动一致），不走系统 CanDrag，避免长按延迟与拖影。
        /// </summary>
        private void AttachLaneHeadDrag(CursorGrid host, TrackLane lane, int row)
        {
            host.PointerCursor = HandCursor;
            ToolTipService.SetToolTip(host, "按住上下拖动排序 · 双击轨道名重命名");

            double grabY = 0;
            uint activePointer = 0;
            bool pressed = false;
            bool dragging = false;
            int target = 0;
            Border? dropLine = null;
            // 该行所有单元格（轨道头 + 画布），拖动时一起浮动
            var cells = TrackGrid.Children
                .OfType<FrameworkElement>()
                .Where(c => Grid.GetRow(c) == row)
                .ToList();

            host.PointerPressed += (_, e) =>
            {
                if (pressed || IsInsideButton(e.OriginalSource as DependencyObject)) return;
                if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
                grabY = e.GetCurrentPoint(null).Position.Y;
                activePointer = e.Pointer.PointerId;
                pressed = true;
                dragging = false;
            };

            host.PointerMoved += (_, e) =>
            {
                if (!pressed || e.Pointer.PointerId != activePointer) return;
                var dy = e.GetCurrentPoint(null).Position.Y - grabY;
                if (!dragging)
                {
                    if (Math.Abs(dy) < 3) return;
                    dragging = true;
                    host.CapturePointer(e.Pointer); // 越过阈值才捕获，双击重命名不受影响
                }

                foreach (var cell in cells)
                {
                    cell.RenderTransform = new TranslateTransform { Y = dy };
                    Canvas.SetZIndex(cell, 5);
                }
                _floatingLane = lane;
                _floatingLaneDy = dy;
                RefreshTrackCurves();
                var oldIndex = Track.Lanes.IndexOf(lane);
                // 末尾预留空轨固定在最后，不参与排序
                var lastSortable = Track.Lanes.FindLastIndex(l => !l.Unbound);
                if (lastSortable < 0) lastSortable = Track.Lanes.Count - 1;
                target = Math.Clamp(oldIndex + (int)Math.Round(dy / LaneHeight), 0, lastSortable);
                dropLine = EnsureLaneDropLine(dropLine);
                ((TranslateTransform)dropLine.RenderTransform).Y =
                    RulerHeight + SceneLaneHeight + target * LaneHeight - 1.5;
                e.Handled = true;
            };

            void Finish(PointerRoutedEventArgs e)
            {
                if (!pressed || e.Pointer.PointerId != activePointer) return;
                pressed = false;
                if (dragging)
                {
                    if (host.PointerCaptures.Any(p => p.PointerId == activePointer))
                        host.ReleasePointerCapture(e.Pointer);
                    if (dropLine is not null) TrackGrid.Children.Remove(dropLine);
                    dropLine = null;
                    foreach (var cell in cells)
                    {
                        cell.RenderTransform = null;
                        Canvas.SetZIndex(cell, 0);
                    }
                    _floatingLane = null;
                    _floatingLaneDy = 0;
                    var oldIndex = Track.Lanes.IndexOf(lane);
                    if (oldIndex >= 0 && target != oldIndex)
                    {
                        Track.Lanes.RemoveAt(oldIndex);
                        Track.Lanes.Insert(Math.Min(target, Track.Lanes.Count), lane);
                        ViewModel.SaveStatus = "未保存";
                        BuildTrack(); // 末尾会重排并同步右栏出场人物卡
                    }
                    else
                    {
                        RefreshTrackCurves();   // 未改变顺序：把曲线端点复位到原位
                    }
                    _laneDragEndTick = Environment.TickCount64; // 抑制松手后短时内的误点击锁定
                    e.Handled = true;
                }
                dragging = false;
            }

            host.PointerReleased += (_, e) => Finish(e);
            host.PointerCanceled += (_, e) => Finish(e);
        }

        /// <summary>拖拽排序时，在目标泳道行下方画一条强调色插入线（跨轨道头 + 画布两列）。</summary>
        private Border EnsureLaneDropLine(Border? existing)
        {
            if (existing is not null) return existing;
            var line = new Border
            {
                Height = 3,
                Background = Res("WenshuAccentBrush"),
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                RenderTransform = new TranslateTransform(),
            };
            Canvas.SetZIndex(line, 10); // 盖在浮动的轨道行之上
            Grid.SetRow(line, 0);
            Grid.SetRowSpan(line, Math.Max(1, TrackGrid.RowDefinitions.Count));
            Grid.SetColumn(line, 0);
            Grid.SetColumnSpan(line, 2);
            TrackGrid.Children.Add(line);
            return line;
        }

        private void BuildLaneCanvas(int row, TrackLane lane)
        {
            var canvas = new Canvas
            {
                Width = BoardTrackWidth,
                Height = LaneHeight,
                Background = new SolidColorBrush(GColors.Transparent),
            };
            AddGridLines(canvas, LaneHeight);
            // 拖放统一由 AddRightCell 挂到单元格上，避免同一操作被重复处理两次

            foreach (var clip in lane.Clips)
            {
                var box = BuildClipBox(lane, clip);
                Canvas.SetLeft(box, clip.Start * Pps);
                Canvas.SetTop(box, 7);
                canvas.Children.Add(box);
            }
            if (lane.Clips.Count == 0)
            {
                var empty = new TextBlock
                {
                    Text = lane.Unbound ? "拖入人物到此处，自动创建该人物轨道" : "拖入人物到此处",
                    FontSize = 11,
                    Foreground = Res("WenshuInkTertiaryBrush"),
                };
                Canvas.SetLeft(empty, 12);
                Canvas.SetTop(empty, 19);
                canvas.Children.Add(empty);
            }

            var cell = new Border
            {
                Width = BoardTrackWidth,
                Height = LaneHeight,
                BorderBrush = Res("WenshuStrokeBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = canvas,
            };
            _laneCells[lane] = cell;
            AddRightCell(row, cell);
        }

        /// <summary>胶囊片段：头像 / 类型徽章 / 名称 / 台词 / 时间 / 右缘拉伸把手。</summary>
        private CursorGrid BuildClipBox(TrackLane lane, TrackClip clip)
        {
            var color = HexColor(lane.Unbound ? "#8A94A6" : lane.Color);
            var character = !lane.Unbound
                ? ViewModel.Characters.FirstOrDefault(c => c.Id == lane.CharId)
                : null;
            var avatarImage = character is not null && AvatarCatalog.IsImageAvatar(character.Avatar)
                ? AvatarCatalog.ImageSourceOf(character.Avatar, 36) : null;
            var avatar = avatarImage is not null
                ? ""
                : character?.Avatar is string id && AvatarCatalog.Find(id) is not null
                    ? AvatarCatalog.GlyphOf(id)
                    : "🎬";
            var width = ClipWidth(clip);

            var gradient = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
            };
            gradient.GradientStops.Add(new GradientStop { Color = color, Offset = 0 });
            gradient.GradientStops.Add(new GradientStop
            {
                Color = Color.FromArgb(color.A,
                    (byte)Math.Clamp(color.R + 26, 0, 255),
                    (byte)Math.Clamp(color.G + 26, 0, 255),
                    (byte)Math.Clamp(color.B + 26, 0, 255)),
                Offset = 1,
            });

            var box = new CursorGrid
            {
                Width = width,
                Height = LaneHeight - 14,
                CornerRadius = new CornerRadius(9),
                Background = gradient,
                BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(9, 0, 2, 0),
                PointerCursor = HandCursor,
                Clip = new RectangleGeometry
                {
                    Rect = new Windows.Foundation.Rect(0, 0, width, LaneHeight - 14),
                },
                Tag = TrackContentTag,
            };
            var hasText = clip.Text.Length > 0;
            var seconds = hasText ? TrackLayoutService.SpeechSeconds(clip.Text) : 0;
            ToolTipService.SetToolTip(box, hasText
                ? $"{clip.Text}\n按 1 秒 3 字折算：{seconds:0.0} 秒 · 拖动改时间 · 右缘拉伸 · 双击编辑台词"
                : "空台词 · 双击填写台词 · 时长按 1 秒 3 字折算 · 拖动改时间 · 右缘拉伸");

            // 短台词胶囊隐藏名称 / 时间列，保留头像、徽章、台词（自动省略）与拉伸把手
            var compact = width < 168;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 头像
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 类型徽章
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 名称
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 台词
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 时间
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 拉伸把手

            FrameworkElement av = avatarImage is not null
                ? new Ellipse
                {
                    Width = 22,
                    Height = 22,
                    Fill = new ImageBrush { ImageSource = avatarImage, Stretch = Stretch.UniformToFill },
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                }
                : new TextBlock
                {
                    Text = avatar,
                    FontSize = 18,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 6, 0),
                };
            // 片段内的迷你语音波形：半透明白色纹理，位于文字底层、不拦截交互
            if (hasText)
            {
                var miniWave = new Canvas { IsHitTestVisible = false, Opacity = 0.17 };
                Grid.SetColumnSpan(miniWave, 6);
                var voice = VoiceFor(lane, clip);
                FillMiniWave(miniWave, clip.Text, voice, width, LaneHeight - 14);
                _clipMiniWaves[clip] = (miniWave, width, voice);
                grid.Children.Add(miniWave);
            }
            Grid.SetColumn(av, 0);
            grid.Children.Add(av);

            Border? badge = null;
            TextBlock? badgeGlyph = null;
            if (clip.Type != "出场")
            {
                badgeGlyph = new TextBlock
                {
                    Text = clip.Type == "旁白" ? "🎙" : "💬",
                    FontSize = 10,
                    Foreground = new SolidColorBrush(GColors.White),
                };
                badge = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(5, 1, 5, 2),
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = badgeGlyph,
                };
                Grid.SetColumn(badge, 1);
                grid.Children.Add(badge);
            }

            var label = new TextBlock
            {
                Text = clip.Label,
                FontSize = 11.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = new SolidColorBrush(GColors.White),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 90,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0),
            };
            if (compact) label.Visibility = Visibility.Collapsed;
            Grid.SetColumn(label, 2);
            grid.Children.Add(label);

            var text = new TextBlock
            {
                Text = clip.Text,
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(240, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0),
            };
            if (compact) text.Visibility = Visibility.Collapsed;
            Grid.SetColumn(text, 3);
            grid.Children.Add(text);

            var time = new TextBlock
            {
                Text = Clock(clip.Start),
                FontSize = 9.5,
                Foreground = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };
            if (compact) time.Visibility = Visibility.Collapsed;
            Grid.SetColumn(time, 4);
            grid.Children.Add(time);

            // 右缘拉伸把手：宽度加大到 16px，鼠标显示 ↔，按下后左右拖动横向拉长
            var grip = new CursorGrid
            {
                Width = 16,
                CornerRadius = new CornerRadius(0, 9, 9, 0),
                Background = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)),
                PointerCursor = StretchCursor,
                Child = new TextBlock
                {
                    Text = "⋮",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(GColors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            ToolTipService.SetToolTip(grip, "按住左右拖动：横向拉长 / 缩短片段时长");
            Grid.SetColumn(grip, 5);
            grid.Children.Add(grip);
            box.Child = grid;

            _clipTexts[clip] = text;
            _clipLabels[clip] = label;
            if (badge is not null && badgeGlyph is not null)
            {
                _clipBadges[clip] = badge;
                _clipBadgeGlyphs[clip] = badgeGlyph;
            }

            // 右缘拉伸改时长：Pointer 驱动（鼠标可用），按抓取点增量计算，避免跳变
            double resizeGrabX = 0;
            double resizeOriginDur = 0;
            uint resizePointer = 0;
            bool resizing = false;
            bool resizeMoved = false;

            grip.PointerPressed += (_, e) =>
            {
                if (resizing) return;
                var point = e.GetCurrentPoint(box);
                if (!point.Properties.IsLeftButtonPressed) return;
                resizeGrabX = e.GetCurrentPoint(null).Position.X;
                resizeOriginDur = clip.Dur;
                resizePointer = e.Pointer.PointerId;
                resizing = true;
                resizeMoved = false;
                grip.CapturePointer(e.Pointer);
                e.Handled = true;   // 不冒泡到片段本体，避免同时触发左右拖动
            };
            grip.PointerMoved += (_, e) =>
            {
                if (!resizing || e.Pointer.PointerId != resizePointer) return;
                var dx = e.GetCurrentPoint(null).Position.X - resizeGrabX;
                if (!resizeMoved && Math.Abs(dx) < 3) return;
                resizeMoved = true;
                var dur = Math.Clamp(resizeOriginDur + dx / Pps, 0.5, TrackSeconds - clip.Start);
                if (Math.Abs(dur - clip.Dur) < 0.001) return;
                clip.Dur = dur;
                clip.DurManual = true;                  // 手动拉伸优先于按字数折算
                var w = ClipWidth(clip);
                box.Width = w;
                ((RectangleGeometry)box.Clip).Rect = new Windows.Foundation.Rect(0, 0, w, LaneHeight - 14);
                ViewModel.SaveStatus = "未保存";
                RefreshTrackCurves();
                e.Handled = true;
            };
            void FinishResize(PointerRoutedEventArgs e)
            {
                if (!resizing || e.Pointer.PointerId != resizePointer) return;
                resizing = false;
                if (grip.PointerCaptures.Any(p => p.PointerId == e.Pointer.PointerId))
                    grip.ReleasePointerCapture(e.Pointer);
                if (resizeMoved)
                {
                    clip.Dur = Math.Clamp(Snap(clip.Dur), 0.5, TrackSeconds - clip.Start);
                    BuildTrack();
                }
                resizeMoved = false;
            }
            grip.PointerReleased += (_, e) => FinishResize(e);
            grip.PointerCanceled += (_, e) => FinishResize(e);

            TrackDragHelpers.AttachDrag(box, () => clip, () => Pps, TrackSeconds,
                () => { ViewModel.SaveStatus = "未保存"; RefreshTrackCurves(); }, () => BuildTrack());
            // 点击选中 → 检查条；同一片段二次点击不重绘，保证双击可触发
            box.Tapped += (_, _) => SelectClip(lane, clip);
            box.DoubleTapped += (_, _) => _ = EditClipDialogAsync(clip);
            // 右键菜单（原型 9.2）：编辑 / 检查条 / 延长 / 播放 / 删除
            box.RightTapped += (sender, e) =>
            {
                if (sender is not FrameworkElement fe) return;
                ContextMenuService.Show(fe, e.GetPosition(fe), clip.Label, new[]
                {
                    new CtxItem("✏️ 编辑台词", () => _ = EditClipDialogAsync(clip), "双击"),
                    new CtxItem("⚙️ 在检查条中设置", () => SelectClip(lane, clip)),
                    new CtxItem("⏱ 延长 1 秒", () => ExtendClip(clip, 1)),
                    new CtxItem("➕ 在其后插入片段", () => InsertClipAt(clip.Start + clip.Dur, lane), "空台词"),
                    CtxItem.Line(),
                    new CtxItem("▶️ 从此处播放", () => PlayTrackFrom(clip.Start)),
                    CtxItem.Line(),
                    new CtxItem("🗑️ 删除片段", () =>
                    {
                        lane.Clips.Remove(clip);
                        foreach (var m in Track.Events)
                            m.LinkedClipIds?.Remove(clip.Id);
                        if (_selectedClip == clip)
                        {
                            _selectedClip = null;
                            _selectedLane = null;
                        }
                        ViewModel.SaveStatus = "未保存";
                        BuildTrack();
                    }, Danger: true),
                });
                e.Handled = true;
            };

            _clipBoxes[clip] = box;
            return box;
        }

        private void SelectClip(TrackLane lane, TrackClip clip)
        {
            _selectedClip = clip;
            _selectedLane = lane;
            ApplySelectionVisual();
        }

        private void ApplySelectionVisual()
        {
            foreach (var pair in _clipBoxes)
            {
                if (IsClipTouchedBySelection(pair.Key))
                {
                    // 被选区覆盖到的对话沿用「被选中」的醒目描边；
                    // 全覆盖（删除时会被移除）用橙色区分，只盖到一部分（不受影响）用主题蓝
                    pair.Value.BorderBrush = IsClipFullyInSelection(pair.Key)
                        ? new SolidColorBrush(Color.FromArgb(255, 255, 140, 0))
                        : Res("WenshuAccentBrush");
                    pair.Value.BorderThickness = new Thickness(2.5);
                    continue;
                }
                var selected = pair.Key == _selectedClip;
                pair.Value.BorderBrush = selected
                    ? Res("WenshuAccentBrush")
                    : new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
                pair.Value.BorderThickness = selected ? new Thickness(2.5) : new Thickness(1.5);
            }
        }

        // ———— 轨道聚焦：高亮当前轨道，不限制人物池拖入 ————

        /// <summary>
        /// 点击人物泳道（轨道头或轨道内空白/片段）聚焦该轨道，右栏人物池高亮对应 chip；
        /// 点击标尺 / 场景带 / 事件轨道 / 预留空轨道时取消聚焦。
        /// 聚焦只是视觉提示与默认落点，不禁用其他人物：拖入别的轨道会自动改投到各自轨道。
        /// 幂等（不做 toggle），避免双击编辑片段时把聚焦误解除。
        /// </summary>
        private void OnTrackGridTapped(object sender, TappedRoutedEventArgs e)
        {
            // 刚完成轨道头拖拽的短时内，不当作点击锁定（不会残留影响后续点击）
            if (_laneDragEndTick > 0 && Environment.TickCount64 - _laneDragEndTick < 350)
            {
                _laneDragEndTick = 0;
                e.Handled = true;
                return;
            }
            if (IsPanArea(e.OriginalSource as DependencyObject)) return; // 空白抓手区不改轨道聚焦
            if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
            var pos = e.GetPosition(TrackGrid);
            var bandTop = RulerHeight + SceneLaneHeight;
            var bandBottom = bandTop + Track.Lanes.Count * LaneHeight;
            if (pos.Y >= bandTop && pos.Y < bandBottom)
            {
                var index = (int)((pos.Y - bandTop) / LaneHeight);
                if (index >= 0 && index < Track.Lanes.Count)
                {
                    var lane = Track.Lanes[index];
                    if (!lane.Unbound)
                    {
                        SetActiveLane(lane);
                        return;
                    }
                }
            }
            ClearActiveLane();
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

        private void SetActiveLane(TrackLane lane)
        {
            var name = lane.CharId == Guid.Empty ? "旁白" : lane.Name;
            if (ViewModel.ActiveLaneCharId == lane.CharId
                && ViewModel.ActiveLaneName == name) return;
            ViewModel.ActiveLaneCharId = lane.CharId;
            ViewModel.ActiveLaneName = name;
            ViewModel.TtsStatus = $"已聚焦「{name}」轨道 · 人物池仍可拖入其他人物";
            ApplyLaneLockVisual();
        }

        private void ClearActiveLane()
        {
            if (ViewModel.ActiveLaneCharId is null
                && ViewModel.ActiveLaneName.Length == 0) return;
            DiagLog.Log("RefreshChapter begin");
            ViewModel.ActiveLaneCharId = null;
            ViewModel.ActiveLaneName = "";
            ViewModel.TtsStatus = "已取消轨道聚焦";
            ApplyLaneLockVisual();
        }

        /// <summary>局部刷新轨道头高亮，不重建画布（避免拖动/滚动状态丢失）。</summary>
        private void ApplyLaneLockVisual()
        {
            var active = ViewModel.ActiveLaneCharId;
            // 聚焦的轨道若已被删除，自动取消，避免高亮指向不存在的轨道
            if (active is Guid id
                && !_laneHeads.Keys.Any(l => !l.Unbound && l.CharId == id))
            {
                DiagLog.Log("RefreshChapter begin");
            ViewModel.ActiveLaneCharId = null;
                ViewModel.ActiveLaneName = "";
                active = null;
            }
            foreach (var (lane, head) in _laneHeads)
            {
                var on = active is Guid v && !lane.Unbound && lane.CharId == v;
                head.Background = Res(on ? "WenshuAccentSoftBrush" : "WenshuPaneBrush");
                head.BorderBrush = Res(on ? "WenshuAccentBrush" : "WenshuStrokeBrush");
                head.BorderThickness = on
                    ? new Thickness(0, 0, 2, 2)
                    : new Thickness(0, 0, 1, 1);
            }
            foreach (var (lane, cell) in _laneCells)
            {
                var on = active is Guid v && !lane.Unbound && lane.CharId == v;
                cell.Background = on
                    ? Res("WenshuAccentSoftBrush")
                    : new SolidColorBrush(GColors.Transparent);
                cell.BorderBrush = Res(on ? "WenshuAccentBrush" : "WenshuStrokeBrush");
                cell.BorderThickness = on
                    ? new Thickness(0, 0, 2, 2)
                    : new Thickness(0, 0, 0, 1);
            }
        }

        // ———— 事件轨道：本章所有事件标注统一平铺在这一条轨道上 ————

        private UIElement BuildEventTrackHead(int count)
        {
            var root = new StackPanel
            {
                Orientation = Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(10, 11, 6, 0),
            };
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            title.Children.Add(new TextBlock
            {
                Text = "⚑",
                FontSize = 12,
                Foreground = Res("WenshuAccentBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var name = new TextBlock
            {
                Text = "事件轨道",
                FontSize = 11.5,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = Res("WenshuAccentBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 96,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            // 名称就叫「事件轨道」；计数与操作说明收进 ToolTip，轨道头不再出现「伏笔标注」等别名
            ToolTipService.SetToolTip(name,
                $"本章共 {count} 条事件标注 · 拖圆点牵线到对话 · 拖动片段改时间 · 右缘 ⇔ 拉长 · 双击打开事件设计");
            title.Children.Add(name);

            var add = BuildMiniAddButton("添加事件标注");
            var flyout = BuildEventFlyout();
            add.Click += (_, _) => flyout.ShowAt(add);
            title.Children.Add(add);
            root.Children.Add(title);

            root.Children.Add(new TextBlock
            {
                Text = "拖圆点牵线 · 右缘 ⇔ 拉长 · 双击设计",
                FontSize = 10,
                Foreground = Res("WenshuInkTertiaryBrush"),
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            });
            return root;
        }

        private void BuildEventTrackLane(int row, List<TrackMark> marks, double height)
        {
            var canvas = new Canvas
            {
                Width = BoardTrackWidth,
                Height = height,
                Background = new SolidColorBrush(GColors.Transparent),
            };

            if (marks.Count == 0)
            {
                var empty = new TextBlock
                {
                    Text = "本章暂无事件标注 · 点左侧 ＋ 添加，或在资源池新建事件",
                    FontSize = 11,
                    Foreground = Res("WenshuInkTertiaryBrush"),
                };
                Canvas.SetLeft(empty, 12);
                Canvas.SetTop(empty, EventClipTop + 11);
                canvas.Children.Add(empty);
            }

            // 同一条轨道上时间重叠的事件自动分层，避免互相遮挡
            var rowGap = EventClipHeight + 6;
            var maxLayer = Math.Max(1, (int)((height - EventClipTop) / rowGap));
            var layerEnds = new List<double>();
            foreach (var mark in marks.OrderBy(m => m.Start))
            {
                var evt = ViewModel.TimelineEvents.FirstOrDefault(e => e.Id == mark.RefId);
                if (evt is null) continue;
                var left = mark.Start * Pps;
                var width = Math.Max(MinEventWidth, mark.Dur * Pps);
                var layer = layerEnds.FindIndex(end => end <= left);
                if (layer < 0)
                {
                    if (layerEnds.Count < maxLayer)
                    {
                        layer = layerEnds.Count;
                        layerEnds.Add(0);
                    }
                    else
                    {
                        layer = layerEnds.IndexOf(layerEnds.Min());
                    }
                }
                layerEnds[layer] = left + width + 6;
                var top = EventClipTop + layer * rowGap;
                _eventClipTops[mark] = top;

                var clip = BuildEventClipBox(mark, evt);
                Canvas.SetLeft(clip, left);
                Canvas.SetTop(clip, top);
                canvas.Children.Add(clip);

                // 事件框上缘的连线触点（独立于框，避免被圆角裁掉）
                canvas.Children.Add(BuildLinkPort(mark, evt, left, top, width));
            }

            // 网格线独立铺满弹性行，视口变化时重绘；片段层固定在其上
            var gridLines = new Canvas { IsHitTestVisible = false };
            void RepaintGridLines(double h)
            {
                gridLines.Children.Clear();
                PaintGridLines(gridLines, h);
                var idx = _gridLayers.FindIndex(t => ReferenceEquals(t.Layer, gridLines));
                if (idx >= 0) _gridLayers[idx] = (gridLines, h);
                else _gridLayers.Add((gridLines, h));
            }
            RepaintGridLines(height);

            var root = new Grid { Width = TrackWidth };
            root.Children.Add(gridLines);
            root.Children.Add(canvas);
            canvas.VerticalAlignment = VerticalAlignment.Top;
            canvas.HorizontalAlignment = HorizontalAlignment.Left;

            // 不设 Height：随弹性行铺满整个下方区域，保证空白处同样可接收拖入
            var cell = new Border
            {
                Width = BoardTrackWidth,
                BorderBrush = Res("WenshuStrokeBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = root,
            };
            cell.SizeChanged += (_, _) =>
            {
                if (cell.ActualHeight > 0) RepaintGridLines(cell.ActualHeight);
            };
            AddRightCell(row, cell);
        }

        /// <summary>事件片段：时间 / ⚑ 事件名 / 伏笔 / 右缘拉伸把手；可左右拖动、横向拉长。</summary>
        private CursorGrid BuildEventClipBox(TrackMark mark, TimelineEvent evt)
        {
            var color = HexColor(evt.Color);
            var width = Math.Max(MinEventWidth, mark.Dur * Pps);
            var box = new CursorGrid
            {
                Width = width,
                Height = EventClipHeight,
                CornerRadius = new CornerRadius(8),
                Background = Res("WenshuCardBrush"),
                BorderBrush = new SolidColorBrush(color),
                BorderThickness = new Thickness(1.5),
                Padding = new Thickness(9, 0, 2, 0),
                PointerCursor = HandCursor,
                Tag = TrackContentTag,
            };
            ToolTipService.SetToolTip(box, "左右拖动改时间 · 右缘 ⇔ 横向拉长 · 双击打开事件设计 · 右键更多");

            // 不设 UIElement.Clip：box 是带 CornerRadius 的 Grid，矩形 Clip 会覆盖其
            // 圆角裁剪并把右侧描边一并裁掉，导致片段只显示左半边。改为让内容列可收缩，
            // 由 TextTrimming 自然截断，边框始终完整。
            // 文案按 伏笔 / 氛围 / 概述 / 经过 / 结果 / 起因 / 类型 依次回退，尽量用真实
            // 文案把块宽填满；原型在伏笔为空时不渲染该元素，这里同样不留下空白占位列。
            var fore = new[] { evt.Foreshadow, evt.Mood, evt.Text, evt.Process, evt.Result, evt.Cause, evt.EType }
                .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))?.Trim() ?? "";
            // 标题为空时 DisplayTitle 取自概述前 14 字，裁掉重复前缀，避免标题与文案同句复读
            var head = evt.DisplayTitle.TrimEnd('…');
            if (head.Length > 0 && fore.StartsWith(head, StringComparison.Ordinal))
                fore = fore[head.Length..].TrimStart('…', '，', '、', '。', '·', ' ').Trim();

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 时间
            grid.ColumnDefinitions.Add(new ColumnDefinition                                  // 事件名
            {
                Width = fore.Length > 0 ? GridLength.Auto : new GridLength(1, GridUnitType.Star),
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition                                  // 文案
            {
                Width = fore.Length > 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(0),
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // 拉伸把手

            var time = new TextBlock
            {
                Text = Clock(mark.Start),
                FontSize = 9.5,
                Opacity = 0.7,
                Foreground = new SolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };
            Grid.SetColumn(time, 0);
            grid.Children.Add(time);

            var title = new TextBlock
            {
                Text = "⚑ " + evt.DisplayTitle,
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = new SolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Center,
                // 有文案时标题最多占一半、给文案留空间；无文案时标题可占满整块
                MaxWidth = fore.Length > 0 ? Math.Max(72, width * 0.5) : width,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0),
            };
            Grid.SetColumn(title, 1);
            grid.Children.Add(title);

            var note = new TextBlock
            {
                Text = fore,
                FontSize = 9.5,
                Opacity = 0.8,
                Foreground = new SolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2, // 40px 高的事件框内最多两行，配合省略号把剩余空间铺满
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0),
            };
            Grid.SetColumn(note, 2);
            grid.Children.Add(note);

            var grip = new CursorGrid
            {
                Width = 16,
                CornerRadius = new CornerRadius(0, 8, 8, 0),
                Background = new SolidColorBrush(Color.FromArgb(28, color.R, color.G, color.B)),
                PointerCursor = StretchCursor,
                Child = new TextBlock
                {
                    Text = "⋮",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(color),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            ToolTipService.SetToolTip(grip, "按住左右拖动：横向拉长 / 缩短事件时长");
            Grid.SetColumn(grip, 3);
            grid.Children.Add(grip);
            box.Child = grid;

            // 右缘拉伸改时长：Pointer 驱动（鼠标可用），按抓取点增量计算，避免跳变
            double resizeGrabX = 0;
            double resizeOriginDur = 0;
            uint resizePointer = 0;
            bool resizing = false;
            bool resizeMoved = false;

            grip.PointerPressed += (_, e) =>
            {
                if (resizing) return;
                if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
                resizeGrabX = e.GetCurrentPoint(null).Position.X;
                resizeOriginDur = mark.Dur;
                resizePointer = e.Pointer.PointerId;
                resizing = true;
                resizeMoved = false;
                grip.CapturePointer(e.Pointer);
                e.Handled = true;   // 不冒泡到片段本体，避免同时触发左右拖动
            };
            grip.PointerMoved += (_, e) =>
            {
                if (!resizing || e.Pointer.PointerId != resizePointer) return;
                var dx = e.GetCurrentPoint(null).Position.X - resizeGrabX;
                if (!resizeMoved && Math.Abs(dx) < 3) return;
                resizeMoved = true;
                var dur = Math.Clamp(resizeOriginDur + dx / Pps, 0.5, TrackSeconds - mark.Start);
                if (Math.Abs(dur - mark.Dur) < 0.001) return;
                mark.Dur = dur;
                box.Width = Math.Max(MinEventWidth, mark.Dur * Pps);
                ViewModel.SaveStatus = "未保存";
                RefreshTrackCurves();
                e.Handled = true;
            };
            void FinishResize(PointerRoutedEventArgs e)
            {
                if (!resizing || e.Pointer.PointerId != resizePointer) return;
                resizing = false;
                if (grip.PointerCaptures.Any(p => p.PointerId == e.Pointer.PointerId))
                    grip.ReleasePointerCapture(e.Pointer);
                if (resizeMoved)
                {
                    mark.Dur = Math.Clamp(Snap(mark.Dur), 0.5, TrackSeconds - mark.Start);
                    BuildTrack();
                }
                resizeMoved = false;
            }
            grip.PointerReleased += (_, e) => FinishResize(e);
            grip.PointerCanceled += (_, e) => FinishResize(e);

            TrackDragHelpers.AttachDrag(box, () => mark, () => Pps, TrackSeconds,
                () => { ViewModel.SaveStatus = "未保存"; RefreshTrackCurves(); }, () => BuildTrack());
            box.DoubleTapped += (_, _) => ViewModel.EditEventCommand.Execute(evt);
            box.RightTapped += (sender, e) =>
            {
                if (sender is not FrameworkElement fe) return;
                ContextMenuService.Show(fe, e.GetPosition(fe), evt.DisplayTitle, new[]
                {
                    new CtxItem("📐 打开事件设计", () => ViewModel.EditEventCommand.Execute(evt), "双击"),
                    new CtxItem("⏱ 延长 1 秒", () =>
                    {
                        mark.Dur = Math.Clamp(mark.Dur + 1, 0.5, TrackSeconds - mark.Start);
                        ViewModel.SaveStatus = "未保存";
                        BuildTrack();
                    }),
                    new CtxItem("🧹 清除全部线索", () =>
                    {
                        mark.LinkedClipIds = new List<Guid>();
                        ViewModel.SaveStatus = "未保存";
                        BuildTrack();
                    }),
                    new CtxItem("↺ 恢复自动线索", () =>
                    {
                        mark.LinkedClipIds = null;
                        ViewModel.SaveStatus = "未保存";
                        BuildTrack();
                    }),
                    CtxItem.Line(),
                    new CtxItem("🗑️ 移除标注", () =>
                    {
                        Track.Events.Remove(mark);
                        ViewModel.SaveStatus = "未保存";
                        BuildTrack();
                    }, Danger: true),
                });
                e.Handled = true;
            };
            return box;
        }

        // ———— 事件 → 对话片段的线索（用户从触点手动牵出） ————

        /// <summary>事件框上缘的连线触点：按住拖到对话片段即可牵出 / 断开线索。</summary>
        private UIElement BuildLinkPort(TrackMark mark, TimelineEvent evt, double left, double top, double width)
        {
            var color = HexColor(evt.Color);
            var port = new CursorGrid
            {
                Width = 12,
                Height = 12,
                CornerRadius = new CornerRadius(6),
                Background = Res("WenshuCardBrush"),
                BorderBrush = new SolidColorBrush(color),
                BorderThickness = new Thickness(1.5),
                PointerCursor = HandCursor,
                Tag = TrackContentTag,
                Child = new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Fill = new SolidColorBrush(color),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                },
            };
            ToolTipService.SetToolTip(port, "按住拖到对话片段：牵出线索；拖到已连接片段可断开");
            var sx = left + width / 2;
            Canvas.SetLeft(port, sx - 6);
            Canvas.SetTop(port, top - 6);

            port.PointerPressed += (_, e) =>
            {
                if (_linkDraft is null) return;
                if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;
                _linkSource = mark;
                _linkPointerId = e.Pointer.PointerId;
                _linkMoved = false;
                _linkFrom = new Windows.Foundation.Point(sx, _fixedRowsHeight + top);
                _linkColor = color;
                port.CapturePointer(e.Pointer);
                e.Handled = true;
            };
            port.PointerMoved += (_, e) =>
            {
                if (_linkSource != mark || e.Pointer.PointerId != _linkPointerId || _linkDraft is null) return;
                var p = e.GetCurrentPoint(_linkDraft).Position;
                _linkMoved = true;
                DrawLinkDraft(p);
                SetLinkHover(HitClipAt(p)?.Clip);
                e.Handled = true;
            };
            port.PointerReleased += (_, e) => FinishLinkDrag(e, true);
            port.PointerCanceled += (_, e) => FinishLinkDrag(e, false);

            void FinishLinkDrag(PointerRoutedEventArgs e, bool commit)
            {
                if (_linkSource != mark || e.Pointer.PointerId != _linkPointerId) return;
                var p = _linkDraft is not null ? e.GetCurrentPoint(_linkDraft).Position : default;
                var hit = commit && _linkMoved && _linkDraft is not null ? HitClipAt(p) : null;
                _linkSource = null;
                _linkHover = null;
                _linkDraft?.Children.Clear();
                ApplySelectionVisual();
                if (port.PointerCaptures.Any(x => x.PointerId == _linkPointerId))
                    port.ReleasePointerCapture(e.Pointer);
                e.Handled = true;   // 不冒泡到画布拖放 / 片段拖动
                if (hit is not null) ToggleEventLink(mark, evt, hit.Value.Clip);
            }

            return port;
        }

        /// <summary>按画布坐标命中对话片段（泳道行内、片段矩形内外各留 6px 容差）。</summary>
        private (TrackClip Clip, int LaneIndex)? HitClipAt(Windows.Foundation.Point p)
        {
            var bandTop = RulerHeight + SceneLaneHeight;
            var lanes = Track.Lanes;
            for (var i = 0; i < lanes.Count; i++)
            {
                var y0 = bandTop + i * LaneHeight + 7;
                var y1 = y0 + (LaneHeight - 14);
                if (p.Y < y0 - 6 || p.Y > y1 + 6) continue;
                foreach (var clip in lanes[i].Clips)
                {
                    var x0 = clip.Start * Pps;
                    var x1 = x0 + ClipWidth(clip);
                    if (p.X >= x0 - 6 && p.X <= x1 + 6) return (clip, i);
                }
            }
            return null;
        }

        /// <summary>拖拽中的临时线索：起点固定在事件触点，终点跟随指针。</summary>
        private void DrawLinkDraft(Windows.Foundation.Point to)
        {
            if (_linkDraft is null) return;
            _linkDraft.Children.Clear();
            var brush = new SolidColorBrush(Color.FromArgb(220, _linkColor.R, _linkColor.G, _linkColor.B));
            DrawDashedCurve(_linkDraft, _linkFrom, to, brush);
            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = brush,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(dot, to.X - 4);
            Canvas.SetTop(dot, to.Y - 4);
            _linkDraft.Children.Add(dot);
        }

        /// <summary>悬停到可连接片段时高亮，离开 / 结束后恢复选中态外观。</summary>
        private void SetLinkHover(TrackClip? clip)
        {
            if (ReferenceEquals(_linkHover, clip)) return;
            _linkHover = clip;
            ApplySelectionVisual();
            if (clip is not null && _clipBoxes.TryGetValue(clip, out var box))
            {
                box.BorderBrush = new SolidColorBrush(_linkColor);
                box.BorderThickness = new Thickness(3);
            }
        }

        /// <summary>未手动连线时（旧存档 / 新建标注）按事件关联角色自动推导线索。</summary>
        private static List<Guid> AutoLinkedClipIds(TrackMark mark, TimelineEvent evt, List<TrackLane> lanes)
        {
            var ids = new List<Guid>();
            foreach (var charId in evt.CharacterIds)
            {
                var laneIndex = lanes.FindIndex(l => !l.Unbound && l.CharId == charId);
                if (laneIndex < 0) continue;
                TrackClip? closest = null;
                var best = double.MaxValue;
                foreach (var clip in lanes[laneIndex].Clips)
                {
                    var d = Math.Abs(clip.Start + clip.Dur / 2 - (mark.Start + mark.Dur / 2));
                    if (d < best) { best = d; closest = clip; }
                }
                if (closest is not null) ids.Add(closest.Id);
            }
            return ids;
        }

        /// <summary>解析当前生效的线索目标，并定位片段所在泳道。</summary>
        private static IEnumerable<(TrackClip Clip, int LaneIndex)> ResolveLinkedClips(
            TrackMark mark, TimelineEvent evt, List<TrackLane> lanes)
        {
            var ids = mark.LinkedClipIds ?? AutoLinkedClipIds(mark, evt, lanes);
            foreach (var id in ids)
            {
                for (var i = 0; i < lanes.Count; i++)
                {
                    var clip = lanes[i].Clips.FirstOrDefault(c => c.Id == id);
                    if (clip is null) continue;
                    yield return (clip, i);
                    break;
                }
            }
        }

        /// <summary>首次牵线时固化当前自动线索，再对目标片段做连接 / 断开切换。</summary>
        private void ToggleEventLink(TrackMark mark, TimelineEvent evt, TrackClip target)
        {
            var ids = mark.LinkedClipIds ?? AutoLinkedClipIds(mark, evt, Track.Lanes);
            if (!ids.Remove(target.Id)) ids.Add(target.Id);
            mark.LinkedClipIds = ids;
            ViewModel.SaveStatus = "未保存";
            BuildTrack();
        }

        /// <summary>
        /// 按时间顺序把相邻对话片段首尾「直接连起来」：三次贝塞尔虚线曲线从前一段右端
        /// 平滑绕到下一段左端（跨泳道呈 S 形），末端箭头标出配音流向。
        /// 链顺序取自 TrackLayoutService.OrderDialogues，与试听、语音导出完全同源。
        /// 该层位于胶囊之上但不拦截点击，曲线只经过片段之间的空白区，不压住台词文字。
        /// 播放时由 StartChainFx 驱动：虚线流动、已播链段点亮、流光点沿曲线前进。
        /// </summary>
        private void BuildDialogueChain(int rowCount)
        {
            var canvas = new Canvas
            {
                Width = BoardTrackWidth,
                Height = TrackGrid.Height,
                IsHitTestVisible = false,
                Background = new SolidColorBrush(GColors.Transparent),
            };
            _dialogueChain = canvas;
            _chainLinks.Clear();

            var chain = TrackLayoutService.OrderDialogues(Track);
            var accent = AccentColor;
            var idle = new SolidColorBrush(Color.FromArgb(165, accent.R, accent.G, accent.B));
            var hot = new SolidColorBrush(Color.FromArgb(255, 255, 196, 92));

            for (var i = 1; i < chain.Count; i++)
            {
                var prev = chain[i - 1];
                var next = chain[i];

                var dashed = new Microsoft.UI.Xaml.Shapes.Path
                {
                    Stroke = idle,
                    StrokeThickness = 1.6,
                    StrokeDashArray = new DoubleCollection { 5, 4 },
                    IsHitTestVisible = false,
                };
                var glow = new Microsoft.UI.Xaml.Shapes.Path
                {
                    Stroke = hot,
                    StrokeThickness = 3.0,
                    Opacity = 0,
                    IsHitTestVisible = false,
                };
                // 末端箭头：拖动时随曲线切线一起更新
                var arrow = new Polygon { Fill = idle, IsHitTestVisible = false };
                canvas.Children.Add(dashed);
                canvas.Children.Add(glow);
                canvas.Children.Add(arrow);

                var link = new ChainLink
                {
                    Dashed = dashed,
                    Glow = glow,
                    Arrow = arrow,
                    FromClip = prev.Clip,
                };
                _chainLinks.Add(link);
                var (p0, p1, p2, p3) = ChainPoints(prev, next, i);
                ApplyChainGeometry(link, p0, p1, p2, p3);
            }

            // 流光点：外层光晕 + 内核，播放时沿当前链段曲线前进
            _chainHalo = new Ellipse
            {
                Width = 20,
                Height = 20,
                Fill = new SolidColorBrush(Color.FromArgb(90, 255, 196, 92)),
                Opacity = 0,
                IsHitTestVisible = false,
            };
            _chainSpark = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(Color.FromArgb(255, 255, 226, 164)),
                Opacity = 0,
                IsHitTestVisible = false,
            };
            canvas.Children.Add(_chainHalo);
            canvas.Children.Add(_chainSpark);

            Grid.SetRow(canvas, 0);
            Grid.SetRowSpan(canvas, rowCount);
            Grid.SetColumn(canvas, 1);
            TrackGrid.Children.Add(canvas);
        }

        private static PathGeometry CurveGeometry(
            Windows.Foundation.Point p0, Windows.Foundation.Point p1,
            Windows.Foundation.Point p2, Windows.Foundation.Point p3)
        {
            var figure = new PathFigure { StartPoint = p0 };
            figure.Segments.Add(new BezierSegment { Point1 = p1, Point2 = p2, Point3 = p3 });
            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            return geometry;
        }

        /// <summary>按相邻两片段的当前位置计算贝塞尔四个控制点（拖动中随时可重算）。</summary>
        private (Windows.Foundation.Point P0, Windows.Foundation.Point P1,
            Windows.Foundation.Point P2, Windows.Foundation.Point P3) ChainPoints(
            TrackLayoutService.DialogueNode prev, TrackLayoutService.DialogueNode next, int i)
        {
            var laneBandTop = RulerHeight + SceneLaneHeight;
            var p0 = new Windows.Foundation.Point(
                prev.Clip.Start * Pps + ClipWidth(prev.Clip),
                laneBandTop + prev.LaneIndex * LaneHeight + LaneHeight / 2 + LaneFloatOffset(prev.Lane));
            // 短胶囊有最小可视宽度，低缩放时可能反超下一段起点；保证曲线始终朝前
            var p3 = new Windows.Foundation.Point(
                Math.Max(next.Clip.Start * Pps, p0.X + 18),
                laneBandTop + next.LaneIndex * LaneHeight + LaneHeight / 2 + LaneFloatOffset(next.Lane));

            var dx = Math.Max(36, p3.X - p0.X);
            // 水平切线进出：跨泳道自然形成 S 形；同泳道时轻微起伏，避免看起来像直尺线
            var sameLane = Math.Abs(p3.Y - p0.Y) < 1;
            var arc = sameLane ? (i % 2 == 0 ? -12d : 12d) : 0d;
            var p1 = new Windows.Foundation.Point(p0.X + dx * 0.45, p0.Y + arc);
            var p2 = new Windows.Foundation.Point(p3.X - dx * 0.45, p3.Y - arc);
            return (p0, p1, p2, p3);
        }

        /// <summary>原地写入控制点：曲线、高亮层、箭头与特效取点全部同步，不新增 / 销毁图元。</summary>
        private static void ApplyChainGeometry(ChainLink link,
            Windows.Foundation.Point p0, Windows.Foundation.Point p1,
            Windows.Foundation.Point p2, Windows.Foundation.Point p3)
        {
            link.P0 = p0; link.P1 = p1; link.P2 = p2; link.P3 = p3;

            // 整体替换 Data / Points：WinUI 中改 PathFigure 的嵌套属性不保证触发重绘，
            // 赋新几何对象才会让曲线立刻跟着走；Path / Polygon 元素本身保持复用。
            var geo = CurveGeometry(p0, p1, p2, p3);
            var glowGeo = CurveGeometry(p0, p1, p2, p3);
            link.Dashed.Data = geo;
            link.Glow.Data = glowGeo;

            var angle = Math.Atan2(p3.Y - p2.Y, p3.X - p2.X);
            const double size = 6;
            link.Arrow.Points = new PointCollection
            {
                p3,
                new Windows.Foundation.Point(p3.X - size * Math.Cos(angle - 0.45), p3.Y - size * Math.Sin(angle - 0.45)),
                new Windows.Foundation.Point(p3.X - size * Math.Cos(angle + 0.45), p3.Y - size * Math.Sin(angle + 0.45)),
            };
        }

        /// <summary>
        /// 片段拖动 / 拉伸过程中实时重排对话链：重新按时间排序，把新首尾位置写回既有曲线。
        /// 只改几何属性，不重建画布，因此不会打断 Pointer 捕获或重置播放特效。
        /// 片段数量变化（增删）时链段数对不上，交给松手后的 BuildTrack 重建。
        /// </summary>
        private void RefreshDialogueChain()
        {
            if (_dialogueChain is null || _chainLinks.Count == 0) return;
            var chain = TrackLayoutService.OrderDialogues(Track);
            if (chain.Count - 1 != _chainLinks.Count) return;
            for (var i = 1; i < chain.Count; i++)
            {
                var link = _chainLinks[i - 1];
                link.FromClip = chain[i - 1].Clip;   // 顺序可能因拖动而改变，特效按新的链序点亮
                var (p0, p1, p2, p3) = ChainPoints(chain[i - 1], chain[i], i);
                ApplyChainGeometry(link, p0, p1, p2, p3);
            }
        }

        private static Windows.Foundation.Point BezierPoint(ChainLink link, double t)
        {
            var u = 1 - t;
            return new Windows.Foundation.Point(
                u * u * u * link.P0.X + 3 * u * u * t * link.P1.X + 3 * u * t * t * link.P2.X + t * t * t * link.P3.X,
                u * u * u * link.P0.Y + 3 * u * u * t * link.P1.Y + 3 * u * t * t * link.P2.Y + t * t * t * link.P3.Y);
        }

        /// <summary>播放时启动对话链特效：虚线流动、已播链段点亮、流光点沿曲线跟随朗读进度。</summary>
        private void StartChainFx()
        {
            if (_chainFxTimer is null)
            {
                _chainFxTimer = App.DispatcherQueue?.CreateTimer();
                if (_chainFxTimer is not null)
                {
                    _chainFxTimer.Interval = TimeSpan.FromMilliseconds(33);
                    _chainFxTimer.Tick += OnChainFxTick;
                }
            }
            _chainFxPhase = 0;
            _chainActiveClip = null;
            _chainRatio = 0;
            _chainFxTimer?.Start();
        }

        private void StopChainFx()
        {
            _chainFxTimer?.Stop();
            _chainFxPhase = 0;
            _chainActiveClip = null;
            _chainRatio = 0;
            foreach (var link in _chainLinks)
            {
                link.Glow.Opacity = 0;
                link.Dashed.StrokeDashOffset = 0;
            }
            if (_chainSpark is not null) _chainSpark.Opacity = 0;
            if (_chainHalo is not null) _chainHalo.Opacity = 0;
        }

        private void OnChainFxTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
        {
            if (_dialogueChain is null || _chainLinks.Count == 0) return;
            if (!TtsService.Instance.IsActive) { StopChainFx(); return; }
            if (TtsService.Instance.IsPaused) return;   // 暂停时冻结画面

            _chainFxPhase += 1;
            // 虚线沿配音方向持续流动
            foreach (var link in _chainLinks)
                link.Dashed.StrokeDashOffset = -_chainFxPhase * 0.8;

            // 当前朗读片段对应的链段：之前的全部点亮，当前段流光，之后的保持常态。
            // 朗读链尾片段时没有出边曲线，全部链段视为已播完。
            var active = _chainActiveClip is null
                ? -1
                : _chainLinks.FindIndex(l => ReferenceEquals(l.FromClip, _chainActiveClip));
            var atTail = active < 0 && _chainActiveClip is not null;
            for (var i = 0; i < _chainLinks.Count; i++)
                _chainLinks[i].Glow.Opacity = atTail || i < active ? 0.85 : i == active ? 0.35 : 0;

            if (_chainSpark is null || _chainHalo is null) return;
            if (active < 0 || active >= _chainLinks.Count)
            {
                _chainSpark.Opacity = 0;
                _chainHalo.Opacity = 0;
                return;
            }

            var point = BezierPoint(_chainLinks[active], Math.Clamp(_chainRatio, 0, 1));
            var pulse = 1 + 0.22 * Math.Sin(_chainFxPhase * 0.28);
            _chainSpark.Opacity = 1;
            _chainHalo.Opacity = 0.9;
            _chainHalo.Width = _chainHalo.Height = 20 * pulse;
            Canvas.SetLeft(_chainSpark, point.X - 3.5);
            Canvas.SetTop(_chainSpark, point.Y - 3.5);
            Canvas.SetLeft(_chainHalo, point.X - 10 * pulse);
            Canvas.SetTop(_chainHalo, point.Y - 10 * pulse);
        }

        private void BuildEventLinks(List<TrackMark> marks, List<TrackLane> lanes)
        {
            var canvas = new Canvas
            {
                Width = BoardTrackWidth,
                Height = TrackGrid.Height,
                IsHitTestVisible = false,
                Background = new SolidColorBrush(GColors.Transparent),
            };
            _links = canvas;

            // 牵线预览层（置于线索之上，同样不拦截点击）
            var draft = new Canvas
            {
                Width = BoardTrackWidth,
                Height = TrackGrid.Height,
                IsHitTestVisible = false,
                Background = new SolidColorBrush(GColors.Transparent),
            };
            _linkDraft = draft;

            PaintEventLinks(canvas, marks, lanes);

            Grid.SetRow(canvas, 0);
            Grid.SetRowSpan(canvas, TrackGrid.RowDefinitions.Count);
            Grid.SetColumn(canvas, 1);
            TrackGrid.Children.Add(canvas);

            Grid.SetRow(draft, 0);
            Grid.SetRowSpan(draft, TrackGrid.RowDefinitions.Count);
            Grid.SetColumn(draft, 1);
            TrackGrid.Children.Add(draft);
        }

        /// <summary>把「事件 → 对话片段」关联虚线画进指定画布（构建与拖动刷新共用）。</summary>
        private void PaintEventLinks(Canvas canvas, List<TrackMark> marks, List<TrackLane> lanes)
        {
            var laneBandTop = RulerHeight + SceneLaneHeight;
            foreach (var mark in marks)
            {
                var evt = ViewModel.TimelineEvents.FirstOrDefault(e => e.Id == mark.RefId);
                if (evt is null) continue;
                var color = HexColor(evt.Color);
                var brush = new SolidColorBrush(Color.FromArgb(150, color.R, color.G, color.B));

                // 起点 = 事件框上缘的触点（与 BuildLinkPort 中的 _linkFrom 一致）
                var left = mark.Start * Pps;
                var width = Math.Max(MinEventWidth, mark.Dur * Pps);
                var sx = left + width / 2;
                var sy = laneBandTop + lanes.Count * LaneHeight
                    + (_eventClipTops.TryGetValue(mark, out var top) ? top : EventClipTop);
                var from = new Windows.Foundation.Point(sx, sy);

                foreach (var (clip, laneIndex) in ResolveLinkedClips(mark, evt, lanes))
                {
                    // 终点取片段的视觉中心（含最小宽度兜底），与 HitClipAt 的命中范围一致
                    var ex = clip.Start * Pps + ClipWidth(clip) / 2;
                    var ey = laneBandTop + laneIndex * LaneHeight + LaneHeight / 2
                        + LaneFloatOffset(lanes[laneIndex]);

                    DrawDashedCurve(canvas, from, new Windows.Foundation.Point(ex, ey), brush);
                    var dot = new Ellipse
                    {
                        Width = 6,
                        Height = 6,
                        Fill = brush,
                        IsHitTestVisible = false,
                    };
                    Canvas.SetLeft(dot, ex - 3);
                    Canvas.SetTop(dot, ey - 3);
                    canvas.Children.Add(dot);
                }
            }
        }

        /// <summary>
        /// 片段 / 事件框拖动或拉伸时，两类连线一起跟随：对话链原地改控制点，
        /// 事件关联虚线按当前落点重画（该层不参与命中测试，清空重画不影响指针捕获）。
        /// </summary>
        private void RefreshTrackCurves()
        {
            RefreshDialogueChain();
            if (_links is null) return;
            var marks = Track.Events
                .Where(m => ViewModel.TimelineEvents.Any(e => e.Id == m.RefId)).ToList();
            _links.Children.Clear();
            PaintEventLinks(_links, marks, Track.Lanes);
        }

        /// <summary>三次贝塞尔虚线：采样后按 7px 实 / 5px 虚 分段绘制（避免依赖 StrokeDashArray）。</summary>
        private static void DrawDashedCurve(
            Canvas canvas,
            Windows.Foundation.Point from,
            Windows.Foundation.Point to,
            Brush brush)
        {
            var c1 = new Windows.Foundation.Point(from.X + (to.X - from.X) * 0.5, from.Y);
            var c2 = new Windows.Foundation.Point(from.X + (to.X - from.X) * 0.5, to.Y);

            const int steps = 32;
            var pts = new List<Windows.Foundation.Point>();
            for (var i = 0; i <= steps; i++)
            {
                var t = i / (double)steps;
                var mt = 1 - t;
                pts.Add(new Windows.Foundation.Point(
                    mt * mt * mt * from.X + 3 * mt * mt * t * c1.X + 3 * mt * t * t * c2.X + t * t * t * to.X,
                    mt * mt * mt * from.Y + 3 * mt * mt * t * c1.Y + 3 * mt * t * t * c2.Y + t * t * t * to.Y));
            }

            const double dash = 7;
            const double gap = 5;
            var on = true;
            var acc = 0.0;
            for (var i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1];
                var b = pts[i];
                var len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                if (on && len > 0)
                {
                    canvas.Children.Add(new Line
                    {
                        X1 = a.X,
                        Y1 = a.Y,
                        X2 = b.X,
                        Y2 = b.Y,
                        Stroke = brush,
                        StrokeThickness = 1.4,
                        IsHitTestVisible = false,
                    });
                }
                acc += len;
                if (on && acc >= dash)
                {
                    on = false;
                    acc = 0;
                }
                else if (!on && acc >= gap)
                {
                    on = true;
                    acc = 0;
                }
            }
        }

        // ———— 空白抓手区（与事件轨道分割） ————

        /// <summary>按下位置是否落在独立空白抓手区（含左侧头列）。</summary>
        private static bool IsPanArea(DependencyObject? source)
        {
            while (source is not null)
            {
                if (source is FrameworkElement { Tag: string tag } && tag == PanAreaTag) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        /// <summary>事件轨道固定高度：按事件时间重叠层数估算，至少容纳一条事件标注。</summary>
        private double EventTrackHeightFor(List<TrackMark> marks)
        {
            var minDur = MinEventWidth / Pps;
            var gap = 6 / Math.Max(Pps, 1);
            var ends = new List<double>();
            foreach (var mark in marks.OrderBy(m => m.Start))
            {
                var start = mark.Start;
                var end = start + Math.Max(mark.Dur, minDur) + gap;
                var layer = ends.FindIndex(e => e <= start);
                if (layer < 0) ends.Add(end);
                else ends[layer] = end;
            }
            var layers = Math.Max(1, ends.Count);
            return Math.Max(EventTrackFixedHeight, layers * (EventClipHeight + 6) + EventClipTop + 10);
        }

        /// <summary>
        /// 事件轨道下方独立的一整行空白区：顶部分隔线 + 手型光标；
        /// 只有这里按住鼠标会拖动画布，其余区域保持原有编辑 / 框选交互。
        /// </summary>
        private void BuildPanArea(int row)
        {
            var split = Res("WenshuStrokeStrongBrush");

            var head = new CursorGrid
            {
                Tag = PanAreaTag,
                Background = Res("WenshuPaneBrush"),
                BorderBrush = split,
                BorderThickness = new Thickness(0, 2, 1, 1),
                PointerCursor = HandCursor,
            };
            ToolTipService.SetToolTip(head, "空白区域：按住鼠标可拖动画布");
            Grid.SetRow(head, row);
            Grid.SetColumn(head, 0);
            TrackGrid.Children.Add(head);
            AttachPan(head);

            var area = new CursorGrid
            {
                Tag = PanAreaTag,
                Width = BoardTrackWidth,
                Background = new SolidColorBrush(GColors.Transparent),
                BorderBrush = split,
                BorderThickness = new Thickness(0, 2, 0, 0),
                PointerCursor = HandCursor,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            ToolTipService.SetToolTip(area, "空白区域：按住鼠标可拖动画布");
            Grid.SetRow(area, row);
            Grid.SetColumn(area, 1);
            TrackGrid.Children.Add(area);
            AttachPan(area);
        }

        /// <summary>给空白区两块（头列 / 画布列）挂上直接拖动画布的抓手交互。</summary>
        private void AttachPan(FrameworkElement layer)
        {
            layer.PointerPressed += (_, e) =>
            {
                if (_panning) return;
                if (!e.GetCurrentPoint(layer).Properties.IsLeftButtonPressed) return;
                var window = e.GetCurrentPoint(null).Position;
                _panStartX = window.X;
                _panStartY = window.Y;
                _panStartOffset = TrackScroll.HorizontalOffset;
                _panStartOffsetY = TrackScroll.VerticalOffset;
                _panPointerId = e.Pointer.PointerId;
                _panning = true;
                layer.CapturePointer(e.Pointer);
                e.Handled = true;
            };
            layer.PointerMoved += (_, e) =>
            {
                if (!_panning || e.Pointer.PointerId != _panPointerId) return;
                var window = e.GetCurrentPoint(null).Position;
                var maxX = Math.Max(0, TrackScroll.ExtentWidth - TrackScroll.ViewportWidth);
                var maxY = Math.Max(0, TrackScroll.ExtentHeight - TrackScroll.ViewportHeight);
                TrackScroll.ChangeView(
                    Math.Clamp(_panStartOffset - (window.X - _panStartX), 0, maxX),
                    Math.Clamp(_panStartOffsetY - (window.Y - _panStartY), 0, maxY),
                    TrackScroll.ZoomFactor,
                    disableAnimation: true);
                e.Handled = true;
            };
            void Finish(PointerRoutedEventArgs e)
            {
                if (!_panning || e.Pointer.PointerId != _panPointerId) return;
                _panning = false;
                if (layer.PointerCaptures.Any(p => p.PointerId == e.Pointer.PointerId))
                    layer.ReleasePointerCapture(e.Pointer);
                e.Handled = true;
            }
            layer.PointerReleased += (_, e) => Finish(e);
            layer.PointerCanceled += (_, e) => Finish(e);
        }

        // ———— 本章配音控制台 / 双波形泳道 ————

        /// <summary>当前同步的场景：由单击场景带上的场景块设定，默认取本章第一个场景。</summary>
        private Scene? CurrentBgmScene => _bgmSceneId is { } id
            ? ViewModel.Scenes.FirstOrDefault(s => s.Id == id)
            : null;

        /// <summary>控制台初始化：绑定波形裁剪、订阅后台预制进度、启动本章配音预制。</summary>
        private void InitBgmConsole()
        {
            BgmWavePlayed.Clip = _bgmWaveClip;
            DialogueWavePlayed.Clip = _dialogueWaveClip;
            ViewModel.ChapterScenes.CollectionChanged += (_, _) => RefreshBgmConsoleScenes();
            ChapterVoiceService.Changed += OnChapterVoiceChanged;
            VoiceVolumeSlider.Value = TtsService.Instance.Volume * 100;
            VoiceVolumeText.Text = $"{VoiceVolumeSlider.Value:0}%";
            RefreshBgmConsoleScenes();
            RefreshDialogueWave();
            PrepareChapterVoice();
        }

        /// <summary>后台预制有进展：切回 UI 线程，用真实音频包络重绘对话波形并刷新状态。</summary>
        private void OnChapterVoiceChanged()
        {
            // 后台线程触发：一律切回 UI 线程，避免直接触碰控件
            if (App.DispatcherQueue is { } dq) dq.TryEnqueue(ApplyChapterVoice);
        }

        private DateTimeOffset _lastVoiceWaveRefresh = DateTimeOffset.MinValue;

        private void ApplyChapterVoice()
        {
            UpdateVoiceState();
            // 后台每完成一段都会回调：生成期间对整条波形重绘节流（大工程一次全量重建不便宜），完成时必然刷新
            if (ChapterVoiceService.IsBuilding
                && DateTimeOffset.UtcNow - _lastVoiceWaveRefresh < TimeSpan.FromMilliseconds(800))
                return;
            _lastVoiceWaveRefresh = DateTimeOffset.UtcNow;
            DrawDialogueWave();
            UpdateDialogueWaveProgress();
            if (!ChapterVoiceService.IsBuilding) RedrawClipMiniWaves();
        }

        /// <summary>片段音色：旁白 / 未绑定走旁白音色，角色按人物分配（试听、预制、波形同源）。</summary>
        private string VoiceFor(TrackLane lane, TrackClip clip)
        {
            if (clip.Type == "旁白" || lane.Unbound || lane.CharId == Guid.Empty)
                return VoiceCatalog.NarratorVoice;
            var character = ViewModel.Characters.FirstOrDefault(c => c.Id == lane.CharId);
            return character is null ? VoiceCatalog.NarratorVoice : VoiceCatalog.ResolveVoice(character);
        }

        /// <summary>按对话链汇总本章台词与音色，交给后台预制服务。</summary>
        private void PrepareChapterVoice()
        {
            _voicePlan = TrackLayoutService.OrderDialogues(Track)
                .Where(n => !string.IsNullOrWhiteSpace(n.Clip.Text))
                .Select(n => (n.Clip.Text, Voice: VoiceFor(n.Lane, n.Clip)))
                .ToList();
            ChapterVoiceService.Prepare(_voicePlan);
            UpdateVoiceState();
        }

        private void UpdateVoiceState() => VoiceStateText.Text = ChapterVoiceService.Status;

        private void OnVoiceVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            VoiceVolumeText.Text = $"{e.NewValue:0}%";
            TtsService.Instance.Volume = Math.Clamp(e.NewValue / 100, 0, 1);
        }

        /// <summary>章节切换 / 场景增删后尽量保留当前同步的场景，失效时回退到本章场景。</summary>
        private void RefreshBgmConsoleScenes()
        {
            var marks = ViewModel.CurrentChapter?.Track?.Scenes;
            var current = CurrentBgmScene;
            var inChapter = current is not null
                && (ViewModel.ChapterScenes.Any(s => s.Id == current.Id)
                    || (marks?.Any(m => m.RefId == current.Id) ?? false));
            if (!inChapter)
                _bgmSceneId = ViewModel.ChapterScenes.FirstOrDefault()?.Id
                    ?? marks?.FirstOrDefault()?.RefId;
            RefreshBgmWave();
        }

        /// <summary>单击场景带上的场景块：同步控制台并试听该场景 BGM。</summary>
        private void SelectBgmScene(Scene scene)
        {
            _bgmSceneId = scene.Id;
            RefreshBgmWave();
            // BGM 试听完全独立：单击场景块总是按当前场景配置试听，不受朗读播放影响
            var svc = BgmService.Instance;
            if (svc.IsPlaying && svc.CurrentName == scene.Name) return;
            if (BgmCatalog.Find(scene.BgmId) is not { } track) { svc.Stop(); return; }
            svc.Play(track, scene.Name, scene.BgmVolume, scene.BgmLoop, scene.BgmFade);
            // 不重建轨道：避免打断场景块的双击编辑 / 拖动
        }

        // ———— BGM 波形图：按场景时间铺在章节时间轴上 ————

        /// <summary>
        /// BGM 与人物对话共用 0..TrackSeconds 时间轴：只在场景标注 [Start, Start+Dur]
        /// 区间内循环铺放该场景曲目的真实 PCM 包络，区间外留空，起止严格对齐场景设置。
        /// </summary>
        private void RefreshBgmWave()
        {
            var duration = TrackSeconds;
            _bgmWaveDuration = duration;
            var wave = new double[WaveBuckets];

            void Fill(Scene scene, BgmTrack track, double from, double to, double startSeconds)
            {
                var env = BgmService.RenderWaveform(track, 256);
                var loop = BgmService.LoopSeconds(track);
                if (env.Length == 0 || loop <= 0 || to <= from) return;
                var gain = 0.35 + 0.65 * Math.Clamp(scene.BgmVolume, 0, 1);
                for (var i = 0; i < wave.Length; i++)
                {
                    var t = (double)i / wave.Length;
                    if (t < from || t >= to) continue;
                    var phase = (t * duration - startSeconds) / loop;
                    phase -= Math.Floor(phase);
                    var idx = Math.Min(env.Length - 1, (int)(phase * env.Length));
                    wave[i] = Math.Max(wave[i], env[idx] * gain);
                }
            }

            var marks = Track.Scenes
                .Where(m => ViewModel.Scenes.Any(s => s.Id == m.RefId))
                .ToList();
            var any = false;
            foreach (var mark in marks)
            {
                var scene = ViewModel.Scenes.FirstOrDefault(s => s.Id == mark.RefId);
                var track = BgmCatalog.Find(scene?.BgmId);
                if (scene is null || track is null) continue;
                Fill(scene, track,
                    Math.Clamp(mark.Start / duration, 0, 1),
                    Math.Clamp((mark.Start + mark.Dur) / duration, 0, 1),
                    mark.Start);
                any = true;
            }
            // 轨道上没有任何场景标注时沿用导出逻辑：本章第一个配乐场景整章铺底
            if (marks.Count == 0)
            {
                var scene = ViewModel.ChapterScenes.FirstOrDefault(s => BgmCatalog.Find(s.BgmId) is not null);
                if (scene is not null && BgmCatalog.Find(scene.BgmId) is { } bgm)
                {
                    Fill(scene, bgm, 0, 1, 0);
                    any = true;
                }
            }

            _bgmWave = wave;
            BgmWaveHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            DrawBgmWave();
            UpdateBgmWaveProgress();
        }

        /// <summary>往胶囊底层铺一段语音波形：后台预制完成前是淡占位，完成后为真实音频包络。</summary>
        private static void FillMiniWave(Canvas layer, string text, string voice, double width, double height)
        {
            layer.Children.Clear();
            if (width <= 0 || height <= 0) return;
            var env = ChapterVoiceService.Envelope(text, voice, Math.Clamp((int)(width / 3.2), 12, 64));
            var slot = width / env.Length;
            var barW = Math.Clamp(slot * 0.55, 0.8, 2.0);
            var half = height / 2;
            var geometry = new PathGeometry { FillRule = FillRule.Nonzero };
            for (var i = 0; i < env.Length; i++)
            {
                var amp = Math.Max(0.6, env[i] * half * 0.86);
                AddBarFigure(geometry, i * slot + (slot - barW) / 2, barW, amp, half);
            }
            layer.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
            {
                Data = geometry,
                Fill = new SolidColorBrush(GColors.White),
            });
        }

        /// <summary>一根上下镜像细柱的矩形轮廓（以 mid 为中线，整条泳道的柱合并进同一个 Path）。</summary>
        private static void AddBarFigure(PathGeometry geometry, double x, double width, double amp, double mid)
        {
            var figure = new PathFigure
            {
                StartPoint = new Windows.Foundation.Point(x, mid - amp),
                IsClosed = true,
            };
            figure.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(x + width, mid - amp) });
            figure.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(x + width, mid + amp) });
            figure.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(x, mid + amp) });
            geometry.Figures.Add(figure);
        }

        /// <summary>后台预制全部完成后，把已画出的胶囊占位波形原地换成真实音频波形。</summary>
        private void RedrawClipMiniWaves()
        {
            foreach (var (clip, entry) in _clipMiniWaves)
                FillMiniWave(entry.Layer, clip.Text, entry.Voice, entry.Width, LaneHeight - 14);
        }

        /// <summary>
        /// 上下镜像细柱按画刷分组合并成少量 Path。真实工程单章可达数百段台词，
        /// 逐柱创建 Rectangle 会生成几万个 UI 元素直接把界面卡死；合并后整条泳道只有几个元素，
        /// played 层仍靠 Clip 露出已播部分，渐隐渐变按各 Path 自身包围盒映射。
        /// </summary>
        private static void DrawWaveBars(Canvas idle, Canvas played, IReadOnlyList<WaveBar> bars, double height)
        {
            idle.Children.Clear();
            played.Children.Clear();
            if (height <= 0 || bars.Count == 0) return;
            DrawWaveLayer(idle, bars, b => b.Idle, height);
            DrawWaveLayer(played, bars, b => b.Played, height);
        }

        /// <summary>同一画刷的柱并入一个 PathGeometry，一个画刷一个 Path 元素。</summary>
        private static void DrawWaveLayer(Canvas canvas, IReadOnlyList<WaveBar> bars, Func<WaveBar, Brush> pick, double height)
        {
            var mid = height / 2;
            foreach (var group in bars.GroupBy(pick))
            {
                var geometry = new PathGeometry { FillRule = FillRule.Nonzero };
                foreach (var bar in group)
                {
                    var amp = Math.Max(0.8, bar.Amp * height * 0.44);
                    AddBarFigure(geometry, bar.X, bar.Width, amp, mid);
                }
                canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = geometry, Fill = group.Key });
            }
        }

        /// <summary>中间实、上下透明的垂直渐变：让细柱呈丝带质感，而不是生硬的等高栅栏。</summary>
        private static Brush FadeBrush(Color core, double opacity)
        {
            var alpha = (byte)Math.Clamp(opacity * 255, 0, 255);
            var brush = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(0, 1),
            };
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, core.R, core.G, core.B), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, core.R, core.G, core.B), Offset = 0.5 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, core.R, core.G, core.B), Offset = 1 });
            return brush;
        }

        /// <summary>BGM 波形：高密度包络铺满整条泳道。</summary>
        private void DrawBgmWave()
        {
            var w = BgmWaveCanvas.ActualWidth;
            var h = BgmWaveCanvas.ActualHeight;
            if (w <= 0 || h <= 0 || _bgmWave.Length == 0)
            {
                BgmWaveCanvas.Children.Clear();
                BgmWavePlayed.Children.Clear();
                return;
            }
            var slot = w / _bgmWave.Length;
            var barW = Math.Clamp(slot * 0.66, 1.0, 2.6);
            var idle = FadeBrush(((SolidColorBrush)Res("WenshuStrokeStrongBrush")).Color, 0.9);
            var on = FadeBrush(AccentColor, 1.0);
            var bars = new List<WaveBar>(_bgmWave.Length);
            for (var i = 0; i < _bgmWave.Length; i++)
                bars.Add(new WaveBar(i * slot + (slot - barW) / 2, barW, _bgmWave[i], idle, on));
            DrawWaveBars(BgmWaveCanvas, BgmWavePlayed, bars, h);
        }

        // ———— 人物对话波形 ————

        /// <summary>轨道数据变化后重建对话波形与播放进度。</summary>
        private void RefreshDialogueWave()
        {
            DrawDialogueWave();
            UpdateDialogueWaveProgress();
        }

        /// <summary>
        /// 按对话链把每段台词铺到整章时间轴上：每段用角色色，顶部细带标出片段区间，
        /// 波形由台词的确定性语音包络生成，播放头随朗读进度点亮已播部分。
        /// </summary>
        private void DrawDialogueWave()
        {
            DialogueWaveCanvas.Children.Clear();
            DialogueWavePlayed.Children.Clear();
            DialogueWaveBands.Children.Clear();
            _clipSpeaker.Clear();
            var w = DialogueWaveCanvas.ActualWidth;
            var h = DialogueWaveCanvas.ActualHeight;
            var duration = TrackSeconds;
            _dialogueWaveDuration = duration;
            if (w <= 0 || h <= 0 || duration <= 0) return;

            var idleCache = new Dictionary<(Color Color, bool Ready), Brush>();
            var onCache = new Dictionary<Color, Brush>();
            var bars = new List<WaveBar>();
            foreach (var node in TrackLayoutService.OrderDialogues(Track))
            {
                var clip = node.Clip;
                if (string.IsNullOrWhiteSpace(clip.Text)) continue;
                var lane = node.Lane;
                var character = !lane.Unbound
                    ? ViewModel.Characters.FirstOrDefault(c => c.Id == lane.CharId)
                    : null;
                _clipSpeaker[clip] = character?.Name
                    ?? (clip.Type == "旁白" ? "旁白" : "未绑定人物");
                var color = HexColor(!lane.Unbound && lane.Color.Length > 0 ? lane.Color : "#8A94A6");
                var voice = VoiceFor(lane, clip);
                var ready = ChapterVoiceService.IsReady(clip.Text, voice);
                if (!idleCache.TryGetValue((color, ready), out var idle))
                {
                    idle = FadeBrush(color, ready ? 0.6 : 0.22);
                    idleCache[(color, ready)] = idle;
                }
                if (!onCache.TryGetValue(color, out var on))
                {
                    on = FadeBrush(color, 1.0);
                    onCache[color] = on;
                }

                var x0 = clip.Start / duration * w;
                var x1 = Math.Min(w, (clip.Start + clip.Dur) / duration * w);
                var span = x1 - x0;
                if (span < 2) continue;
                var env = ChapterVoiceService.Envelope(clip.Text, voice, Math.Clamp((int)(span / 2.2), 6, 80));
                var slot = span / env.Length;
                var barW = Math.Clamp(slot * 0.62, 1.0, 2.4);
                for (var i = 0; i < env.Length; i++)
                    bars.Add(new WaveBar(x0 + i * slot + (slot - barW) / 2, barW, env[i], idle, on));

                var band = new Rectangle
                {
                    Width = Math.Max(2, span - 2),
                    Height = 2.5,
                    RadiusX = 1,
                    RadiusY = 1,
                    Fill = new SolidColorBrush(Color.FromArgb(130, color.R, color.G, color.B)),
                };
                Canvas.SetLeft(band, x0 + 1);
                Canvas.SetTop(band, 3);
                DialogueWaveBands.Children.Add(band);
            }
            DrawWaveBars(DialogueWaveCanvas, DialogueWavePlayed, bars, h);
            DialogueWaveHint.Visibility = bars.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>朗读 / 拖动播放头时按时间比例推进对话波形的高亮与播放头。</summary>
        private void UpdateDialogueWaveProgress()
        {
            var w = DialogueWaveCanvas.ActualWidth;
            var h = DialogueWaveCanvas.ActualHeight;
            var duration = _dialogueWaveDuration;
            var tts = TtsService.Instance;
            var playing = tts.IsActive;
            var ratio = duration > 0 ? Math.Clamp(_playheadTime / duration, 0, 1) : 0;
            var x = ratio * w;
            _dialogueWaveClip.Rect = new Windows.Foundation.Rect(0, 0, x, h);
            DialogueWaveHead.Height = h;
            Canvas.SetLeft(DialogueWaveHead, x);
            DialogueWaveHead.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
            var speaker = playing && _chainActiveClip is not null
                          && _clipSpeaker.TryGetValue(_chainActiveClip, out var name)
                ? name + " · " : "";
            var state = playing ? (tts.IsPaused ? "暂停" : "朗读中") : "未播放";
            DialogueTimeText.Text = $"{speaker}{state} · {BgmClock(_playheadTime)} / {BgmClock(duration)}";
        }

        private void OnDialogueWaveSizeChanged(object sender, SizeChangedEventArgs e) => RefreshDialogueWave();

        /// <summary>点击人物对话波形：从该时间点起按顺序朗读（与「从此处播放」一致）。</summary>
        private void OnDialogueWaveTapped(object sender, TappedRoutedEventArgs e)
        {
            var w = DialogueWaveCanvas.ActualWidth;
            if (w <= 0) return;
            var ratio = Math.Clamp(e.GetPosition(DialogueWaveCanvas).X / w, 0, 1);
            PlayTrackFrom(ratio * TrackSeconds);
        }

        /// <summary>BGM 与对白共用播放头：按章节时间轴比例推进，不再按 BGM 循环段独立计时。</summary>
        private void UpdateBgmWaveProgress()
        {
            var w = BgmWaveCanvas.ActualWidth;
            var h = BgmWaveCanvas.ActualHeight;
            var duration = _bgmWaveDuration;
            var ratio = duration > 0 ? Math.Clamp(_playheadTime / duration, 0, 1) : 0;
            var x = ratio * w;
            _bgmWaveClip.Rect = new Windows.Foundation.Rect(0, 0, x, h);
            BgmWaveHead.Height = h;
            Canvas.SetLeft(BgmWaveHead, x);
            BgmWaveHead.Visibility = TtsService.Instance.IsActive ? Visibility.Visible : Visibility.Collapsed;
            BgmTimeText.Text = $"{BgmClock(_playheadTime)} / {BgmClock(duration)}";
        }

        /// <summary>点击 BGM 波形：把播放头定位到该时间点（与对白波形同一时间轴）。</summary>
        private void OnBgmWaveTapped(object sender, TappedRoutedEventArgs e)
        {
            var w = BgmWaveCanvas.ActualWidth;
            if (w <= 0) return;
            var ratio = Math.Clamp(e.GetPosition(BgmWaveCanvas).X / w, 0, 1);
            _playheadTime = ratio * TrackSeconds;
            _playheadUserMoved = true;
            UpdatePlayhead();
        }

        private void OnBgmWaveSizeChanged(object sender, SizeChangedEventArgs e)
        {
            DrawBgmWave();
            UpdateBgmWaveProgress();
        }

        private static string BgmClock(double seconds) =>
            TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"m\:ss");

        /// <summary>
        /// 下方空白抓手区保持完全干净：跨行覆盖层（场景虚线 / 单位分割线 / 播放头 / 插入线 /
        /// 框选色带 / 对话链 / 事件牵线 / 播放头命中区）统一裁剪到内容区底部，
        /// 线条与命中区域都不再进入专供拖动画布的空白区。
        /// </summary>
        private void ClipOverlayLayersToBody(double bodyHeight)
        {
            foreach (var layer in new UIElement?[] { _overlay, _links, _linkDraft, _dialogueChain, _playheadHit })
            {
                if (layer is null) continue;
                layer.Clip = new RectangleGeometry
                {
                    Rect = new Windows.Foundation.Rect(0, 0, BoardTrackWidth, bodyHeight),
                };
            }
        }

        // ———— 覆盖层：场景分割线 + 播放头 ————

        private void BuildOverlay(int rowCount, double totalHeight, List<TrackMark> scenes)
        {
            var overlay = new Canvas
            {
                Width = BoardTrackWidth,
                Height = totalHeight,
                IsHitTestVisible = false,
                Background = new SolidColorBrush(GColors.Transparent),
            };
            _overlay = overlay;

            // 10 秒一格的单位分割线：贯穿全画布，右侧尚未放置场景的空白区同样分格，
            // 与标尺每 10 秒的主刻度对齐，让「场景以 10 秒为单位」看得见
            var unitBrush = Res("WenshuStrokeStrongBrush");
            for (var s = SceneUnitSeconds; s <= TrackSeconds; s += SceneUnitSeconds)
            {
                var x = s * Pps;
                overlay.Children.Add(new Line
                {
                    X1 = x,
                    X2 = x,
                    Y1 = RulerHeight,
                    Y2 = totalHeight,
                    Stroke = unitBrush,
                    StrokeThickness = 1,
                    Opacity = 0.55,
                    IsHitTestVisible = false,
                });
            }

            // 场景区间的起点与右边界各一条彩色虚线（虚线以短线段模拟，避免依赖 StrokeDashArray）。
            // 首尾相接时右边界恰是下一场景起点，按位置去重，避免两条不同色虚线叠成混色
            var drawn = new HashSet<double>();
            foreach (var mark in scenes.OrderBy(m => m.Start))
            {
                var scene = ViewModel.Scenes.FirstOrDefault(s => s.Id == mark.RefId);
                var color = HexColor(scene?.Color);
                var brush = new SolidColorBrush(Color.FromArgb(120, color.R, color.G, color.B));
                foreach (var x in new[] { mark.Start * Pps, (mark.Start + mark.Dur) * Pps })
                {
                    if (x > TrackWidth || !drawn.Add(Math.Round(x, 1))) continue;
                    for (var y = RulerHeight; y < totalHeight; y += 12)
                    {
                        overlay.Children.Add(new Line
                        {
                            X1 = x,
                            X2 = x,
                            Y1 = y,
                            Y2 = Math.Min(y + 7, totalHeight),
                            Stroke = brush,
                            StrokeThickness = 1.5,
                            IsHitTestVisible = false,
                        });
                    }
                }
            }

            // 从第二个场景起在顶部加圆点标记
            foreach (var mark in scenes.Skip(1))
            {
                var scene = ViewModel.Scenes.FirstOrDefault(s => s.Id == mark.RefId);
                var color = HexColor(scene?.Color);
                var dot = new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = new SolidColorBrush(color),
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(dot, mark.Start * Pps - 3.5);
                Canvas.SetTop(dot, RulerHeight + 5);
                overlay.Children.Add(dot);
            }

            _playhead = new Rectangle
            {
                Width = 2,
                Height = totalHeight,
                Fill = new SolidColorBrush(Color.FromArgb(255, 255, 59, 48)),
                IsHitTestVisible = false,
            };
            Canvas.SetTop(_playhead, 0);
            overlay.Children.Add(_playhead);

            _playheadMarker = new TextBlock
            {
                Text = "▼",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 59, 48)),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed, // 标尺顶部改用抓握把手
            };
            Canvas.SetTop(_playheadMarker, -3);
            overlay.Children.Add(_playheadMarker);

            // 选区色带：按住空白处拖出一段时间区间，右键可整段删除
            _selectionRect = new Rectangle
            {
                Height = totalHeight,
                Fill = new SolidColorBrush(Color.FromArgb(55, 0, 102, 192)),
                Stroke = Res("WenshuAccentBrush"),
                StrokeThickness = 1,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
            };
            Canvas.SetTop(_selectionRect, 0);
            overlay.Children.Add(_selectionRect);

            // 插入点竖线（主题色虚线，与红色播放头区分）：点击空白处标记「插入时间段」位置
            _insertLine = new Line
            {
                X1 = 0,
                X2 = 0,
                Y1 = 0,
                Y2 = totalHeight,
                StrokeThickness = 1.5,
                Stroke = Res("WenshuAccentBrush"),
                StrokeDashArray = new DoubleCollection { 4, 3 },
                IsHitTestVisible = false,
            };
            overlay.Children.Add(_insertLine);

            Grid.SetRow(overlay, 0);
            Grid.SetRowSpan(overlay, rowCount);
            Grid.SetColumn(overlay, 1);
            TrackGrid.Children.Add(overlay);

            // 播放头拖动命中区（14px 宽，随播放头移动）；悬停显示手型光标
            _playheadHit = new CursorGrid
            {
                Width = 14,
                Height = totalHeight,
                HorizontalAlignment = HorizontalAlignment.Left,
                RenderTransform = new TranslateTransform(),
                Background = new SolidColorBrush(GColors.Transparent),
                PointerCursor = HandCursor,
                Tag = TrackContentTag,
            };
            _playheadHit.PointerPressed += OnPlayheadPressed;
            _playheadHit.PointerMoved += OnPlayheadMoved;
            _playheadHit.PointerReleased += OnPlayheadReleased;
            _playheadHit.PointerCanceled += OnPlayheadReleased;
            // 标尺上的抓握把手：随命中层一起移动，点住把手即可拖动播放头
            var grip = new Border
            {
                Width = 12,
                Height = 12,
                Margin = new Thickness(0, 3, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                CornerRadius = new CornerRadius(2),
                Background = Res("WenshuAccentBrush"),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = "⋮",
                    FontSize = 10,
                    LineHeight = 12,
                    Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            _playheadHit.Children.Add(grip);
            // 14px 命中层盖在场景带上，转发右键以免这一小段无法添加场景
            _playheadHit.RightTapped += (_, e) =>
            {
                var pos = e.GetPosition(_playheadHit);
                if (pos.Y < RulerHeight || pos.Y >= RulerHeight + SceneLaneHeight) return;
                var at = ClampTime((e.GetPosition(TrackGrid).X - HeaderWidth) / Pps);
                ShowSceneLaneMenu(_playheadHit, pos, at);
                e.Handled = true;
            };
            Grid.SetRow(_playheadHit, 0);
            Grid.SetRowSpan(_playheadHit, rowCount);
            Grid.SetColumn(_playheadHit, 1);
            TrackGrid.Children.Add(_playheadHit);
            UpdatePlayhead();
            UpdateInsertLine();
            UpdateSelectionRect();
        }

        // ———— 片段操作 ————

        private async Task EditClipDialogAsync(TrackClip clip)
        {
            var text = new TextBox
            {
                PlaceholderText = "台词 / 旁白文本…",
                AcceptsReturn = true,
                Height = 110,
                TextWrapping = TextWrapping.Wrap,
                Text = clip.Text,
            };
            var types = new[] { "对话", "旁白", "出场" };
            var type = new ComboBox
            {
                ItemsSource = types,
                SelectedItem = types.Contains(clip.Type) ? clip.Type : "对话",
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var start = new NumberBox
            {
                Header = "起始（秒）",
                Value = clip.Start,
                Minimum = 0,
                Maximum = TrackSeconds,
            };
            var durInfo = new TextBlock
            {
                FontSize = 12,
                Foreground = Res("WenshuInkTertiaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };

            void RefreshDurInfo()
            {
                var seconds = TrackLayoutService.SpeechSeconds(text.Text);
                durInfo.Text = seconds > 0
                    ? $"时长按 1 秒 3 字自动折算：{seconds:0.0} 秒（{TrackLayoutService.SpeechCharCount(text.Text)} 字）"
                    : "填写台词后按 1 秒 3 字自动折算时长";
            }
            text.TextChanged += (_, _) => RefreshDurInfo();
            RefreshDurInfo();

            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(text);
            panel.Children.Add(type);
            panel.Children.Add(start);
            panel.Children.Add(durInfo);

            var dialog = new ContentDialog
            {
                Title = "编辑片段",
                PrimaryButtonText = "保存",
                SecondaryButtonText = "删除片段",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = panel,
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Secondary)
            {
                foreach (var lane in Track.Lanes) lane.Clips.Remove(clip);
                if (_selectedClip == clip)
                {
                    _selectedClip = null;
                    _selectedLane = null;
                }
            }
            else if (result == ContentDialogResult.Primary)
            {
                var newText = text.Text.Trim();
                var newType = type.SelectedItem as string ?? clip.Type;
                var contentChanged = clip.Text != newText || clip.Type != newType;
                clip.Text = newText;
                clip.Type = newType;
                clip.Label = newType;
                clip.Start = ClampTime(start.Value);
                if (contentChanged) clip.DurManual = false;    // 内容变更即重新按字数折算
                if (!clip.DurManual && !TrackLayoutService.ApplySpeechDuration(clip) && newText.Length == 0)
                    clip.Dur = DefaultClipDur;                 // 空台词恢复占位时长
                EnsureTrackSecondsFor(clip);
            }
            else
            {
                return;
            }
            ViewModel.SaveStatus = "未保存";
            BuildTrack();
        }

        /// <summary>在播放头位置插入对话片段到选中泳道（无选中则用第一条可用轨道）。</summary>
        public async void InsertDialogue()
        {
            if (ViewModel.CurrentChapter is null)
            {
                ViewModel.TtsStatus = "请先在左侧选择或新建一个章节";
                return;
            }
            var lane = _selectedLane is { Unbound: false } selected
                ? selected
                : Track.Lanes.FirstOrDefault(l => !l.Unbound);
            if (lane is null)
            {
                ViewModel.TtsStatus = "还没有人物轨道 · 从右侧人物池拖入人物即可创建";
                return;
            }
            var input = new TextBox
            {
                PlaceholderText = "台词文本…",
                Height = 90,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
            };
            var dialog = new ContentDialog
            {
                Title = $"插入对话到「{lane.Name}」（播放头 {Clock(_playheadTime)}）",
                PrimaryButtonText = "插入",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = input,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var speech = input.Text.Trim();
            var dur = TrackLayoutService.SpeechSeconds(speech);
            if (dur <= 0) dur = DefaultClipDur;                 // 空台词保留占位
            var clip = new TrackClip
            {
                Start = Math.Min(ClampTime(_playheadTime), Math.Max(0, TrackSeconds - dur)),
                Dur = dur,
                Type = "对话",
                Label = "对话",
                Text = speech,
            };
            lane.Clips.Add(clip);
            EnsureTrackSecondsFor(clip);
            ViewModel.SaveStatus = "未保存";
            BuildTrack();
        }

        // ———— 「··· 更多」人物选择器 ————

        /// <summary>macOS 风格弹窗：搜索过滤 + 多选卡片，按当前播放头位置把所选角色加入为对话片段。</summary>
        public async void OpenCharPicker()
        {
            if (ViewModel.CurrentChapter is null)
            {
                ViewModel.TtsStatus = "请先在左侧选择或新建一个章节";
                return;
            }
            var picked = new HashSet<Guid>();
            var search = new TextBox
            {
                PlaceholderText = "搜索姓名 · 角色 · 标签 · 描述",
                Margin = new Thickness(0, 0, 0, 8),
                FontSize = 12,
            };
            var list = new StackPanel { Spacing = 6 };
            var scroll = new ScrollViewer
            {
                Content = list,
                MaxHeight = 330,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };

            void RenderPicker(string query)
            {
                list.Children.Clear();
                var q = query.Trim();
                var characters = ViewModel.Characters.Where(c =>
                    q.Length == 0
                    || c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || c.Role.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || c.Gender.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || c.Tags.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || c.Description.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
                // 原型 6.3 / 21：三列卡片网格
                StackPanel? row = null;
                var n = 0;
                foreach (var character in characters)
                {
                    var isPicked = picked.Contains(character.Id);
                    if (n % 3 == 0)
                    {
                        row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                        list.Children.Add(row);
                    }
                    row!.Children.Add(BuildPickerCard(character, isPicked, () =>
                    {
                        if (!picked.Remove(character.Id)) picked.Add(character.Id);
                        RenderPicker(search.Text);
                    }));
                    n++;
                }
                if (n == 0)
                {
                    list.Children.Add(new TextBlock
                    {
                        Text = "没有匹配的人物",
                        FontSize = 11.5,
                        Foreground = Res("WenshuInkTertiaryBrush"),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 18, 0, 0),
                    });
                }
            }

            RenderPicker("");
            search.TextChanged += (_, _) => RenderPicker(search.Text);

            var dialog = new ContentDialog
            {
                Title = "选择人物加入轨道",
                PrimaryButtonText = "加入轨道",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new StackPanel { Children = { search, scroll } },
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (picked.Count == 0)
            {
                ViewModel.TtsStatus = "未选择人物";
                return;
            }

            var start = Math.Min(Math.Clamp(Snap(_playheadTime), 0, TrackSeconds), TrackSeconds - DefaultClipDur);
            foreach (var character in ViewModel.Characters.Where(c => picked.Contains(c.Id)))
            {
                var lane = Track.Lanes.FirstOrDefault(l => !l.Unbound && l.CharId == character.Id);
                if (lane is null)
                {
                    // 优先复用空白轨道
                    lane = Track.Lanes.FirstOrDefault(l => l.Unbound);
                    if (lane is not null)
                    {
                        BindLane(lane, character);
                    }
                    else
                    {
                        lane = CreateCharacterLane(character);
                    }
                }
                lane.Clips.Add(new TrackClip { Start = start, Dur = DefaultClipDur, Type = "对话", Label = "对话" });
            }
            ViewModel.SaveStatus = "未保存";
            ViewModel.TtsStatus = $"已把 {picked.Count} 个人物加入轨道 · {Clock(start)}";
            BuildTrack();
        }

        private UIElement BuildPickerCard(Character character, bool selected, Action toggle)
        {
            var color = HexColor(character.Color);
            var glyph = character.Avatar is string id && AvatarCatalog.Find(id) is not null
                ? AvatarCatalog.GlyphOf(id)
                : (character.Name.Length > 0 ? character.Name[..1] : "人");

            var avatar = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(17),
                Background = new SolidColorBrush(color),
                VerticalAlignment = VerticalAlignment.Center,
            };
            avatar.Child = AvatarCatalog.IsImageAvatar(character.Avatar)
                ? new Ellipse { Fill = AvatarCatalog.ImageBrushOf(character.Avatar, 68) }
                : new TextBlock
                {
                    Text = glyph,
                    FontSize = 13,
                    Foreground = new SolidColorBrush(GColors.White),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                };

            var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            nameRow.Children.Add(new TextBlock
            {
                Text = character.Name,
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Res("WenshuInkBrush"),
            });
            if (character.RoleGenderText.Length > 0)
            {
                nameRow.Children.Add(new TextBlock
                {
                    Text = character.RoleGenderText,
                    FontSize = 10,
                    Foreground = Res("WenshuInkTertiaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            info.Children.Add(nameRow);
            // 音色角标（原型 21：卡片右下 🎙）
            var voiceBadgeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            voiceBadgeRow.Children.Add(new TextBlock
            {
                Text = "🎙 " + VoiceCatalog.LabelOf(VoiceCatalog.ResolveVoice(character)),
                FontSize = 9.5,
                Foreground = Res("WenshuAccentBrush"),
            });
            info.Children.Add(voiceBadgeRow);
            if (character.Description.Length > 0)
            {
                info.Children.Add(new TextBlock
                {
                    Text = character.Description,
                    FontSize = 10.5,
                    Foreground = Res("WenshuInkTertiaryBrush"),
                    MaxLines = 1,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 120,
                });
            }

            // 选中态右上角圆形 ✓（原型 21）
            var check = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = selected ? Res("WenshuAccentBrush") : new SolidColorBrush(GColors.Transparent),
                BorderBrush = selected ? Res("WenshuAccentBrush") : Res("WenshuStrokeStrongBrush"),
                BorderThickness = new Thickness(1.2),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
            };
            check.Child = new TextBlock
            {
                Text = selected ? "✓" : "",
                FontSize = 10,
                Foreground = new SolidColorBrush(GColors.White),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var button = new Button
            {
                Padding = new Thickness(10, 8, 10, 8),
                Width = 158,
                HorizontalAlignment = HorizontalAlignment.Left,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = selected
                    ? new SolidColorBrush(Color.FromArgb(28, color.R, color.G, color.B))
                    : Res("WenshuCardBrush"),
                BorderBrush = selected ? Res("WenshuAccentBrush") : Res("WenshuStrokeBrush"),
                BorderThickness = new Thickness(selected ? 1.6 : 1),
                CornerRadius = new CornerRadius(9),
                MinHeight = 0,
                MinWidth = 0,
            };
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
            panel.Children.Add(avatar);
            panel.Children.Add(info);
            var wrap = new Grid();
            wrap.Children.Add(panel);
            wrap.Children.Add(check);
            button.Content = wrap;
            button.Click += (_, _) => toggle();
            ToolTipService.SetToolTip(button, selected ? "点击取消选择" : "点击选择");
            return button;
        }

        // ———— 场景 / 事件标注菜单 ————

        private MenuFlyout BuildSceneFlyout()
        {
            var flyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
            var quick = new MenuFlyoutItem { Text = "⚡ 直接添加场景（收入场景池）" };
            quick.Click += (_, _) => QuickAddSceneAt(_playheadTime);
            flyout.Items.Add(quick);

            var available = ViewModel.Scenes
                .Where(s => Track.Scenes.All(m => m.RefId != s.Id))
                .ToList();
            if (available.Count > 0)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
                foreach (var scene in available)
                {
                    var item = new MenuFlyoutItem { Text = "📌 " + scene.Name, Tag = scene.Id };
                    item.Click += (_, _) => AddSceneMark(scene.Id);
                    flyout.Items.Add(item);
                }
            }
            return flyout;
        }

        private void AddSceneMark(Guid sceneId, double? at = null)
        {
            Track.Scenes.Add(new TrackMark
            {
                RefId = sceneId,
                Start = ClampTime(at ?? _playheadTime),
                Dur = SceneUnitSeconds,
            });
            ViewModel.SaveStatus = "未保存";
            BuildTrack();
        }

        /// <summary>把第一个未标注的本章场景放到播放头（「插入」菜单）。</summary>
        public void AddFirstSceneMark()
        {
            if (ViewModel.CurrentChapter is null) return;
            var chapterId = ViewModel.CurrentChapter.Id;
            var scene = ViewModel.Scenes.FirstOrDefault(s =>
                (s.ChapterIds.Contains(chapterId) || s.ChapterIds.Count == 0)
                && Track.Scenes.All(m => m.RefId != s.Id));
            if (scene is not null) AddSceneMark(scene.Id);
        }

        private MenuFlyout BuildEventFlyout()
        {
            var flyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
            foreach (var evt in ViewModel.TimelineEvents)
            {
                if (Track.Events.Any(m => m.RefId == evt.Id)) continue;
                var item = new MenuFlyoutItem { Text = evt.DisplayTitle, Tag = evt.Id };
                item.Click += (_, _) => AddEventMark(evt.Id);
                flyout.Items.Add(item);
            }
            if (flyout.Items.Count == 0)
            {
                flyout.Items.Add(new MenuFlyoutItem { Text = "事件池为空，请先在资源池新建事件", IsEnabled = false });
            }
            return flyout;
        }

        private void AddEventMark(Guid eventId)
        {
            Track.Events.Add(new TrackMark { RefId = eventId, Start = ClampTime(_playheadTime), Dur = DefaultEventDur });
            ViewModel.SaveStatus = "未保存";
            BuildTrack();
        }

        /// <summary>把第一个未标注的事件放到播放头（「插入」菜单）。</summary>
        public void AddFirstEventMark()
        {
            if (ViewModel.CurrentChapter is null) return;
            var evt = ViewModel.TimelineEvents.FirstOrDefault(e =>
                Track.Events.All(m => m.RefId != e.Id));
            if (evt is not null) AddEventMark(evt.Id);
        }

        // ———— 朗读全轨（播放 / 暂停 / 继续 三态） ————

        /// <summary>
        /// 底部「本章配音」播放按钮：只控制下面已生成好的配音播放（播放 / 暂停 / 继续）。
        /// 从整章开头按对话链顺序播放预制音频，不从红线起播、不带轨道朗读特效、不触发实时合成。
        /// </summary>
        private void OnVoicePlayClick(object sender, RoutedEventArgs e)
        {
            var tts = TtsService.Instance;
            if (tts.IsActive)
            {
                tts.PauseOrResume();
                UpdatePlayButton();
                return;
            }
            if (!_voicePlan.Any(p => ChapterVoiceService.IsReady(p.Text, p.Voice)))
            {
                ViewModel.TtsStatus = ChapterVoiceService.IsBuilding
                    ? "配音仍在后台生成，生成完成后即可播放"
                    : "本章暂无已生成的配音";
                return;
            }
            PlayTrackFrom(0, preparedOnly: true);
        }

        private void OnPlayTrackTts(object sender, RoutedEventArgs e)
        {
            // 播放中再次点击 = 暂停 / 继续
            if (TtsService.Instance.IsActive)
            {
                // 暂停期间用户把红线拖到了别处：MediaPlayer 只能续播原音频，无法按轨道时间 seek，
                // 因此从红线位置重建朗读队列，保证「继续」确实从当前位置开始
                if (TtsService.Instance.IsPaused && _playheadUserMoved)
                {
                    PlayTrackFrom(_playheadTime);
                    return;
                }
                TtsService.Instance.PauseOrResume();
                UpdatePlayButton();
                return;
            }
            PlayTrackFrom(ResumeStartTime());
        }

        /// <summary>
        /// 主播放按钮的起点：用户手动定位过红线就从该处起播，否则从头播放；
        /// 红线之后已没有台词时回退到开头，避免点「播放」毫无反应。
        /// </summary>
        private double ResumeStartTime()
        {
            if (!_playheadUserMoved) return 0;
            var from = _playheadTime;
            var hasSpeechAfter = TrackLayoutService.OrderDialogues(Track)
                .Any(n => !string.IsNullOrWhiteSpace(n.Clip.Text)
                          && n.Clip.Start + n.Clip.Dur > from - 0.001);
            return hasSpeechAfter ? from : 0;
        }

        /// <summary>
        /// 从指定时间起按顺序朗读全轨（主播放按钮 / 「继续」/ 右键「从此处播放」复用）。
        /// preparedOnly = true 时只播放后台已生成好的配音、不带轨道朗读特效（底部配音控制台用）。
        /// </summary>
        public void PlayTrackFrom(double fromSeconds, bool preparedOnly = false)
        {
            // 「从此处播放」立即定位，之后播放头随朗读进度连续滑动
            fromSeconds = Math.Clamp(fromSeconds, 0, TrackSeconds);
            _playheadTime = fromSeconds;
            _playheadUserMoved = false;   // 起播后播放头交由朗读进度接管
            UpdatePlayhead();

            // 音色：旁白轨 / 旁白类型片段 → 晓伊；角色片段 → 人物分配的音色。
            // 顺序与轨道虚线对话链、语音导出完全同源（跨泳道按时间顺序）。
            // 用「片段结束时间 > 起点」而非「片段起点 >= 起点」：红线落在某片段内部时
            // 仍朗读该片段（TTS 无法从句子中间开始，从整句开头念是最接近当前位置的落点）。
            var clips = new List<(TrackClip Clip, string Voice)>();
            foreach (var node in TrackLayoutService.OrderDialogues(Track)
                         .Where(n => n.Clip.Start + n.Clip.Dur > fromSeconds - 0.001
                                     && !string.IsNullOrWhiteSpace(n.Clip.Text)))
            {
                var voice = VoiceFor(node.Lane, node.Clip);
                // 配音控制台只播放已预制的音频，未就绪的段跳过，不触发实时联网合成
                if (preparedOnly && !ChapterVoiceService.IsReady(node.Clip.Text, voice)) continue;
                clips.Add((node.Clip, voice));
            }
            if (clips.Count == 0)
            {
                ViewModel.TtsStatus = preparedOnly
                    ? "本章暂无已生成的配音 · 后台生成完成后即可播放"
                    : fromSeconds <= 0
                        ? "轨道上没有可朗读的台词 · 双击片段填写或插入对话"
                        : "此处之后没有可朗读的台词";
                return;
            }
            var segments = clips
                .Select(i => new TtsSegment { Text = i.Clip.Text, Start = 0, End = 0, Voice = i.Voice })
                .ToList();
            _ttsMap.Clear();   // 重新起播（含「继续」改投）时丢弃上一段队列的映射
            for (var i = 0; i < segments.Count; i++)
            {
                if (_clipBoxes.TryGetValue(clips[i].Clip, out var box))
                {
                    _ttsMap[segments[i]] = (clips[i].Clip, box);
                }
            }
            // Play 内部会先 Stop 一次；重播时这次 Stop 会派发 Stopped，若照常处理会把
            // 刚启动的流光特效关掉，因此仅在当前已有朗读在跑时抑制这一次 Stop 的特效复位
            _suppressNextStopFx = TtsService.Instance.IsActive;
            if (!preparedOnly) StartChainFx();   // 成品配音播放不牵动轨道画布的对话链流光
            TtsService.Instance.Play(segments);
            UpdatePlayButton();
        }

        /// <summary>设计抽屉保存后重建画布（场景 BGM 芯片 / 事件标注 / 泳道名等）。</summary>
        public void RefreshFromDesign() => BuildTrack();

        /// <summary>把人物加入当前章节轨道（右栏卡片 / 右键菜单），优先复用空轨道。</summary>
        public void AddCharacterToTrack(Guid characterId)
        {
            if (ViewModel.CurrentChapter is null)
            {
                ViewModel.TtsStatus = "请先在左侧选择或新建一个章节";
                return;
            }
            var character = ViewModel.Characters.FirstOrDefault(c => c.Id == characterId);
            if (character is null) return;
            var lane = Track.Lanes.FirstOrDefault(l => !l.Unbound && l.CharId == character.Id);
            if (lane is null)
            {
                lane = Track.Lanes.FirstOrDefault(l => l.Unbound);
                if (lane is not null) BindLane(lane, character);
                else lane = CreateCharacterLane(character);
            }
            lane.Clips.Add(new TrackClip
            {
                Start = Math.Min(ClampTime(_playheadTime), TrackSeconds - DefaultClipDur),
                Dur = DefaultClipDur,
                Type = "对话",
                Label = "对话",
            });
            ViewModel.SaveStatus = "未保存";
            ViewModel.TtsStatus = $"已把「{character.Name}」加入轨道 · {Clock(_playheadTime)}";
            BuildTrack();
        }

        /// <summary>把事件标注到当前章节轨道播放头（右键菜单）。</summary>
        public void AddEventMarkById(Guid eventId) => AddEventMark(eventId);

        /// <summary>延长 / 缩短片段时长（右键菜单「延长 1 秒」）。</summary>
        public void ExtendClip(TrackClip clip, double seconds)
        {
            clip.Dur = Math.Clamp(clip.Dur + seconds, 0.5, TrackSeconds - clip.Start);
            clip.DurManual = true;                  // 手动调整优先于按字数折算
            ViewModel.SaveStatus = "未保存";
            BuildTrack();
        }

        private void OnStopTts(object sender, RoutedEventArgs e) => TtsService.Instance.Stop();

        private void UpdatePlayButton()
        {
            var text = !TtsService.Instance.IsActive
                ? "▶ 播放"
                : TtsService.Instance.IsPaused ? "▶ 继续" : "⏸ 暂停";
            PlayBtn.Content = text;
            VoicePlayBtn.Content = text;
        }

        private void OnTtsProgress(int index, int total, bool paused)
        {
            App.DispatcherQueue?.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, UpdatePlayButton);
        }

        /// <summary>朗读进度 → 播放头：按当前片段在轨道上的时间区间连续滑动。</summary>
        private void OnTtsPlaybackProgress(TtsSegment segment, double ratio)
        {
            App.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
            {
                // 用户手动拖动播放头 / 已停止朗读时不覆盖
                if (_playheadDragging || !TtsService.Instance.IsActive) return;
                if (!_ttsMap.TryGetValue(segment, out var entry)) return;
                _chainActiveClip = entry.Clip;
                _chainRatio = ratio;
                _playheadTime = Math.Clamp(entry.Clip.Start + ratio * entry.Clip.Dur, 0, TrackSeconds);
                _playheadUserMoved = false;   // 朗读进度已接管播放头
                UpdatePlayhead();
                EnsurePlayheadVisible();
            });
        }

        /// <summary>播放头接近视口边缘时自动跟随滚动，保证播放过程中始终可见。</summary>
        private void EnsurePlayheadVisible()
        {
            if (TrackScroll.ViewportWidth <= 0) return;
            var max = Math.Max(0, TrackScroll.ExtentWidth - TrackScroll.ViewportWidth);
            if (max <= 0) return;
            var x = HeaderWidth + _playheadTime * Pps;
            var left = TrackScroll.HorizontalOffset;
            var right = left + TrackScroll.ViewportWidth;
            const double margin = 56;
            double? target = null;
            if (x > right - margin) target = x - TrackScroll.ViewportWidth + margin * 2;
            else if (x < left + margin) target = x - margin * 2;
            if (target is null) return;
            TrackScroll.ChangeView(Math.Clamp(target.Value, 0, max),
                TrackScroll.VerticalOffset, TrackScroll.ZoomFactor, disableAnimation: true);
        }

        private void OnTrackSegmentStarted(TtsSegment segment)
        {
            App.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
            {
                if (!_ttsMap.TryGetValue(segment, out var entry)) return;
                // 重新起播时 Stop 过渡事件可能晚到并关掉特效，首段开始时兜底拉起
                if (_chainFxTimer?.IsRunning != true) StartChainFx();
                ClearClipHighlight();
                _activeClipBox = entry.Box;
                entry.Box.BorderBrush = new SolidColorBrush(Color.FromArgb(255, 231, 76, 60));
                entry.Box.BorderThickness = new Thickness(2.5);
                _chainActiveClip = entry.Clip;
                _chainRatio = 0;
                _playheadTime = Math.Clamp(entry.Clip.Start, 0, TrackSeconds);
                _playheadUserMoved = false;   // 朗读进度已接管播放头
                UpdatePlayhead();
                EnsurePlayheadVisible();
                UpdatePlayButton();
            });
        }

        private void OnTrackTtsStopped(string reason)
        {
            App.DispatcherQueue?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () =>
            {
                ClearClipHighlight();
                // 仅在「Play 内部先 Stop 又立刻重启」时跳过特效复位；
                // 附加 IsActive 校验，防止残留标志让真正的停止漏关特效
                if (_suppressNextStopFx && TtsService.Instance.IsActive)
                {
                    _suppressNextStopFx = false;
                }
                else
                {
                    _suppressNextStopFx = false;
                    StopChainFx();
                }
                UpdatePlayButton();
                UpdateDialogueWaveProgress();   // 停止后收掉对话波形播放态
                UpdateBgmWaveProgress();
            });
        }

        private void ClearClipHighlight()
        {
            if (_activeClipBox is null) return;
            _activeClipBox = null;
            ApplySelectionVisual();
        }

        // ———— 缩放与标题 ————

        public void ZoomIn() => SetZoomLevel(_zoomLevel + 0.25);
        public void ZoomOut() => SetZoomLevel(_zoomLevel - 0.25);
        public void ZoomReset() => SetZoomLevel(1.0);

        private void SetZoomLevel(double value)
        {
            _zoomLevel = Math.Clamp(Math.Round(value * 4) / 4, 0.5, 3.0);
            BuildTrack();
        }

        private static Color HexColor(string? hex)
        {
            try
            {
                var value = (hex ?? "").TrimStart('#');
                if (value.Length == 6
                    && byte.TryParse(value[..2], System.Globalization.NumberStyles.HexNumber, null, out var r)
                    && byte.TryParse(value.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
                    && byte.TryParse(value.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
                {
                    return Color.FromArgb(255, r, g, b);
                }
            }
            catch { }
            return AccentColor;
        }
    }

    /// <summary>轨道元素拖拽辅助：横向拖动并按 0.5 秒吸附。</summary>
    /// <summary>
    /// 鼠标 / 触摸通用的水平拖动：Pressure-free 的 Pointer 事件驱动
    /// （ManipulationDelta 在 WinUI 3 桌面端不响应鼠标，故改为 Pointer + CapturePointer）。
    /// </summary>
    internal static class TrackDragHelpers
    {
        private const double DragThreshold = 3;

        public static void AttachDrag(
            FrameworkElement element,
            Func<TrackClip> clipOf,
            Func<double> pps,
            double trackSeconds,
            Action onMoved,
            Action onCompleted)
            => Attach(element,
                () => clipOf().Start,
                () => clipOf().Dur,
                start => clipOf().Start = start,
                pps, trackSeconds, onMoved, onCompleted);

        public static void AttachDrag(
            FrameworkElement element,
            Func<TrackMark> markOf,
            Func<double> pps,
            double trackSeconds,
            Action onMoved,
            Action onCompleted)
            => Attach(element,
                () => markOf().Start,
                () => markOf().Dur,
                start => markOf().Start = start,
                pps, trackSeconds, onMoved, onCompleted);

        private static void Attach(
            FrameworkElement element,
            Func<double> getStart,
            Func<double> getDur,
            Action<double> setStart,
            Func<double> pps,
            double trackSeconds,
            Action onMoved,
            Action onCompleted)
        {
            double grabX = 0;
            double originStart = 0;
            uint activePointer = 0;
            bool pressed = false;
            bool moved = false;

            element.PointerPressed += (_, e) =>
            {
                if (pressed || e.Handled) return;
                var point = e.GetCurrentPoint(null);   // 窗口坐标：拖动时元素移动不会让坐标系跟着漂移
                if (!point.Properties.IsLeftButtonPressed) return;
                grabX = point.Position.X;
                originStart = getStart();
                activePointer = e.Pointer.PointerId;
                pressed = true;
                moved = false;
                element.CapturePointer(e.Pointer);
            };

            element.PointerMoved += (_, e) =>
            {
                if (!pressed || e.Pointer.PointerId != activePointer) return;
                var dx = e.GetCurrentPoint(null).Position.X - grabX;
                if (!moved && Math.Abs(dx) < DragThreshold) return;
                moved = true;
                // 拖动过程连续跟手，不吸附；松手后再对齐到刻度
                var start = Math.Clamp(originStart + dx / pps(),
                    0, Math.Max(0, trackSeconds - getDur()));
                if (Math.Abs(start - getStart()) < 0.001) return;
                setStart(start);
                Canvas.SetLeft(element, start * pps());
                onMoved();
                e.Handled = true;
            };

            void Finish(PointerRoutedEventArgs e)
            {
                if (!pressed || e.Pointer.PointerId != activePointer) return;
                pressed = false;
                if (element.PointerCaptures.Any(p => p.PointerId == e.Pointer.PointerId))
                    element.ReleasePointerCapture(e.Pointer);
                if (moved)
                {
                    // 松手吸附到 0.5 秒刻度：既跟手，又保持自动跟时间轴对齐
                    var snapped = Math.Clamp(Snap(getStart()),
                        0, Math.Max(0, trackSeconds - getDur()));
                    setStart(snapped);
                    onCompleted();
                }
                moved = false;
            }

            element.PointerReleased += (_, e) => Finish(e);
            element.PointerCanceled += (_, e) => Finish(e);
        }

        private static double Snap(double seconds) => Math.Round(seconds * 2, MidpointRounding.AwayFromZero) / 2;
    }

    /// <summary>
    /// 可设置鼠标光标的容器（WinUI 3 的 ProtectedCursor 为 protected 成员，且 Border 是密封类，
    /// 因此用 Grid 派生：它原生支持 Background / BorderBrush / BorderThickness / CornerRadius / Padding）。
    /// </summary>
    internal sealed class CursorGrid : Grid
    {
        public InputCursor? PointerCursor
        {
            get => ProtectedCursor;
            set => ProtectedCursor = value;
        }

        /// <summary>兼容 Border 的单子元素写法。</summary>
        public UIElement? Child
        {
            get => Children.FirstOrDefault();
            set
            {
                Children.Clear();
                if (value is not null) Children.Add(value);
            }
        }
    }

    /// <summary>可设置鼠标光标的画布（WinUI 3 的 ProtectedCursor 为 protected 成员）。</summary>
    internal sealed class CursorCanvas : Canvas
    {
        public InputCursor? PointerCursor
        {
            get => ProtectedCursor;
            set => ProtectedCursor = value;
        }
    }
}
