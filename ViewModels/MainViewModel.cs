using System.Collections.ObjectModel;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Novel.Models;
using Novel.Services;

namespace Novel.ViewModels
{
    /// <summary>全文检索命中结果。</summary>
    public sealed class SearchResult
    {
        public required Chapter Chapter { get; init; }
        public required string ChapterTitle { get; init; }
        public string Before { get; init; } = "";
        public string Hit { get; init; } = "";
        public string After { get; init; } = "";
    }

    /// <summary>项目树卷节点（用于搜索过滤展示）。</summary>
    public sealed class VolumeNode
    {
        public required Volume Source { get; init; }
        public required string Title { get; init; }
        public required ObservableCollection<Chapter> Chapters { get; init; }
        public string WordsText { get; init; } = "";
        /// <summary>搜索过滤时隐藏每卷末尾的「双击新建章节」空白行。</summary>
        public bool CanAddChapter { get; init; } = true;
    }

    /// <summary>时间线按分卷分组（分组头 + 事件卡网格）。</summary>
    public sealed class TimelineGroupNode
    {
        public required string Title { get; init; }
        public required ObservableCollection<TimelineEvent> Events { get; init; }
    }

    /// <summary>应用主视图模型：书稿结构、章节流、字数目标、检索与保存。</summary>
    public partial class MainViewModel : ObservableObject
    {
        public NovelProject Project { get; private set; } = new();

        public ObservableCollection<Volume> Volumes { get; private set; } = new();
        public ObservableCollection<Character> Characters { get; private set; } = new();
        public ObservableCollection<Relationship> Relationships { get; private set; } = new();
        public ObservableCollection<WorldTerm> WorldTerms { get; private set; } = new();
        public ObservableCollection<Note> Notes { get; private set; } = new();
        public ObservableCollection<TimelineEvent> TimelineEvents { get; private set; } = new();
        public ObservableCollection<Scene> Scenes { get; private set; } = new();
        public ObservableCollection<VolumeNode> TreeNodes { get; private set; } = new();
        public ObservableCollection<SearchResult> SearchResults { get; private set; } = new();

        /// <summary>人物创建完成（含画布右键新建），供关系图把节点放到指定位置。</summary>
        public event Action<Character>? CharacterCreated;

        public string[] RelationTypes { get; } =
            { "亲属", "爱情", "友情", "敌对", "师徒", "同门", "上下级", "同事", "其他" };

        public string[] StatusOptions { get; } = ChapterStatus.All;

        /// <summary>叙事视角候选（人物名单）。</summary>
        public ObservableCollection<string> PovOptions { get; private set; } = new();

        [ObservableProperty] private Chapter? _currentChapter;
        [ObservableProperty] private string _currentViewKey = "track";
        [ObservableProperty] private string _sideTab = "chars";
        [ObservableProperty] private string _treeFilterText = "";
        [ObservableProperty] private string _searchInput = "";
        [ObservableProperty] private string _saveStatus = "就绪";
        [ObservableProperty] private string _ttsStatus = "朗读就绪";
        [ObservableProperty] private string _bgmStatus = "";
        [ObservableProperty] private bool _ttsActive;
        [ObservableProperty] private bool _ttsPaused;
        [ObservableProperty] private int _activeRelationIndex = -1;
        [ObservableProperty] private string _bookTitle = "";

        // ———— 后台语音导出（顶部进度按钮 / 当前章节编辑锁） ————

        /// <summary>导出进行中。</summary>
        [ObservableProperty] private bool _isAudioExporting;

        /// <summary>导出结束后仍保留进度按钮，供点击查看结果。</summary>
        [ObservableProperty] private bool _hasAudioExportResult;

        // 合并按钮：空闲显示导出入口，导出中 / 结束后显示进度或结果；
        // 当前章节不在本次导出范围时仍显示常驻的导出入口。
        private const string ExportIdleText = "⬇ 导出本章语音";

        [ObservableProperty] private string _audioExportButtonText = ExportIdleText;
        [ObservableProperty] private string _audioExportStatus = "";
        [ObservableProperty] private int _audioExportDone;
        [ObservableProperty] private int _audioExportTotal;
        [ObservableProperty] private bool _audioExportIndeterminate = true;

        /// <summary>导出进度 / 结果文案，供合并按钮在当前章节显示。</summary>
        private string _audioExportStateText = "";

        /// <summary>本次导出覆盖的章节 Id；null 表示全书范围（所有章节都算在内）。</summary>
        public HashSet<Guid>? AudioExportChapterIds { get; private set; }

        /// <summary>当前章节是否属于本次导出范围。</summary>
        public bool IsChapterInAudioExport => AudioExportChapterIds is null
            || (CurrentChapter is { } ch && AudioExportChapterIds.Contains(ch.Id));

        /// <summary>当前章节是否处于导出锁定：只锁被导出的章节，别的章节可照常编辑。</summary>
        public bool IsChapterExportLocked => IsAudioExporting && IsChapterInAudioExport;

        /// <summary>当前章节是否在展示导出状态（进度或结果）。</summary>
        private bool ShowAudioExportStateOnThisChapter =>
            (IsAudioExporting || HasAudioExportResult) && IsChapterInAudioExport;

        private void RefreshAudioExportButtonText()
        {
            AudioExportButtonText = ShowAudioExportStateOnThisChapter ? _audioExportStateText : ExportIdleText;
            OnPropertyChanged(nameof(AudioExportButtonTip));
            OnPropertyChanged(nameof(AudioExportActionText));
        }

        /// <summary>按钮提示：有状态时显示详细进度 / 结果，否则显示导出说明。</summary>
        public string AudioExportButtonTip => !ShowAudioExportStateOnThisChapter
            ? "复用已预制的本章配音并混入场景 BGM，导出为 WAV（仅未预制的段才临时合成）"
            : string.IsNullOrWhiteSpace(AudioExportStatus) ? "点击查看语音导出进度与结果" : AudioExportStatus;

        /// <summary>进度框底部动作按钮：导出中可取消，结束可再导出。</summary>
        public string AudioExportActionText => IsAudioExporting ? "取消导出" : "再导出本章";

        partial void OnAudioExportStatusChanged(string value) => OnPropertyChanged(nameof(AudioExportButtonTip));

        partial void OnIsAudioExportingChanged(bool value)
        {
            OnPropertyChanged(nameof(IsChapterExportLocked));
            RefreshAudioExportButtonText();
        }

        partial void OnHasAudioExportResultChanged(bool value) => RefreshAudioExportButtonText();

        /// <summary>当前导出任务的取消源；导出结束后置空（不 Dispose，避免与仍在收尾的任务竞争）。</summary>
        public CancellationTokenSource? AudioExportCts { get; private set; }

        public void BeginAudioExport(HashSet<Guid>? chapterIds)
        {
            AudioExportChapterIds = chapterIds;
            AudioExportCts = new CancellationTokenSource();
            HasAudioExportResult = false;
            AudioExportStatus = "正在准备…";
            AudioExportDone = 0;
            AudioExportTotal = 1; // 进度条 Maximum 恒 ≥ 1，准备阶段靠 IsIndeterminate 显示
            AudioExportIndeterminate = true;
            _audioExportStateText = "⏳ 导出中…";
            IsAudioExporting = true;
            RefreshAudioExportButtonText();
        }

        public void ReportAudioExport(AudioExportService.Progress p)
        {
            AudioExportStatus = p.Message;
            AudioExportDone = p.Done;
            AudioExportTotal = Math.Max(1, p.Total);
            AudioExportIndeterminate = p.Total <= 0;
            _audioExportStateText = p.Total > 0 ? $"⏳ 导出中 {p.Done}/{p.Total}" : "⏳ 导出中…";
            RefreshAudioExportButtonText();
        }

        public void FinishAudioExport(string message, string buttonText)
        {
            AudioExportStatus = message;
            AudioExportIndeterminate = false;
            if (AudioExportTotal > 0) AudioExportDone = AudioExportTotal;
            _audioExportStateText = buttonText;
            HasAudioExportResult = true;
            IsAudioExporting = false;
            AudioExportCts = null;
            RefreshAudioExportButtonText();
        }

        public void CancelAudioExport() => AudioExportCts?.Cancel();

        /// <summary>
        /// 当前聚焦的轨道所属人物 Id：null 表示未聚焦；Guid.Empty 表示旁白轨；其余为具体人物。
        /// 仅用于高亮与默认落点，不限制人物池拖入；一条轨道只允许放同一人物的片段由落点处理。
        /// </summary>
        [ObservableProperty] private Guid? _activeLaneCharId;

        /// <summary>当前聚焦轨道的显示名，用于人物池提示。</summary>
        [ObservableProperty] private string _activeLaneName = "";

        // ———— 人物池：最多直显 6 人，其余走「··· 更多」选择器 ————

        public const int CharPoolVisibleCount = 6;

        /// <summary>「··· 更多」按钮文案，标出折叠起来的人数。</summary>
        [ObservableProperty] private string _moreCharsLabel = "··· 更多";

        /// <summary>人物池直显名单（最多 6 人）；轨道锁定的人物优先置顶，保证仍可拖入。</summary>
        public ObservableCollection<Character> CharPoolCharacters { get; } = new();

        partial void OnActiveLaneCharIdChanged(Guid? value) => RefreshCharPool();

        /// <summary>重算人物池直显名单；内容不变时不重建 chip，避免拖拽状态抖动。</summary>
        public void RefreshCharPool()
        {
            var wanted = new List<Character>(CharPoolVisibleCount);
            if (ActiveLaneCharId is Guid id && id != Guid.Empty)
            {
                var active = Characters.FirstOrDefault(c => c.Id == id);
                if (active is not null) wanted.Add(active);
            }
            foreach (var c in Characters)
            {
                if (wanted.Count >= CharPoolVisibleCount) break;
                if (!wanted.Contains(c)) wanted.Add(c);
            }
            var hidden = Characters.Count - wanted.Count;
            MoreCharsLabel = hidden > 0 ? $"··· 更多 ({hidden})" : "··· 更多";
            if (CharPoolCharacters.SequenceEqual(wanted)) return;
            CharPoolCharacters.Clear();
            foreach (var c in wanted) CharPoolCharacters.Add(c);
        }

        // ———— 关系图：按分卷 / 章节过滤 ————

        /// <summary>过滤值："" 全部、"v:&lt;guid&gt;" 分卷、"c:&lt;guid&gt;" 章节。</summary>
        [ObservableProperty] private string _relationFilter = "";

        partial void OnRelationFilterChanged(string value) => RefreshRelScope();

        /// <summary>当前范围内章节 Id 集合；null 表示全部范围。</summary>
        public HashSet<Guid>? RelScopeIds { get; private set; }

        /// <summary>当前范围标签（副标题显示）。</summary>
        public string RelFilterLabel { get; private set; } = "全部范围";

        /// <summary>按范围过滤后的人物关系（右侧列表）。</summary>
        public ObservableCollection<Relationship> FilteredRelationships { get; } = new();

        /// <summary>按范围过滤后的事件（事件模式右侧列表）。</summary>
        public ObservableCollection<TimelineEvent> FilteredTimelineEvents { get; } = new();

        /// <summary>重新计算范围、右侧列表与标签。</summary>
        public void RefreshRelScope()
        {
            var filter = RelationFilter ?? "";
            HashSet<Guid>? ids = null;
            var label = "全部范围";

            if (filter.StartsWith("c:", StringComparison.Ordinal)
                && Guid.TryParse(filter[2..], out var chapterId))
            {
                var chapter = Volumes.SelectMany(v => v.Chapters).FirstOrDefault(c => c.Id == chapterId);
                if (chapter is not null)
                {
                    ids = new HashSet<Guid> { chapterId };
                    label = chapter.Title;
                }
            }
            else if (filter.StartsWith("v:", StringComparison.Ordinal)
                && Guid.TryParse(filter[2..], out var volumeId))
            {
                var volume = Volumes.FirstOrDefault(v => v.Id == volumeId);
                if (volume is not null)
                {
                    ids = volume.Chapters.Select(c => c.Id).ToHashSet();
                    label = volume.Title;
                }
            }

            RelScopeIds = ids;
            RelFilterLabel = label;

            FilteredRelationships.Clear();
            foreach (var relation in Relationships)
            {
                var from = Characters.FirstOrDefault(c => c.Id == relation.FromId);
                var to = Characters.FirstOrDefault(c => c.Id == relation.ToId);
                if (from is not null && to is not null
                    && CharInScope(from, ids) && CharInScope(to, ids))
                {
                    FilteredRelationships.Add(relation);
                }
            }

            FilteredTimelineEvents.Clear();
            foreach (var e in TimelineEvents)
            {
                if (EventInScope(e, ids)) FilteredTimelineEvents.Add(e);
            }

            OnPropertyChanged(nameof(RelFilterLabel));
            OnPropertyChanged(nameof(RelationFilter));
        }

        /// <summary>角色是否在范围内：以参演章节判定；未维护时按参与事件推导。</summary>
        public bool CharInScope(Character character, HashSet<Guid>? ids)
        {
            if (ids is null) return true;
            if (character.ChapterIds.Any(ids.Contains)) return true;
            // 兼容旧项目：角色未登记参演章节时，用其参与事件的关联章节推导
            return TimelineEvents.Any(e =>
                e.CharacterIds.Contains(character.Id) && e.EffectiveChapterIds.Any(ids.Contains));
        }

        /// <summary>事件是否在范围内：以关联章节判定。</summary>
        public bool EventInScope(TimelineEvent e, HashSet<Guid>? ids)
        {
            if (ids is null) return true;
            return e.EffectiveChapterIds.Any(ids.Contains);
        }

        // ———— 本章数据：出场人物 / 关联事件 / 场景（供轨道页与 BGM 控制台使用）————

        /// <summary>
        /// 仅当前章节出场的角色。
        /// 章节轨道已生成时以人物泳道为权威来源（增删人物轨会实时同步）；
        /// 轨道尚未惰性生成时回退到参演章节 / 事件推导。
        /// </summary>
        public ObservableCollection<Character> ChapterCharacters { get; } = new();

        /// <summary>仅当前章节关联的事件。</summary>
        public ObservableCollection<TimelineEvent> ChapterEvents { get; } = new();

        /// <summary>仅当前章节出现的场景。</summary>
        public ObservableCollection<Scene> ChapterScenes { get; } = new();

        public string ChapterCharsHeader => $"本章出场人物 · {ChapterCharacters.Count}";
        public string ChapterEventsHeader => $"本章关联事件 · {ChapterEvents.Count}";
        public string ChapterScenesHeader => $"本章场景 · {ChapterScenes.Count}";
        public bool NoChapterCharacters => ChapterCharacters.Count == 0;
        public bool NoChapterEvents => ChapterEvents.Count == 0;
        public bool NoChapterScenes => ChapterScenes.Count == 0;

        /// <summary>
        /// 计算本章出场人物：轨道已生成时按人物泳道顺序取（跳过旁白轨与预留空轨），
        /// 未生成时按参演章节 / 参与事件推导。
        /// </summary>
        private List<Character> ComputeChapterCharacters(Chapter chapter)
        {
            var result = new List<Character>();
            if (chapter.Track is { } track)
            {
                var seen = new HashSet<Guid>();
                foreach (var lane in track.Lanes)
                {
                    if (lane.Unbound || lane.CharId == Guid.Empty || !seen.Add(lane.CharId)) continue;
                    var character = Characters.FirstOrDefault(c => c.Id == lane.CharId);
                    if (character is not null) result.Add(character);
                }
            }
            else
            {
                var ids = new HashSet<Guid> { chapter.Id };
                foreach (var character in Characters)
                {
                    if (CharInScope(character, ids)) result.Add(character);
                }
            }
            return result;
        }

        /// <summary>
        /// 轨道上增删 / 重排人物泳道后调用，使右栏「本章出场人物」与轨道保持一致。
        /// 仅在内容变化时重建集合，避免 BuildTrack 高频调用导致右栏闪烁。
        /// </summary>
        public void SyncChapterCharactersFromTrack()
        {
            if (CurrentChapter is not { } chapter) return;
            var wanted = ComputeChapterCharacters(chapter);
            if (ChapterCharacters.SequenceEqual(wanted)) return;
            ChapterCharacters.Clear();
            foreach (var character in wanted) ChapterCharacters.Add(character);
            OnPropertyChanged(nameof(ChapterCharsHeader));
            OnPropertyChanged(nameof(NoChapterCharacters));
        }

        /// <summary>按当前章节重算右侧栏三个分区。</summary>
        public void RefreshChapterSide()
        {
            ChapterCharacters.Clear();
            ChapterEvents.Clear();
            ChapterScenes.Clear();
            if (CurrentChapter is { } chapter)
            {
                var ids = new HashSet<Guid> { chapter.Id };
                foreach (var character in ComputeChapterCharacters(chapter))
                    ChapterCharacters.Add(character);
                foreach (var e in TimelineEvents)
                {
                    if (EventInScope(e, ids)) ChapterEvents.Add(e);
                }
                foreach (var s in Scenes)
                {
                    if (s.ChapterIds.Contains(chapter.Id)) ChapterScenes.Add(s);
                }
            }
            OnPropertyChanged(nameof(ChapterCharsHeader));
            OnPropertyChanged(nameof(ChapterEventsHeader));
            OnPropertyChanged(nameof(ChapterScenesHeader));
            OnPropertyChanged(nameof(NoChapterCharacters));
            OnPropertyChanged(nameof(NoChapterEvents));
            OnPropertyChanged(nameof(NoChapterScenes));
        }

        public string CurrentFilePath { get; private set; } = "";

        /// <summary>本次运行期间新增的字数（叠加到今日目标上）。</summary>
        private int _sessionWords;

        public MainViewModel()
        {
            // 从本地偏好数据库恢复上次工作现场；无记录时载入示例书稿
            var prefs = PreferencesService.Current;
            // 侧栏只保留「本章」「笔记」，历史偏好中的 world/attrs 归一到本章，避免右栏空白
            SideTab = prefs.LastSideTab is "chars" or "notes" ? prefs.LastSideTab : "chars";
            var last = ProjectService.TryLoadFromPath(prefs.LastProjectPath);
            if (last is not null)
            {
                LoadProject(last, prefs.LastProjectPath);
            }
            else
            {
                LoadProject(SampleData.Create(), null);
            }

            if (Guid.TryParse(prefs.LastChapterId, out var chapterId))
            {
                var chapter = Volumes.SelectMany(v => v.Chapters).FirstOrDefault(c => c.Id == chapterId);
                if (chapter is not null) CurrentChapter = chapter;
            }
            // 旧偏好可能残留已移除的「章节编辑」视图，统一落到轨道设计
            CurrentViewKey = prefs.LastViewKey == "editor" ? "track" : prefs.LastViewKey;

            // 角色 / 事件增删后同步刷新「本章」分区与人物池直显名单
            Characters.CollectionChanged += (_, _) => { RefreshChapterSide(); RefreshCharPool(); };
            TimelineEvents.CollectionChanged += (_, _) => RefreshChapterSide();
            RefreshChapterSide();
            RefreshCharPool();

            // 朗读状态回传（事件来自后台线程，切回 UI 线程更新）
            Services.TtsService.Instance.ProgressChanged += OnTtsProgress;
            Services.TtsService.Instance.SegmentStarted += OnTtsSegmentStarted;
            Services.TtsService.Instance.Stopped += OnTtsStopped;
            _ = Services.TtsService.Instance.WarmupAsync();

            // 场景 BGM 播放状态
            Services.BgmService.Instance.Started += name =>
                RunOnUi(() => BgmStatus = Services.BgmService.Instance.IsPlaying
                    ? $"♪ BGM 播放中 · {name}"
                    : name);
            Services.BgmService.Instance.Stopped += () =>
                RunOnUi(() => BgmStatus = "BGM 已停止");

            // 自动保存：每 30 秒，有未保存修改时静默保存
            _autoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _autoSaveTimer.Tick += async (_, _) => await AutoSaveAsync();
            _autoSaveTimer.Start();
        }

        private DispatcherTimer? _autoSaveTimer;
        private bool _autoSaving;

        private async Task AutoSaveAsync()
        {
            if (_autoSaving || SaveStatus != "未保存") return;
            _autoSaving = true;
            try
            {
                await SaveProjectAsync();
            }
            catch { /* 自动保存失败不打断写作，状态栏保持提示 */ }
            finally
            {
                _autoSaving = false;
            }
        }

        private void OnTtsProgress(int index, int total, bool paused)
        {
            RunOnUi(() =>
            {
                TtsActive = Services.TtsService.Instance.IsActive;
                TtsPaused = paused;
                TtsStatus = paused
                    ? $"朗读已暂停 {index + 1}/{total} 句"
                    : $"朗读中 {index + 1}/{total} 句 · {Services.TtsService.Instance.Rate:0.##}x";
            });
        }

        private void OnTtsSegmentStarted(Services.TtsSegment segment)
        {
            RunOnUi(() => TtsSegmentRequested?.Invoke(segment));
        }

        private void OnTtsStopped(string reason)
        {
            RunOnUi(() =>
            {
                TtsActive = false;
                TtsPaused = false;
                TtsStatus = reason.Length > 0 ? reason : "朗读就绪";
            });
        }

        /// <summary>编辑器订阅：朗读推进到某句时高亮对应文本。</summary>
        public event Action<Services.TtsSegment>? TtsSegmentRequested;

        private static void RunOnUi(Action action)
        {
            var dispatcher = App.DispatcherQueue;
            if (dispatcher is null) { action(); return; }
            dispatcher.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, () => action());
        }

        /// <summary>把当前工作现场（项目路径 / 章节 / 页签）写入偏好库。</summary>
        private void PersistPrefs()
        {
            var prefs = PreferencesService.Current;
            prefs.LastProjectPath = CurrentFilePath;
            prefs.LastChapterId = CurrentChapter?.Id.ToString() ?? "";
            prefs.LastViewKey = CurrentViewKey;
            prefs.LastSideTab = SideTab;
            PreferencesService.Save();
        }

        // ———————————————————— 计数与目标 ————————————————————

        public int BookWords
        {
            get
            {
                var sum = 0;
                foreach (var v in Volumes)
                    foreach (var c in v.Chapters)
                    {
                        c.EnsurePlainText();
                        sum += c.WordCount;
                    }
                return sum;
            }
        }

        public int TodayGoal => Project.DailyGoal;

        public int TodayWords
        {
            get
            {
                var today = DateTime.Now.ToString("yyyy-MM-dd");
                var baseWords = Project.TodayDate == today ? Project.TodayBase : 0;
                return Math.Min(TodayGoal, baseWords + _sessionWords);
            }
        }

        public string BookWordsText => Format(BookWords);
        public string ChapterWordsText => Format(CurrentChapter?.WordCount ?? 0);
        public string TodayWordsText => Format(TodayWords);
        public double GoalProgress => TodayGoal <= 0 ? 0 : Math.Min(1d, TodayWords / (double)TodayGoal);
        public string GoalSubText => $"今日目标 {Format(TodayGoal)} 字";

        private static string Format(int n) => n.ToString("N0");

        public void RefreshCounts()
        {
            OnPropertyChanged(nameof(BookWordsText));
            OnPropertyChanged(nameof(ChapterWordsText));
            OnPropertyChanged(nameof(TodayWordsText));
            OnPropertyChanged(nameof(GoalProgress));
            OnPropertyChanged(nameof(BreadcrumbText));
        }

        /// <summary>编辑器回报章节内容变化（纯文本由编辑器提取）。</summary>
        public void NotifyChapterEdited(Chapter chapter, string plainText)
        {
            var old = chapter.WordCount;
            chapter.PlainText = plainText;
            chapter.WordCount = Chapter.CountChars(plainText);
            var delta = chapter.WordCount - old;
            if (delta != 0)
            {
                _sessionWords += Math.Max(0, delta);
                if (SaveStatus != "未保存" && !SaveStatus.StartsWith("已保存")) SaveStatus = "未保存";
            }
            RefreshCounts();
            RebuildTree();
        }

        // ———————————————————— 派生展示 ————————————————————

        public string BreadcrumbText
        {
            get
            {
                if (CurrentChapter is null) return "";
                var volume = Volumes.FirstOrDefault(v => v.Chapters.Contains(CurrentChapter));
                return volume is null ? CurrentChapter.Title : $"{volume.Title} / {CurrentChapter.Title}";
            }
        }

        public bool HasCurrentChapter => CurrentChapter is not null;

        /// <summary>章节 / 分卷标题被改后通知依赖面包屑的界面（标题栏、轨道页）。</summary>
        public void NotifyBreadcrumbChanged() => OnPropertyChanged(nameof(BreadcrumbText));

        partial void OnCurrentChapterChanged(Chapter? value)
        {
            OnPropertyChanged(nameof(BreadcrumbText));
            OnPropertyChanged(nameof(HasCurrentChapter));
            OnPropertyChanged(nameof(ChapterWordsText));
            OnPropertyChanged(nameof(IsChapterInAudioExport));
            OnPropertyChanged(nameof(IsChapterExportLocked));
            RefreshAudioExportButtonText();
            RefreshChapterSide();
        }

        partial void OnTreeFilterTextChanged(string value) => RebuildTree();

        public string ViewTitle => CurrentViewKey switch
        {
            "track" => "轨道设计",
            "outline" => "大纲视图",
            "timeline" => "故事时间线",
            "search" => "全文检索",
            "relations" => "人物关系",
            "voice" => "本章配音",
            _ => "轨道设计",
        };

        // ———————————————————— 项目装载 ————————————————————

        public void LoadProject(NovelProject project, string? filePath)
        {
            // 先绑定工程资源目录：外部头像 / 音频引用要在装载人物与场景前可解析
            ProjectAssets.Bind(filePath, project.Assets);
            if (filePath is not null) ProjectAssets.EnsureDirectories(filePath);

            // 对话 / 旁白片段时长统一按「1 秒 3 个字」由台词折算（空台词与手动拉伸过的保留）
            TrackLayoutService.ApplySpeechDurations(project);
            // 折算后时长变化，跨泳道片段可能重叠；全章按时间顺序首尾排开，
            // 任意两段都不重叠，这条链同时是虚线连接与配音的顺序（所有工程均适用）。
            var adapted = TrackLayoutService.AdaptImported(project);

            // 导入工程时为没有指定头像的人物绑定内置插画头像
            AssignDefaultAvatars(project);

            Project = project;
            CurrentFilePath = filePath ?? "";
            if (filePath is not null) RememberRecent(filePath);

            Volumes.Clear();
            foreach (var v in project.Volumes)
            {
                foreach (var c in v.Chapters) c.EnsurePlainText();
                Volumes.Add(v);
            }
            Characters.Clear();
            foreach (var c in project.Characters) Characters.Add(c);
            Relationships.Clear();
            var characterNames = project.Characters.ToDictionary(c => c.Id, c => c.Name);
            foreach (var r in project.Relationships)
            {
                var from = characterNames.TryGetValue(r.FromId, out var fn) ? fn : "？";
                var to = characterNames.TryGetValue(r.ToId, out var tn) ? tn : "？";
                r.EndpointsText = $"{from} ⇄ {to}";
                Relationships.Add(r);
            }
            WorldTerms.Clear();
            foreach (var t in project.WorldTerms) WorldTerms.Add(t);
            Notes.Clear();
            foreach (var n in project.Notes) Notes.Add(n);
            Scenes.Clear();
            foreach (var s in project.Scenes) Scenes.Add(s);
            EnsureSceneNumbers(); // 旧存档 / 示例数据的场景没有编号，按集合顺序补齐
            TimelineEvents.Clear();
            var chapterTitles = project.Volumes
                .SelectMany(v => v.Chapters)
                .ToDictionary(c => c.Id, c => c.Title);
            var volumeTitles = project.Volumes.ToDictionary(v => v.Id, v => v.Title);
            foreach (var e in project.TimelineEvents)
            {
                if (e.ChapterIds.Count == 0 && e.ChapterId is { } legacyId)
                {
                    e.ChapterIds.Add(legacyId); // 旧数据迁移到多章节字段
                }
                e.ChapterRef = e.EffectiveChapterIds.Count > 0
                    ? "→ " + string.Join(" / ", e.EffectiveChapterIds
                        .Where(chapterTitles.ContainsKey)
                        .Select(id => chapterTitles[id]))
                    : "";
                e.VolumeTitle = e.VolumeId is { } vid && volumeTitles.TryGetValue(vid, out var vTitle)
                    ? vTitle
                    : "";
                TimelineEvents.Add(e);
            }

            BookTitle = project.Title;
            OnPropertyChanged(nameof(BookTitle));

            PovOptions.Clear();
            PovOptions.Add("");
            foreach (var c in project.Characters)
            {
                if (!string.IsNullOrWhiteSpace(c.Name)) PovOptions.Add(c.Name);
            }

            ActiveRelationIndex = -1;
            CurrentChapter = Volumes.SelectMany(v => v.Chapters).FirstOrDefault();
            RebuildTree();
            SearchResults.Clear();
            SearchInput = "";
            RefreshPoolRefs();
            RefreshCounts();
            SaveStatus = filePath is null ? "示例书稿"
                : adapted > 0 ? $"已打开 · 轨道自动适配 {adapted} 段" : "已打开";
        }

        /// <summary>
        /// 加载工程时，为没有指定头像（或头像 id 已失效）的人物分配内置插画头像；
        /// 同一工程分配结果稳定，人物之间尽量不重复。
        /// </summary>
        private static void AssignDefaultAvatars(NovelProject project)
        {
            var all = AvatarCatalog.Items
                .Where(a => a.Group == AvatarCatalog.ImageGroup)
                .ToArray();
            if (all.Length == 0 || project.Characters.Count == 0) return;

            var rng = new Random((project.Title ?? "").GetHashCode(StringComparison.Ordinal));
            string[] Shuffle(IEnumerable<AvatarItem> source) =>
                source.Select(a => a.Id).OrderBy(_ => rng.Next()).ToArray();
            var male = Shuffle(all.Where(a => a.Gender == AvatarCatalog.Male));
            var female = Shuffle(all.Where(a => a.Gender == AvatarCatalog.Female));
            var any = Shuffle(all);
            var indices = new Dictionary<string, int>
            {
                [""] = 0,
                [AvatarCatalog.Male] = 0,
                [AvatarCatalog.Female] = 0,
            };

            foreach (var c in project.Characters)
            {
                if (!string.IsNullOrWhiteSpace(c.Avatar) && AvatarCatalog.Find(c.Avatar) is not null) continue;
                var key = c.Gender == AvatarCatalog.Male || c.Gender == AvatarCatalog.Female
                    ? c.Gender
                    : "";
                var pool = key switch
                {
                    AvatarCatalog.Male => male,
                    AvatarCatalog.Female => female,
                    _ => any,
                };
                if (pool.Length == 0) pool = any;
                var index = indices[key];
                indices[key] = index + 1;
                c.Avatar = pool[index % pool.Length];
            }
        }

        /// <summary>把界面集合回写到可序列化对象。</summary>
        public NovelProject CollectProject()
        {
            Project.Volumes = Volumes.ToList();
            Project.Characters = Characters.ToList();
            Project.Relationships = Relationships.ToList();
            Project.WorldTerms = WorldTerms.ToList();
            Project.Notes = Notes.ToList();
            Project.TimelineEvents = TimelineEvents.ToList();
            Project.Scenes = Scenes.ToList();
            Project.Assets = ProjectAssets.Assets.ToList();
            Project.TodayBase = TodayWords;
            Project.TodayDate = DateTime.Now.ToString("yyyy-MM-dd");
            return Project;
        }

        public void RebuildTree()
        {
            var kw = TreeFilterText?.Trim() ?? "";
            TreeNodes.Clear();
            foreach (var v in Volumes)
            {
                IEnumerable<Chapter> chapters = v.Chapters;
                if (kw.Length > 0)
                {
                    chapters = chapters.Where(c =>
                        c.Title.Contains(kw, StringComparison.OrdinalIgnoreCase)
                        || c.Summary.Contains(kw, StringComparison.OrdinalIgnoreCase));
                    if (!chapters.Any()) continue;
                }
                TreeNodes.Add(new VolumeNode
                {
                    Source = v,
                    Title = v.Title,
                    Chapters = new ObservableCollection<Chapter>(chapters),
                    WordsText = $"{Format(v.Chapters.Sum(c => c.WordCount))} 字",
                    CanAddChapter = kw.Length == 0,
                });
            }
        }

        public Volume? VolumeOf(Chapter chapter) =>
            Volumes.FirstOrDefault(v => v.Chapters.Contains(chapter));

        // ———————————————————— 命令 ————————————————————

        [RelayCommand]
        private void OpenChapter(Chapter? chapter)
        {
            if (chapter is null) return;
            CurrentChapter = chapter;
            CurrentViewKey = "track";
            PersistPrefs();
        }

        // ———— 资源池（角色池 / 事件池） ————

        /// <summary>资源池子页签：chars = 角色池，events = 事件池。</summary>
        [ObservableProperty]
        private string _poolView = "chars";

        /// <summary>当前高亮的资源池卡片 Id（跳转定位用）。</summary>
        [ObservableProperty]
        private Guid _activePoolCardId = Guid.Empty;

        /// <summary>资源池 → 编辑器：按章节 Id 跳转。</summary>
        public void OpenChapterById(Guid id)
        {
            var chapter = Volumes.SelectMany(v => v.Chapters).FirstOrDefault(c => c.Id == id);
            if (chapter is not null) OpenChapter(chapter);
        }

        /// <summary>资源池内部跳转：切到指定子页签并高亮卡片。</summary>
        public void FocusPoolCard(string view, Guid id)
        {
            PoolView = view;
            ActivePoolCardId = id;
        }

        /// <summary>事件 / 角色变更后刷新资源池展示文本与跳转标签。</summary>
        public void RefreshPoolRefs()
        {
            var chapterTitles = Volumes.SelectMany(v => v.Chapters).ToDictionary(c => c.Id, c => c.Title);
            var volumeTitles = Volumes.ToDictionary(v => v.Id, v => v.Title);
            var chapterVolume = Volumes
                .SelectMany(v => v.Chapters.Select(c => (c.Id, v.Title)))
                .ToDictionary(x => x.Item1, x => x.Item2);

            foreach (var e in TimelineEvents)
            {
                e.ChapterRef = e.EffectiveChapterIds.Count > 0
                    ? "→ " + string.Join(" / ", e.EffectiveChapterIds
                        .Where(chapterTitles.ContainsKey)
                        .Select(id => chapterTitles[id]))
                    : "";
                e.VolumeTitle = e.VolumeId is { } vid && volumeTitles.TryGetValue(vid, out var title)
                    ? title
                    : "";
                e.CharacterChips = Characters
                    .Where(c => e.CharacterIds.Contains(c.Id))
                    .Select(c => new PoolChip(c.Id, c.Name))
                    .ToList();
                e.ChapterChips = e.EffectiveChapterIds
                    .Where(chapterTitles.ContainsKey)
                    .Select(id => new PoolChip(id, chapterTitles[id]))
                    .ToList();
            }

            foreach (var character in Characters)
            {
                var volumeCount = character.ChapterIds
                    .Select(id => chapterVolume.TryGetValue(id, out var t) ? t : "")
                    .Where(t => t.Length > 0)
                    .Distinct()
                    .Count();
                var chapterCount = character.ChapterIds.Count;
                var eventCount = TimelineEvents.Count(ev => ev.CharacterIds.Contains(character.Id));
                character.StatsText = $"参演 {volumeCount} 卷 / {chapterCount} 章 · 参与 {eventCount} 个事件";
                character.EventChips = TimelineEvents
                    .Where(ev => ev.CharacterIds.Contains(character.Id))
                    .Select(ev => new PoolChip(ev.Id, ev.DisplayTitle))
                    .ToList();
                character.ChapterChips = character.ChapterIds
                    .Where(chapterTitles.ContainsKey)
                    .Select(id => new PoolChip(id, chapterTitles[id]))
                    .ToList();
            }
            foreach (var scene in Scenes)
            {
                var chapterCount = scene.ChapterIds.Count;
                var charCount = scene.CharIds.Count;
                var eventCount = scene.EventIds.Count;
                var bgmName = BgmCatalog.Find(scene.BgmId)?.Name;
                scene.StatsText = $"关联 {chapterCount} 章 · {charCount} 位角色 · {eventCount} 个事件"
                    + (bgmName is null ? "" : $" · BGM《{bgmName}》");
                scene.ChapterChips = scene.ChapterIds
                    .Where(chapterTitles.ContainsKey)
                    .Select(id => new PoolChip(id, chapterTitles[id]))
                    .ToList();
                scene.CharChips = scene.CharIds
                    .Where(id => Characters.Any(c => c.Id == id))
                    .Select(id => new PoolChip(id, Characters.First(c => c.Id == id).Name))
                    .ToList();
                scene.EventChips = TimelineEvents
                    .Where(ev => scene.EventIds.Contains(ev.Id))
                    .Select(ev => new PoolChip(ev.Id, ev.DisplayTitle))
                    .ToList();
            }

            OnPropertyChanged(nameof(TimelineEvents));
            RebuildTimelineGroups();
            RefreshRelScope();
            RefreshChapterSide();
        }

        /// <summary>时间线按分卷分组的展示集合（含「未归属」孤组）。</summary>
        public ObservableCollection<TimelineGroupNode> TimelineGroups { get; } = new();

        private void RebuildTimelineGroups()
        {
            TimelineGroups.Clear();
            foreach (var volume in Volumes)
            {
                var group = new TimelineGroupNode
                {
                    Title = volume.Title,
                    Events = new ObservableCollection<TimelineEvent>(
                        TimelineEvents.Where(e => e.VolumeId == volume.Id)),
                };
                if (group.Events.Count > 0) TimelineGroups.Add(group);
            }
            var orphans = TimelineEvents.Where(e =>
                e.VolumeId is null || !Volumes.Any(v => v.Id == e.VolumeId)).ToList();
            if (orphans.Count > 0)
            {
                TimelineGroups.Add(new TimelineGroupNode
                {
                    Title = "未归属分卷",
                    Events = new ObservableCollection<TimelineEvent>(orphans),
                });
            }
            OnPropertyChanged(nameof(TimelineGroups));
        }

        [RelayCommand]
        private void SwitchView(string key)
        {
            CurrentViewKey = key;
            PersistPrefs();
        }

        [RelayCommand]
        private void SwitchSide(string key)
        {
            SideTab = key;
            PersistPrefs();
        }

        /// <summary>
        /// 章节树每卷末尾空白行输入标题后新建章节。直接写入 Volume.Chapters
        /// （TreeNodes 只是搜索用的快照），并自动打开新章节。
        /// </summary>
        public Chapter? AddChapterToVolume(Volume? volume, string title)
        {
            var name = title?.Trim() ?? "";
            if (name.Length == 0) return null; // 空标题视为放弃，不产生「未命名」章节

            volume ??= Volumes.FirstOrDefault();
            if (volume is null)
            {
                volume = new Volume { Title = "第一卷" };
                Volumes.Add(volume);
            }

            var chapter = new Chapter
            {
                Title = name,
                Status = ChapterStatus.Draft,
                Rtf = RtfText.FromParagraphs("（开始写下你的故事…）"),
            };
            volume.Chapters.Add(chapter);
            CurrentChapter = chapter;
            CurrentViewKey = "track";
            RebuildTree();
            RefreshCounts();
            RefreshRelScope();
            RefreshPoolRefs();
            PersistPrefs();
            SaveStatus = "未保存";
            return chapter;
        }

        [RelayCommand]
        private async Task OpenProjectAsync() => await OpenProjectInteractiveAsync();

        /// <summary>弹出打开对话框装载工程；成功返回 true（启动台与菜单共用）。</summary>
        public async Task<bool> OpenProjectInteractiveAsync()
        {
            try
            {
                var project = await ProjectService.OpenAsync();
                if (project is null) return false;
                // 解析出空卷工程多半是字段名或结构不符合规范（所有字段都取了默认值）；
                // 明确提示，而不是进入一片空白的主界面。
                if (project.Volumes.Count == 0)
                {
                    await ShowOpenErrorAsync(
                        "工程文件里没有卷和章节数据，或字段名不符合 .mojiang 格式规范。\n\n" +
                        "请确认文件为 UTF-8 JSON、顶层含 volumes 数组（camelCase 字段名），" +
                        "也可对照「工程文件格式规范」里的最小合法样例。");
                    return false;
                }
                var sourcePath = ProjectService.LastOpenedPath;
                // 外部工程先复制进应用内部工程库：之后保存 / 资源 / 最近记录都指向库内副本，
                // 不再就地改写用户目录里的原件；复制失败时回退为就地打开原件。
                var libraryPath = string.IsNullOrWhiteSpace(sourcePath)
                    ? null
                    : await ProjectService.ImportToLibraryAsync(project, sourcePath);
                LoadProject(project, libraryPath ?? sourcePath);
                PersistPrefs();
                if (libraryPath is not null
                    && !string.Equals(libraryPath, sourcePath, StringComparison.OrdinalIgnoreCase))
                    SaveStatus = "已导入工程库";
                else if (libraryPath is null)
                    SaveStatus = "已打开（复制到工程库失败）";
                return true;
            }
            catch (Exception ex)
            {
                SaveStatus = "打开失败";
                await ShowOpenErrorAsync("工程文件解析失败：" + ex.Message);
                return false;
            }
        }

        private static async Task ShowOpenErrorAsync(string message)
        {
            await new ContentDialog
            {
                Title = "无法打开工程文件",
                CloseButtonText = "关闭",
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new TextBlock
                {
                    Width = 420,
                    TextWrapping = TextWrapping.Wrap,
                    Text = message,
                },
            }.ShowAsync();
        }

        /// <summary>按路径直接打开工程（启动台「最近项目」用）；失败返回 false。</summary>
        public bool OpenProjectFromPath(string path)
        {
            var project = ProjectService.TryLoadFromPath(path);
            if (project is null) return false;
            LoadProject(project, path);
            PersistPrefs();
            return true;
        }

        /// <summary>进入内置样例工程《星海拾遗》；未保存的修改先静默落盘，viewKey 可指定首屏视图。</summary>
        public async Task LoadSampleProjectAsync(string? viewKey = null)
        {
            if (SaveStatus == "未保存") await SaveProjectAsync();
            LoadProject(SampleData.Create(), null);
            if (viewKey is not null) CurrentViewKey = viewKey;
            PersistPrefs();
        }

        /// <summary>另存为新的工程文件并接管后续保存路径。</summary>
        [RelayCommand]
        private async Task SaveProjectAsAsync()
        {
            try
            {
                var path = await ProjectService.SaveAsAsync(CollectProject(), Project.Title);
                if (path is not null)
                {
                    CurrentFilePath = path;
                    OnPropertyChanged(nameof(CurrentFilePath));
                    ProjectAssets.Relocate(path);   // 资源目录随工程另存为一起搬迁
                    SaveStatus = $"已保存 {DateTime.Now:HH:mm}";
                }
                PersistPrefs();
            }
            catch (Exception ex)
            {
                SaveStatus = $"保存失败：{ex.Message}";
            }
        }

        /// <summary>新建空白工程（当前工程未保存时先静默落盘），可带题材模板开场白。</summary>
        public async Task NewProjectAsync(string title, string templateKey = "blank")
        {
            if (SaveStatus == "未保存") await SaveProjectAsync();

            var project = new NovelProject
            {
                Title = string.IsNullOrWhiteSpace(title) ? "未命名小说" : title.Trim(),
            };
            var tpl = Templates.GetValueOrDefault(
                templateKey, Templates["blank"]);
            var volume = new Volume { Title = tpl.Volume };
            volume.Chapters.Add(new Chapter { Title = tpl.Chapter, Rtf = ToRtfParagraph(tpl.Opening) });
            project.Volumes.Add(volume);

            LoadProject(project, null);
            PersistPrefs();
        }

        /// <summary>新建作品模板（卷名 / 章名 / 开场白），与原型启动台一致。</summary>
        private static readonly Dictionary<string, (string Volume, string Chapter, string Opening)> Templates = new()
        {
            ["blank"] = ("第一卷", "第一章 未命名", ""),
            ["scifi"] = ("第一卷 启航", "第一章 信号",
                "深空监听站第 4471 次例行扫描时，耳机里出现了一段不属于任何已知文明的脉冲。值班的年轻观察员盯着波形图，忽然觉得那节奏像极了心跳。"),
            ["mystery"] = ("第一卷 迷雾", "第一章 深夜来电",
                "凌晨两点四十七分，手机响了。来电显示是一串空号——而接通的那头，传来她失踪前说过的最后一句话。"),
            ["urban"] = ("第一卷 城市", "第一章 早晨九点",
                "早高峰的地铁把每个人装进相同的姿势里，只有陈屿的书包夹层里，装着一封写给十年后自己的信。"),
            ["xianxia"] = ("第一卷 入门", "第一章 下山",
                "师父说，山下的世界比剑更险。十六岁的沈云舟背起行囊走出山门，把这句话当作了下山后的第一道心法。"),
        };

        /// <summary>纯文本包装为 RichEditBox 可解析的最简 RTF 段落。</summary>
        private static string ToRtfParagraph(string text)
        {
            var sb = new System.Text.StringBuilder(
                "{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Segoe UI;}}\\fs22 ");
            foreach (var ch in text)
            {
                if (ch is '\\' or '{' or '}') sb.Append('\\').Append(ch);
                else if (ch == '\n') sb.Append("\\par ");
                else if (ch > 127) sb.Append("\\u").Append((int)ch).Append('?');
                else sb.Append(ch);
            }
            sb.Append("\\par}");
            return sb.ToString();
        }

        /// <summary>记录最近打开的工程路径（去重、最新在前、最多 8 条）。</summary>
        private void RememberRecent(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            var prefs = PreferencesService.Current;
            prefs.RecentProjects.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
            prefs.RecentProjects.Insert(0, path);
            if (prefs.RecentProjects.Count > 8) prefs.RecentProjects.RemoveRange(8, prefs.RecentProjects.Count - 8);
            PreferencesService.Save();
        }

        [RelayCommand]
        private async Task SaveProjectAsync()
        {
            try
            {
                if (CurrentFilePath.Length > 0)
                {
                    await ProjectService.SaveToPathAsync(CollectProject(), CurrentFilePath);
                    ProjectAssets.Relocate(CurrentFilePath);
                    SaveStatus = $"已保存 {DateTime.Now:HH:mm}";
                }
                else
                {
                    var path = await ProjectService.SaveAsAsync(CollectProject(), Project.Title);
                    if (path is not null)
                    {
                        CurrentFilePath = path;
                        OnPropertyChanged(nameof(CurrentFilePath));
                        ProjectAssets.Relocate(path);
                        SaveStatus = $"已保存 {DateTime.Now:HH:mm}";
                    }
                }
                PersistPrefs();
            }
            catch (Exception ex)
            {
                SaveStatus = $"保存失败：{ex.Message}";
            }
        }

        [RelayCommand]
        private async Task ExportAsync()
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
            picker.SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary;
            var invalid = Path.GetInvalidFileNameChars();
            var safe = string.IsNullOrWhiteSpace(Project.Title)
                ? "未命名小说"
                : string.Join('_', Project.Title.Split(invalid, StringSplitOptions.RemoveEmptyEntries));
            picker.SuggestedFileName = safe;
            picker.FileTypeChoices.Add("EPUB 电子书", new List<string> { ".epub" });
            picker.FileTypeChoices.Add("Word 文档", new List<string> { ".docx" });
            picker.FileTypeChoices.Add("文本文件", new List<string> { ".txt" });

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            foreach (var volume in Volumes)
            {
                foreach (var chapter in volume.Chapters)
                {
                    chapter.EnsurePlainText();
                }
            }
            await Services.ExportService.ExportAsync(file.Path, CollectProject(), Volumes.ToList());
            SaveStatus = $"已导出 {DateTime.Now:HH:mm}";
        }

        [RelayCommand]
        private async Task AddNoteAsync()
        {
            var dialog = new ContentDialog
            {
                Title = "新笔记",
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
            };
            var input = new TextBox
            {
                PlaceholderText = "记录写作灵感、待办与伏笔…",
                AcceptsReturn = true,
                Height = 140,
                TextWrapping = TextWrapping.Wrap,
            };
            dialog.Content = input;
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(input.Text))
            {
                Notes.Insert(0, new Note { Text = input.Text.Trim() });
                SaveStatus = "未保存";
            }
        }

        [RelayCommand]
        private void DeleteNote(Note? note)
        {
            if (note is null) return;
            Notes.Remove(note);
            SaveStatus = "未保存";
        }

        // ———— 资源池命令（角色池 / 事件池） ————

        private static readonly string[] Palette =
            { "#5B5BD6", "#2E9E6B", "#D98A2B", "#E5484D", "#B8578F", "#5A6B7D" };

        private static readonly string[] GenderChoices = { "未指定", "男", "女" };

        private static ComboBox BuildGenderCombo(string gender) => new()
        {
            ItemsSource = GenderChoices,
            SelectedItem = (gender is "男" or "女") ? gender : "未指定",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        private static string GenderValue(ComboBox combo)
        {
            var value = combo.SelectedItem as string;
            return value is "男" or "女" ? value : "";
        }

        /// <summary>内置头像选择器：按组 / 性别标签页分组，最终选中项保存在 root.Tag。</summary>
        private static StackPanel BuildAvatarPicker(string? initial, string? gender = null)
        {
            var root = new StackPanel { Spacing = 6, Tag = initial ?? "" };
            var buttons = new List<(Button Btn, string Id)>();

            void Mark(string? id)
            {
                root.Tag = id ?? "";
                foreach (var (btn, bid) in buttons)
                {
                    var selected = bid == (id ?? "");
                    btn.BorderThickness = new Thickness(selected ? 2 : 1);
                    btn.BorderBrush = selected
                        ? AppBrush("WenshuAccentBrush")
                        : AppBrush("WenshuStrokeBrush");
                }
            }

            var groups = AvatarCatalog.GenderedGroups().ToList();
            int PreferredTab(string? preferred) => string.IsNullOrWhiteSpace(preferred)
                ? 0
                : Math.Max(0, groups.FindIndex(g => g.Items.Any(a => a.Gender == preferred)));
            var selectedTab = PreferredTab(gender);
            if (AvatarCatalog.Find(initial) is { } currentItem)
            {
                var hit = groups.FindIndex(g => g.Items.Any(a => a.Id == currentItem.Id));
                if (hit >= 0) selectedTab = hit;
            }

            var tabItems = new List<TabViewItem>();
            var tabs = new TabView
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = AppBrush("WenshuPaneBrush"),
                IsAddTabButtonVisible = false,
                TabWidthMode = TabViewWidthMode.SizeToContent,
            };

            foreach (var (title, items) in groups)
            {
                var wrap = new StackPanel { Spacing = 4 };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                foreach (var item in items)
                {
                    var btn = new Button
                    {
                        Tag = item.Id,
                        Width = 46,
                        Height = 40,
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(0),
                        MinHeight = 0,
                        BorderThickness = new Thickness(1),
                        Content = AvatarCatalog.IsImageAvatar(item.Id)
                            ? new Microsoft.UI.Xaml.Shapes.Ellipse
                            {
                                Width = 34,
                                Height = 34,
                                Fill = AvatarCatalog.ImageBrushOf(item.Id, 72),
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center,
                            }
                            : (object)new TextBlock
                            {
                                Text = item.Glyph,
                                FontSize = 20,
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center,
                            },
                    };
                    ToolTipService.SetToolTip(btn, item.Gender.Length > 0
                        ? $"{item.Label} · {item.Gender}"
                        : item.Label);
                    buttons.Add((btn, item.Id));
                    row.Children.Add(btn);
                    if (row.Children.Count == 7)
                    {
                        wrap.Children.Add(row);
                        row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                    }
                }
                if (row.Children.Count > 0) wrap.Children.Add(row);

                var tab = new TabViewItem
                {
                    Header = title,
                    FontSize = 11,
                    IsClosable = false,
                    Content = new ScrollViewer
                    {
                        Height = 190,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                        Content = wrap,
                    },
                };
                tabItems.Add(tab);
                tabs.TabItems.Add(tab);
            }

            void SelectTab()
            {
                if (tabItems.Count > 0)
                    tabs.SelectedItem = tabItems[Math.Clamp(selectedTab, 0, tabItems.Count - 1)];
            }
            SelectTab();
            tabs.Loaded += (_, _) => SelectTab();
            root.Children.Add(tabs);

            // 「无头像」：回退姓氏首字
            var clearRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var clearBtn = new Button
            {
                Tag = "",
                Width = 46,
                Height = 40,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(0),
                MinHeight = 0,
                BorderThickness = new Thickness(1),
                Content = new TextBlock
                {
                    Text = "✕",
                    FontSize = 14,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = AppBrush("WenshuInkTertiaryBrush"),
                },
            };
            ToolTipService.SetToolTip(clearBtn, "无头像（显示姓氏首字）");
            buttons.Add((clearBtn, ""));
            clearRow.Children.Add(clearBtn);
            clearRow.Children.Add(new TextBlock
            {
                Text = "清空头像，显示姓氏首字",
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = AppBrush("WenshuInkTertiaryBrush"),
            });
            root.Children.Add(clearRow);

            foreach (var (btn, id) in buttons)
            {
                var captured = id;
                btn.Click += (_, _) => Mark(captured);
            }
            Mark(initial);
            return root;
        }

        /// <summary>递归收集面板中的按钮（头像选择器读取用）。</summary>
        private static IEnumerable<Button> DescendantButtons(System.Collections.Generic.IEnumerable<UIElement> children)
        {
            foreach (var child in children)
            {
                switch (child)
                {
                    case Button b:
                        yield return b;
                        break;
                    case Panel panel:
                        foreach (var b in DescendantButtons(panel.Children)) yield return b;
                        break;
                    case TabView tv:
                        foreach (var item in tv.TabItems.OfType<TabViewItem>())
                            if (item.Content is UIElement tabContent)
                                foreach (var b in DescendantButtons(new[] { tabContent })) yield return b;
                        break;
                    case ContentControl cc when cc.Content is UIElement inner:
                        foreach (var b in DescendantButtons(new[] { inner })) yield return b;
                        break;
                }
            }
        }

        /// <summary>读取头像选择器最终选中项。</summary>
        private static string? chosenAvatar(StackPanel picker)
        {
            if (picker.Tag is string tag) return tag.Length > 0 ? tag : null;
            var btn = DescendantButtons(picker.Children).FirstOrDefault(b => b.BorderThickness.Left > 1);
            return btn?.Tag as string is { Length: > 0 } id ? id : null;
        }

        /// <summary>色板行：点击选择颜色。</summary>
        private static StackPanel BuildPalette(string initial, out Action<string> apply)
        {
            var chosen = initial;
            StackPanel row = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
            Button? first = null;
            var buttons = new List<(Button Btn, string Hex)>();
            foreach (var hex in Palette)
            {
                var btn = new Button
                {
                    Tag = hex,
                    Width = 44,
                    Height = 26,
                    CornerRadius = new CornerRadius(6),
                    Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(HexColor(hex)),
                };
                buttons.Add((btn, hex));
                row.Children.Add(btn);
            }
            void Mark(string hex)
            {
                chosen = hex;
                foreach (var (btn, h) in buttons)
                {
                    btn.BorderThickness = h == hex ? new Thickness(2.5) : new Thickness(1);
                }
            }
            foreach (var (btn, hex) in buttons)
            {
                btn.Click += (_, _) => Mark(hex);
            }
            Mark(initial);
            apply = hex => Mark(hex);
            return row;
        }

        private static Windows.UI.Color HexColor(string hex)
        {
            var value = (hex ?? "").TrimStart('#');
            if (value.Length == 6
                && byte.TryParse(value[..2], System.Globalization.NumberStyles.HexNumber, null, out var r)
                && byte.TryParse(value.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
                && byte.TryParse(value.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
            {
                return Windows.UI.Color.FromArgb(255, r, g, b);
            }
            return Windows.UI.Color.FromArgb(255, 105, 105, 105);
        }

        /// <summary>按卷分组的章节多选 chips；返回面板并同步 draft。</summary>
        private StackPanel BuildChapterPicker(List<Guid> draft)
        {
            var root = new StackPanel { Spacing = 8 };
            foreach (var volume in Volumes)
            {
                root.Children.Add(new TextBlock
                {
                    Text = volume.Title,
                    FontSize = 11.5,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = AppBrush("WenshuInkSecondaryBrush"),
                    Margin = new Thickness(0, 2, 0, 0),
                });
                var chips = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                };
                foreach (var chapter in volume.Chapters)
                {
                    var toggle = new ToggleButton
                    {
                        Content = chapter.Title,
                        Tag = chapter.Id,
                        IsChecked = draft.Contains(chapter.Id),
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(9, 4, 9, 5),
                        FontSize = 11.5,
                        MinHeight = 0,
                    };
                    toggle.Click += (_, _) =>
                    {
                        if (toggle.Tag is not Guid id) return;
                        if (draft.Contains(id)) draft.Remove(id); else draft.Add(id);
                    };
                    chips.Children.Add(toggle);
                }
                root.Children.Add(chips);
            }
            return root;
        }

        /// <summary>角色多选 chips（颜色标记），同步 draft。</summary>
        private StackPanel BuildCharacterPicker(List<Guid> draft)
        {
            var chips = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
            };
            foreach (var character in Characters)
            {
                var toggle = new ToggleButton
                {
                    Content = character.Name,
                    Tag = character.Id,
                    IsChecked = draft.Contains(character.Id),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(9, 4, 9, 5),
                    FontSize = 11.5,
                    MinHeight = 0,
                };
                toggle.Click += (_, _) =>
                {
                    if (toggle.Tag is not Guid id) return;
                    if (draft.Contains(id)) draft.Remove(id); else draft.Add(id);
                };
                chips.Children.Add(toggle);
            }
            return chips;
        }

        private static Microsoft.UI.Xaml.Media.Brush AppBrush(string key) =>
            Application.Current.Resources.TryGetValue(key, out var v) && v is Microsoft.UI.Xaml.Media.Brush b
                ? b
                : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Gray);

        /// <summary>「设计」→ 右侧滑入角色设计抽屉（原型 7.2 / 8.1）。</summary>
        [RelayCommand]
        private void EditCharacter(Character? character)
        {
            if (character is not null) UiShell.Design(character);
        }

        [RelayCommand]
        private async Task AddEventAsync()
        {
            var e = new TimelineEvent { Color = Palette[0] };
            if (await EditEventDialogAsync(e, "新建事件"))
            {
                TimelineEvents.Insert(0, e);
                RefreshPoolRefs();
                SaveStatus = "未保存";
            }
        }

        /// <summary>「设计」→ 右侧滑入事件设计抽屉（原型 7.3 / 8.1）。</summary>
        [RelayCommand]
        private void EditEvent(TimelineEvent? e)
        {
            if (e is not null) UiShell.Design(e);
        }

        private async Task<bool> EditEventDialogAsync(TimelineEvent e, string title)
        {
            var titleBox = new TextBox { PlaceholderText = "事件标题", Text = e.Title };
            var date = new TextBox { PlaceholderText = "故事内日期，如：星历 2147.03.12", Text = e.Date };
            var type = new ComboBox
            {
                ItemsSource = TimelineEvent.ETypes,
                SelectedItem = TimelineEvent.ETypes.Contains(e.EType) ? e.EType : TimelineEvent.ETypes[0],
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var desc = new TextBox
            {
                PlaceholderText = "事件概述…",
                AcceptsReturn = true,
                Height = 90,
                TextWrapping = TextWrapping.Wrap,
                Text = e.Text,
            };
            var volume = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = Volumes.Select(v => v.Title).ToList(),
                SelectedIndex = e.VolumeId is { } vid
                    ? Volumes.IndexOf(Volumes.FirstOrDefault(v => v.Id == vid))
                    : 0,
            };
            var palette = BuildPalette(e.Color, out var _);
            var charDraft = e.CharacterIds.ToList();
            var chapterDraft = e.EffectiveChapterIds.ToList();

            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(titleBox);
            panel.Children.Add(date);
            panel.Children.Add(type);
            panel.Children.Add(volume);
            panel.Children.Add(desc);
            panel.Children.Add(new TextBlock { Text = "颜色", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(palette);
            panel.Children.Add(new TextBlock { Text = "关联角色", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(BuildCharacterPicker(charDraft));
            panel.Children.Add(new TextBlock { Text = "关联章节", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(BuildChapterPicker(chapterDraft));

            var dialog = new ContentDialog
            {
                Title = title,
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new ScrollViewer
                {
                    MaxHeight = 480,
                    Content = panel,
                },
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;

            e.Title = titleBox.Text.Trim();
            e.Date = date.Text.Trim();
            e.EType = type.SelectedItem as string ?? "";
            e.Text = desc.Text.Trim();
            e.Color = palette.Children.OfType<Button>()
                .FirstOrDefault(b => b.BorderThickness.Left > 1)?.Tag as string ?? e.Color;
            var volIndex = volume.SelectedIndex;
            e.VolumeId = volIndex >= 0 && volIndex < Volumes.Count ? Volumes[volIndex].Id : null;
            e.CharacterIds = charDraft;
            e.ChapterIds = chapterDraft;
            if (e.ChapterIds.Count > 0) e.ChapterId = e.ChapterIds[0];
            return true;
        }

        /// <summary>「关联」→ 事件关联弹窗（原型 8.3：字段 + 角色 / 章节 chips）。</summary>
        [RelayCommand]
        private async Task LinkEventAsync(TimelineEvent? e)
        {
            if (e is null) return;
            if (await EditEventDialogAsync(e, $"关联 · {e.DisplayTitle}"))
            {
                RefreshPoolRefs();
                SaveStatus = "未保存";
            }
        }

        /// <summary>「关联」→ 角色关联弹窗（原型 8.2：头像 + 字段 + 音色 / 主色 / 参演章节）。</summary>
        [RelayCommand]
        private async Task LinkCharacterAsync(Character? character)
        {
            if (character is null) return;
            var name = new TextBox { PlaceholderText = "姓名", Text = character.Name };
            var role = new TextBox { PlaceholderText = "身份", Text = character.Role };
            var genderCombo = BuildGenderCombo(character.Gender);
            var desc = new TextBox
            {
                PlaceholderText = "人物简介…",
                AcceptsReturn = true,
                Height = 100,
                TextWrapping = TextWrapping.Wrap,
                Text = character.Description,
            };
            var tags = new TextBox { PlaceholderText = "标签（逗号分隔）", Text = character.Tags };
            var avatarPicker = BuildAvatarPicker(character.Avatar, character.Gender);
            var voiceOptions = new List<Services.VoiceCatalog.VoiceOption> { new("", "自动分配") };
            voiceOptions.AddRange(Services.VoiceCatalog.CharacterVoices);
            var voiceCombo = new ComboBox
            {
                ItemsSource = voiceOptions,
                DisplayMemberPath = "Label",
                SelectedValuePath = "Id",
                SelectedValue = character.Voice,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var palette = BuildPalette(character.Color, out var _);
            var chapterDraft = character.ChapterIds.ToList();

            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(name);
            panel.Children.Add(role);
            panel.Children.Add(new TextBlock { Text = "性别", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(genderCombo);
            panel.Children.Add(desc);
            panel.Children.Add(tags);
            panel.Children.Add(new TextBlock { Text = "内置头像（标签分组）", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(avatarPicker);
            panel.Children.Add(new TextBlock { Text = "配音音色（旁白固定晓伊）", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(voiceCombo);
            panel.Children.Add(new TextBlock { Text = "卡片主色", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(palette);
            panel.Children.Add(new TextBlock
            {
                Text = "参演章节",
                FontSize = 11.5,
                Foreground = AppBrush("WenshuInkSecondaryBrush"),
            });
            panel.Children.Add(BuildChapterPicker(chapterDraft));

            var dialog = new ContentDialog
            {
                Title = $"关联 · {character.Name}",
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new ScrollViewer { MaxHeight = 460, Content = panel },
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            character.Name = name.Text.Trim();
            character.Role = role.Text.Trim();
            character.Gender = GenderValue(genderCombo);
            character.Description = desc.Text.Trim();
            character.Tags = tags.Text.Trim();
            character.Avatar = chosenAvatar(avatarPicker);
            character.Color = palette.Children.OfType<Button>()
                .FirstOrDefault(b => b.BorderThickness.Left > 1)?.Tag as string ?? character.Color;
            character.Voice = (voiceCombo.SelectedValue as string ?? "").Trim();
            character.ChapterIds = chapterDraft;
            RefreshPoolRefs();
            SaveStatus = "未保存";
            // 人物音色变化会影响台词合成，自动在后台更新本章配音
            UiShell.Track?.RefreshFromDesign();
        }

        // ———— 场景池命令 ————

        /// <summary>事件多选 chips（颜色标记），同步 draft。</summary>
        private StackPanel BuildEventPicker(List<Guid> draft)
        {
            var chips = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
            };
            foreach (var evt in TimelineEvents)
            {
                var toggle = new ToggleButton
                {
                    Content = evt.DisplayTitle,
                    Tag = evt.Id,
                    IsChecked = draft.Contains(evt.Id),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(9, 4, 9, 5),
                    FontSize = 11.5,
                    MinHeight = 0,
                };
                toggle.Click += (_, _) =>
                {
                    if (toggle.Tag is not Guid id) return;
                    if (draft.Contains(id)) draft.Remove(id); else draft.Add(id);
                };
                chips.Children.Add(toggle);
            }
            return chips;
        }

        // ———————————————————— 场景编号 ————————————————————

        /// <summary>编号格式：S001、S002…（按项目内最大序号递增）。</summary>
        private const string SceneNumberPrefix = "S";
        private const int SceneNumberDigits = 3;

        private static bool TryParseSceneNumber(string? number, out int seq)
        {
            seq = 0;
            if (string.IsNullOrWhiteSpace(number)) return false;
            var text = number.Trim();
            if (!text.StartsWith(SceneNumberPrefix, StringComparison.OrdinalIgnoreCase)) return false;
            return int.TryParse(text[SceneNumberPrefix.Length..], out seq) && seq > 0;
        }

        private static string FormatSceneNumber(int seq) =>
            SceneNumberPrefix + seq.ToString($"D{SceneNumberDigits}");

        /// <summary>下一个可用场景编号：取现有编号中的最大序号 + 1。</summary>
        private string NextSceneNumber()
        {
            var max = 0;
            foreach (var s in Scenes)
                if (TryParseSceneNumber(s.Number, out var seq) && seq > max) max = seq;
            return FormatSceneNumber(max + 1);
        }

        /// <summary>为缺少编号的场景按集合顺序补号（兼容旧存档与示例数据）。</summary>
        private void EnsureSceneNumbers()
        {
            var used = new HashSet<int>();
            foreach (var s in Scenes)
                if (TryParseSceneNumber(s.Number, out var seq)) used.Add(seq);
            var next = 1;
            foreach (var s in Scenes)
            {
                if (!string.IsNullOrWhiteSpace(s.Number)) continue; // 保留已有编号（含用户自定义）
                while (used.Contains(next)) next++;
                s.Number = FormatSceneNumber(next);
                used.Add(next);
            }
        }

        [RelayCommand]
        private async Task AddSceneAsync() => await CreateSceneAsync();

        /// <summary>
        /// 弹出「新建场景」对话框，返回新建的场景（取消返回 null）。
        /// 传入 chapterId 时在关联章节选择器中预选该章节，供轨道场景带「新建场景」直接关联本章。
        /// </summary>
        public async Task<Scene?> CreateSceneAsync(Guid? chapterId = null)
        {
            var scene = new Scene { Color = Palette[1], Number = NextSceneNumber() };
            if (chapterId is { } id) scene.ChapterIds.Add(id);
            if (await EditSceneDialogAsync(scene, "新建场景") != "saved") return null;
            Scenes.Add(scene);
            RefreshPoolRefs();
            RefreshChapterSide();
            SaveStatus = "未保存";
            // 场景背景音配置变化后自动刷新 BGM 波形并在后台更新本章配音
            UiShell.Track?.RefreshFromDesign();
            return scene;
        }

        /// <summary>
        /// 直接新建场景并收入场景池（轨道场景带右键「直接添加场景」用），不弹设计抽屉。
        /// 按序自动命名、关联指定章节、刷新资源池与本章侧栏，返回新场景供轨道标注。
        /// </summary>
        public Scene AddQuickScene(Guid? chapterId = null)
        {
            var n = 1;
            while (Scenes.Any(s => s.Name == $"新场景 {n}")) n++;
            var scene = new Scene
            {
                Number = NextSceneNumber(),
                Name = $"新场景 {n}",
                Color = Palette[Scenes.Count % Palette.Length],
            };
            if (chapterId is { } id) scene.ChapterIds.Add(id);
            Scenes.Add(scene);
            RefreshPoolRefs();
            SaveStatus = "未保存";
            return scene;
        }

        /// <summary>「设计」→ 右侧滑入场景设计抽屉（原型 7.4 / 8.1）。</summary>
        [RelayCommand]
        private void EditScene(Scene? scene)
        {
            if (scene is not null) UiShell.Design(scene);
        }

        /// <summary>「关联」→ 场景关联弹窗（原型 8.3：字段 + 章节 / 角色 / 事件 chips）。</summary>
        [RelayCommand]
        private async Task LinkSceneAsync(Scene? scene)
        {
            if (scene is null) return;
            var result = await EditSceneDialogAsync(scene, $"编辑关联 · {scene.Name}");
            if (result != "cancelled")
            {
                RefreshPoolRefs();
                SaveStatus = "未保存";
                // 场景配乐 / 音量 / 循环等配置变化后自动在后台更新音频
                UiShell.Track?.RefreshFromDesign();
            }
        }

        /// <summary>场景设计抽屉（1 基本信息 / 2 环境氛围 / 3 配乐 / 4 关联）。返回 saved / deleted / cancelled。</summary>
        private async Task<string> EditSceneDialogAsync(Scene scene, string title)
        {
            var number = new TextBox { Header = "场景编号（自动生成）", Text = scene.Number };
            var name = new TextBox { PlaceholderText = "场景名，如：钟楼下的修理铺", Text = scene.Name };
            var stype = new ComboBox
            {
                ItemsSource = Scene.STypes,
                SelectedItem = Scene.STypes.Contains(scene.SType) ? scene.SType : Scene.STypes[0],
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var emoji = new TextBox { PlaceholderText = "一个 emoji，如 🏚 ✦ 🌊", Text = scene.Emoji, MaxLength = 4 };
            var desc = new TextBox
            {
                PlaceholderText = "场景描述…",
                AcceptsReturn = true,
                Height = 90,
                TextWrapping = TextWrapping.Wrap,
                Text = scene.Description,
            };
            var time = new TextBox { PlaceholderText = "时间，如：黄昏 / 深夜", Text = scene.Time };
            var weather = new TextBox { PlaceholderText = "天气，如：小雨 / 雾", Text = scene.Weather };
            var light = new TextBox { PlaceholderText = "光线，如：暖黄台灯 / 冷白月光", Text = scene.Light };
            var mood = new TextBox { PlaceholderText = "情绪基调，如：压抑 / 温暖", Text = scene.Mood };
            var tags = new TextBox { PlaceholderText = "标签（逗号分隔）", Text = scene.Tags };
            var palette = BuildPalette(scene.Color, out var _);

            var bgmList = new List<object?> { null };
            foreach (var t in BgmCatalog.AllTracks) bgmList.Add(t);
            var bgm = new ComboBox
            {
                Header = "BGM 预设",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = bgmList,
                SelectedItem = BgmCatalog.Find(scene.BgmId),
                DisplayMemberPath = "Name",
            };
            var volume = new Slider
            {
                Header = "BGM 音量",
                Minimum = 0,
                Maximum = 1,
                StepFrequency = 0.1,
                Value = scene.BgmVolume,
            };
            var loop = new CheckBox { Content = "循环播放", IsChecked = scene.BgmLoop };

            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(number);
            panel.Children.Add(name);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { stype, emoji } });
            panel.Children.Add(desc);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { time, weather } });
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { light, mood } });
            panel.Children.Add(tags);
            panel.Children.Add(new TextBlock { Text = "颜色", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(palette);
            panel.Children.Add(bgm);
            panel.Children.Add(volume);
            panel.Children.Add(loop);

            var chapterDraft = scene.ChapterIds.ToList();
            var charDraft = scene.CharIds.ToList();
            var eventDraft = scene.EventIds.ToList();

            var assocPanel = new StackPanel { Spacing = 10 };
            assocPanel.Children.Add(new TextBlock { Text = "关联章节", FontSize = 12, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            assocPanel.Children.Add(BuildChapterPicker(chapterDraft));
            assocPanel.Children.Add(new TextBlock { Text = "出场角色", FontSize = 12, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            assocPanel.Children.Add(BuildCharacterPicker(charDraft));
            assocPanel.Children.Add(new TextBlock { Text = "关联事件", FontSize = 12, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            assocPanel.Children.Add(BuildEventPicker(eventDraft));

            var root = new StackPanel { Spacing = 16 };
            root.Children.Add(new TextBlock { Text = "1 · 基本信息", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = AppBrush("WenshuAccentBrush") });
            root.Children.Add(panel);
            root.Children.Add(new TextBlock { Text = "2 · 关联", FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = AppBrush("WenshuAccentBrush") });
            root.Children.Add(assocPanel);

            var dialog = new ContentDialog
            {
                Title = title,
                PrimaryButtonText = "保存",
                SecondaryButtonText = "删除场景",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new ScrollViewer { MaxHeight = 520, Content = root },
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Secondary) return "deleted";
            if (result != ContentDialogResult.Primary) return "cancelled";

            scene.Number = number.Text.Trim();
            scene.Name = name.Text.Trim();
            scene.SType = stype.SelectedItem as string ?? scene.SType;
            scene.Emoji = emoji.Text.Trim();
            scene.Description = desc.Text.Trim();
            scene.Time = time.Text.Trim();
            scene.Weather = weather.Text.Trim();
            scene.Light = light.Text.Trim();
            scene.Mood = mood.Text.Trim();
            scene.Tags = tags.Text.Trim();
            scene.Color = palette.Children.OfType<Button>()
                .FirstOrDefault(b => b.BorderThickness.Left > 1)?.Tag as string ?? scene.Color;
            scene.BgmId = (bgm.SelectedItem as BgmTrack)?.Id ?? "";
            scene.BgmVolume = volume.Value;
            scene.BgmLoop = loop.IsChecked == true;
            scene.ChapterIds = chapterDraft;
            scene.CharIds = charDraft;
            scene.EventIds = eventDraft;
            return "saved";
        }

        /// <summary>试听场景 BGM（开关语义）。</summary>
        [RelayCommand]
        private void TrySceneBgm(Scene? scene)
        {
            if (scene is null) return;
            BgmService.Instance.Toggle(scene);
        }

        // ———— 轨道设计 ————

        /// <summary>取章节轨道数据；首次进入时惰性生成（旁白轨 + 本章人物轨 + 事件/场景标注）。</summary>
        public ChapterTrack EnsureChapterTrack(Chapter chapter)
        {
            if (chapter.Track is not null) return chapter.Track;

            var track = new ChapterTrack();
            var ids = new HashSet<Guid> { chapter.Id };

            var laneIndex = 0;
            track.Lanes.Add(new TrackLane
            {
                Name = "旁白",
                Color = "#5A6B7D",
                Clips = { new TrackClip { Start = 1, Dur = 6, Type = "旁白", Label = "旁白" } },
            });
            laneIndex++;

            foreach (var character in Characters)
            {
                if (!CharInScope(character, ids)) continue;
                track.Lanes.Add(new TrackLane
                {
                    CharId = character.Id,
                    Name = character.Name,
                    Color = character.Color,
                    Clips = { new TrackClip { Start = 6 + laneIndex * 4, Dur = 8, Type = "对话", Label = "对话" } },
                });
                laneIndex++;
            }

            var markStart = 2.0;
            foreach (var evt in TimelineEvents)
            {
                if (!EventInScope(evt, ids)) continue;
                track.Events.Add(new TrackMark { RefId = evt.Id, Start = markStart, Dur = 6 });
                markStart += 8;
            }
            var sceneStart = 0.0;
            foreach (var scene in Scenes)
            {
                if (!scene.ChapterIds.Contains(chapter.Id)) continue;
                // 场景默认以 10 秒为一格，首尾相接铺满时间轴
                track.Scenes.Add(new TrackMark { RefId = scene.Id, Start = sceneStart, Dur = 10 });
                sceneStart += 10;
            }

            chapter.Track = track;
            return track;
        }

        [RelayCommand]
        private async Task AddCharacterAsync()
        {
            var name = new TextBox { PlaceholderText = "姓名" };
            var role = new TextBox { PlaceholderText = "主角 / 对手 / 导师 · 身份" };
            var genderCombo = BuildGenderCombo("");
            var desc = new TextBox
            {
                PlaceholderText = "人物简介、性格与动机…",
                AcceptsReturn = true,
                Height = 110,
                TextWrapping = TextWrapping.Wrap,
            };
            var tags = new TextBox { PlaceholderText = "标签（逗号分隔）" };
            var avatarPicker = BuildAvatarPicker(null);
            var voiceOptions = new List<Services.VoiceCatalog.VoiceOption> { new("", "自动分配") };
            voiceOptions.AddRange(Services.VoiceCatalog.CharacterVoices);
            var voiceCombo = new ComboBox
            {
                ItemsSource = voiceOptions,
                DisplayMemberPath = "Label",
                SelectedValuePath = "Id",
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var palette = BuildPalette("#5B5BD6", out var _);
            var chapterDraft = new List<Guid>();
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(name);
            panel.Children.Add(role);
            panel.Children.Add(new TextBlock { Text = "性别", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(genderCombo);
            panel.Children.Add(desc);
            panel.Children.Add(tags);
            panel.Children.Add(new TextBlock { Text = "内置头像（标签分组）", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(avatarPicker);
            panel.Children.Add(new TextBlock { Text = "配音音色（旁白固定晓伊）", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(voiceCombo);
            panel.Children.Add(new TextBlock { Text = "卡片主色", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(palette);
            panel.Children.Add(new TextBlock { Text = "参演章节", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(BuildChapterPicker(chapterDraft));
            var dialog = new ContentDialog
            {
                Title = "添加人物",
                PrimaryButtonText = "添加",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new ScrollViewer { MaxHeight = 480, Content = panel },
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(name.Text)) return;

            var character = new Character
            {
                Name = name.Text.Trim(),
                Role = role.Text.Trim(),
                Gender = GenderValue(genderCombo),
                Description = desc.Text.Trim(),
                Tags = tags.Text.Trim(),
                Avatar = chosenAvatar(avatarPicker),
                Color = palette.Children.OfType<Button>()
                    .FirstOrDefault(b => b.BorderThickness.Left > 1)?.Tag as string ?? "#5B5BD6",
                Voice = (voiceCombo.SelectedValue as string ?? "").Trim(),
                ChapterIds = chapterDraft,
                X = 200 + Random.Shared.Next(0, 380),
                Y = 120 + Random.Shared.Next(0, 280),
            };
            Characters.Add(character);
            CharacterCreated?.Invoke(character);
            PovOptions.Add(name.Text.Trim());
            SaveStatus = "未保存";
        }

        [RelayCommand]
        private async Task AddTermAsync()
        {
            var term = new TextBox { PlaceholderText = "词条名，如：旧城" };
            var desc = new TextBox
            {
                PlaceholderText = "词条释义…",
                AcceptsReturn = true,
                Height = 110,
                TextWrapping = TextWrapping.Wrap,
            };
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(term);
            panel.Children.Add(desc);
            var dialog = new ContentDialog
            {
                Title = "添加设定",
                PrimaryButtonText = "添加",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = panel,
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(term.Text)) return;

            WorldTerms.Add(new WorldTerm { Term = term.Text.Trim(), Description = desc.Text.Trim() });
            SaveStatus = "未保存";
        }

        /// <summary>关系类型 → 默认连线色（与关系图图例一致）。</summary>
        public static string TypeColor(string type) => type switch
        {
            "亲属" or "爱情" => "#B8578F",
            "友情" => "#2E9E6B",
            "敌对" => "#E5484D",
            "师徒" or "同门" => "#D98A2B",
            "上下级" or "同事" => "#5A7A9A",
            _ => "#5A6B7D",
        };

        /// <summary>「+ 新建关系」→ 可拖动关系编辑浮窗（原型 8.4），由浮窗负责校验与保存。</summary>
        [RelayCommand]
        private void AddRelation()
        {
            if (Characters.Count < 2)
            {
                SaveStatus = "请先在右侧「角色」栏添加至少两位人物";
                return;
            }
            UiShell.Relation(null);
        }

        [RelayCommand]
        private void DeleteRelation(Relationship? relation)
        {
            if (relation is null) return;
            var index = Relationships.IndexOf(relation);
            Relationships.Remove(relation);
            if (ActiveRelationIndex == index) ActiveRelationIndex = -1;
            SaveStatus = "未保存";
        }

        /// <summary>「编辑关系」→ 可拖动关系编辑浮窗（原型 8.4）。</summary>
        [RelayCommand]
        private void EditRelation(Relationship? relation)
        {
            if (relation is not null) UiShell.Relation(relation);
        }

        [RelayCommand]
        private void DoSearch()
        {
            SearchResults.Clear();
            var kw = SearchInput?.Trim() ?? "";
            if (kw.Length == 0) return;

            foreach (var chapter in Volumes.SelectMany(v => v.Chapters))
            {
                chapter.EnsurePlainText();
                var titleHit = chapter.Title.Contains(kw, StringComparison.OrdinalIgnoreCase);
                var plain = (chapter.Title + " " + chapter.Summary + " " + chapter.PlainText)
                    .Replace("\r", "").Replace("\n", " ");
                var idx = plain.IndexOf(kw, StringComparison.OrdinalIgnoreCase);
                if (!titleHit && idx < 0) continue;

                string before = "", hit = "", after = "";
                if (idx >= 0)
                {
                    var start = Math.Max(0, idx - 40);
                    var end = Math.Min(plain.Length, idx + kw.Length + 60);
                    before = (start > 0 ? "…" : "") + plain[start..idx];
                    hit = plain[idx..(idx + kw.Length)];
                    after = plain[(idx + kw.Length)..end] + (end < plain.Length ? "…" : "");
                }
                SearchResults.Add(new SearchResult
                {
                    Chapter = chapter,
                    ChapterTitle = chapter.Title,
                    Before = before,
                    Hit = hit,
                    After = after,
                });
            }
        }
    }
}
