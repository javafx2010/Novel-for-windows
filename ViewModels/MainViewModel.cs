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

        // ———— 右侧栏：本章出场人物 / 本章关联事件 ————

        /// <summary>仅当前章节出场的角色。</summary>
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

        /// <summary>按当前章节重算右侧栏三个分区。</summary>
        public void RefreshChapterSide()
        {
            ChapterCharacters.Clear();
            ChapterEvents.Clear();
            ChapterScenes.Clear();
            if (CurrentChapter is { } chapter)
            {
                var ids = new HashSet<Guid> { chapter.Id };
                foreach (var character in Characters)
                {
                    if (CharInScope(character, ids)) ChapterCharacters.Add(character);
                }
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
            SideTab = prefs.LastSideTab;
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

            // 角色 / 事件增删后同步刷新「本章」分区
            Characters.CollectionChanged += (_, _) => RefreshChapterSide();
            TimelineEvents.CollectionChanged += (_, _) => RefreshChapterSide();
            RefreshChapterSide();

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

        partial void OnCurrentChapterChanged(Chapter? value)
        {
            OnPropertyChanged(nameof(BreadcrumbText));
            OnPropertyChanged(nameof(HasCurrentChapter));
            OnPropertyChanged(nameof(ChapterWordsText));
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
            _ => "轨道设计",
        };

        // ———————————————————— 项目装载 ————————————————————

        public void LoadProject(NovelProject project, string? filePath)
        {
            Project = project;
            CurrentFilePath = filePath ?? "";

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
            SaveStatus = filePath is null ? "示例书稿" : "已打开";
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

        [RelayCommand]
        private void NewChapter()
        {
            var volume = Volumes.FirstOrDefault();
            if (volume is null)
            {
                volume = new Volume { Title = "第一卷" };
                Volumes.Add(volume);
            }
            var n = 1;
            foreach (var c in Volumes.SelectMany(v => v.Chapters))
            {
                var m = System.Text.RegularExpressions.Regex.Match(c.Title, @"新章节\s*(\d+)");
                if (m.Success && int.TryParse(m.Groups[1].Value, out var k)) n = Math.Max(n, k + 1);
            }
            var chapter = new Chapter
            {
                Title = $"新章节 {n}",
                Status = ChapterStatus.Draft,
                Rtf = RtfText.FromParagraphs("（开始写下你的故事…）"),
            };
            volume.Chapters.Add(chapter);
            CurrentChapter = chapter;
            CurrentViewKey = "track";
            RebuildTree();
            RefreshCounts();
            RefreshRelScope();
            SaveStatus = "未保存";
        }

        [RelayCommand]
        private async Task OpenProjectAsync()
        {
            var project = await ProjectService.OpenAsync();
            if (project is not null)
            {
                LoadProject(project, ProjectService.LastOpenedPath);
                PersistPrefs();
            }
        }

        [RelayCommand]
        private async Task SaveProjectAsync()
        {
            try
            {
                if (CurrentFilePath.Length > 0)
                {
                    await ProjectService.SaveToPathAsync(CollectProject(), CurrentFilePath);
                    SaveStatus = $"已保存 {DateTime.Now:HH:mm}";
                }
                else
                {
                    var path = await ProjectService.SaveAsAsync(CollectProject(), Project.Title);
                    if (path is not null)
                    {
                        CurrentFilePath = path;
                        OnPropertyChanged(nameof(CurrentFilePath));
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

        /// <summary>内置头像选择器：人物 / 宠物分组网格，可清空（Tag 为 ""）。</summary>
        private static StackPanel BuildAvatarPicker(string? initial)
        {
            var chosen = initial;
            var root = new StackPanel { Spacing = 6 };
            var buttons = new List<(Button Btn, string Id)>();

            void Mark(string? id)
            {
                chosen = id;
                foreach (var (btn, bid) in buttons)
                {
                    btn.BorderThickness = bid == (id ?? "") ? new Thickness(2) : new Thickness(1);
                }
            }

            foreach (var group in AvatarCatalog.Items.Select(a => a.Group).Distinct())
            {
                root.Children.Add(new TextBlock
                {
                    Text = group,
                    FontSize = 10.5,
                    Foreground = AppBrush("WenshuAccentBrush"),
                });
                var wrap = new StackPanel { Spacing = 4 };
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                foreach (var item in AvatarCatalog.Items.Where(a => a.Group == group))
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
                        Content = new TextBlock
                        {
                            Text = item.Glyph,
                            FontSize = 20,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                    };
                    ToolTipService.SetToolTip(btn, item.Label);
                    buttons.Add((btn, item.Id));
                    row.Children.Add(btn);
                    if (row.Children.Count == 7)
                    {
                        wrap.Children.Add(row);
                        row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                    }
                }
                if (row.Children.Count > 0) wrap.Children.Add(row);
                root.Children.Add(wrap);
            }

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
                    case StackPanel sp:
                        foreach (var b in DescendantButtons(sp.Children)) yield return b;
                        break;
                }
            }
        }

        /// <summary>读取头像选择器最终选中项。</summary>
        private static string? chosenAvatar(StackPanel picker)
        {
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

        [RelayCommand]
        private async Task EditCharacterAsync(Character? character)
        {
            if (character is null) return;
            var name = new TextBox { PlaceholderText = "姓名", Text = character.Name };
            var role = new TextBox { PlaceholderText = "身份", Text = character.Role };
            var desc = new TextBox
            {
                PlaceholderText = "人物简介…",
                AcceptsReturn = true,
                Height = 100,
                TextWrapping = TextWrapping.Wrap,
                Text = character.Description,
            };
            var tags = new TextBox { PlaceholderText = "标签（逗号分隔）", Text = character.Tags };
            var avatarPicker = BuildAvatarPicker(character.Avatar);
            var palette = BuildPalette(character.Color, out var applyColor);
            // 配音音色：空 = 自动分配；旁白固定晓伊（不在角色音色池中）
            var voiceOptions = new List<Services.VoiceCatalog.VoiceOption> { new("", "自动分配") };
            voiceOptions.AddRange(Services.VoiceCatalog.CharacterVoices);
            var voiceCombo = new ComboBox
            {
                ItemsSource = voiceOptions,
                DisplayMemberPath = "Label",
                SelectedValuePath = "Id",
                SelectedValue = character.Voice,
                MinWidth = 150,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var preview = new Button
            {
                Content = "试听",
                Padding = new Thickness(10, 5, 12, 6),
                MinHeight = 0,
            };
            preview.Click += (_, _) =>
            {
                var id = voiceCombo.SelectedValue as string;
                var resolved = string.IsNullOrWhiteSpace(id)
                    ? Services.VoiceCatalog.ResolveVoice(character)
                    : id;
                // 试听会打断当前朗读
                Services.TtsService.Instance.Play(new[]
                {
                    new Services.TtsSegment
                    {
                        Text = $"你好，我是{(name.Text.Trim().Length > 0 ? name.Text.Trim() : character.Name)}。",
                        Voice = resolved,
                    },
                });
            };
            var voiceRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            voiceRow.Children.Add(voiceCombo);
            voiceRow.Children.Add(preview);
            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(name);
            panel.Children.Add(role);
            panel.Children.Add(desc);
            panel.Children.Add(tags);
            panel.Children.Add(new TextBlock { Text = "内置头像", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(avatarPicker);
            panel.Children.Add(new TextBlock { Text = "颜色", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(palette);
            panel.Children.Add(new TextBlock { Text = "配音音色（旁白固定晓伊）", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(voiceRow);

            var dialog = new ContentDialog
            {
                Title = $"设计 · {character.Name}",
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = panel,
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            character.Name = name.Text.Trim();
            character.Role = role.Text.Trim();
            character.Description = desc.Text.Trim();
            character.Tags = tags.Text.Trim();
            character.Avatar = chosenAvatar(avatarPicker);
            character.Color = chosenColor(palette);
            character.Voice = (voiceCombo.SelectedValue as string ?? "").Trim();
            PovOptions.Remove(character.Name);
            PovOptions.Add(character.Name);
            RefreshPoolRefs();
            SaveStatus = "未保存";
            // 原型演示辅助：获取最终选中色
            static string chosenColor(StackPanel row) =>
                row.Children.OfType<Button>()
                    .FirstOrDefault(b => b.BorderThickness.Left > 1)?.Tag as string ?? "#5B5BD6";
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

        [RelayCommand]
        private async Task EditEventAsync(TimelineEvent? e)
        {
            if (e is null) return;
            if (await EditEventDialogAsync(e, $"设计 · {e.DisplayTitle}"))
            {
                RefreshPoolRefs();
                SaveStatus = "未保存";
            }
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

            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(titleBox);
            panel.Children.Add(date);
            panel.Children.Add(type);
            panel.Children.Add(volume);
            panel.Children.Add(desc);
            panel.Children.Add(new TextBlock { Text = "颜色", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(palette);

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
            return true;
        }

        [RelayCommand]
        private async Task LinkEventAsync(TimelineEvent? e)
        {
            if (e is null) return;
            var charDraft = e.CharacterIds.ToList();
            var chapterDraft = e.EffectiveChapterIds.ToList();

            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(new TextBlock { Text = "关联角色", FontSize = 12, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(BuildCharacterPicker(charDraft));
            panel.Children.Add(new TextBlock { Text = "关联章节", FontSize = 12, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(BuildChapterPicker(chapterDraft));

            var dialog = new ContentDialog
            {
                Title = $"关联 · {e.DisplayTitle}",
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new ScrollViewer { MaxHeight = 460, Content = panel },
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

            e.CharacterIds = charDraft;
            e.ChapterIds = chapterDraft;
            if (e.ChapterIds.Count > 0) e.ChapterId = e.ChapterIds[0];
            RefreshPoolRefs();
            SaveStatus = "未保存";
        }

        [RelayCommand]
        private async Task LinkCharacterAsync(Character? character)
        {
            if (character is null) return;
            var chapterDraft = character.ChapterIds.ToList();

            var panel = new StackPanel { Spacing = 10 };
            panel.Children.Add(new TextBlock
            {
                Text = "勾选该角色出场的章节（参演）",
                FontSize = 12,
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

            character.ChapterIds = chapterDraft;
            RefreshPoolRefs();
            SaveStatus = "未保存";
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

        [RelayCommand]
        private async Task AddSceneAsync()
        {
            var scene = new Scene { Color = Palette[1] };
            if (await EditSceneDialogAsync(scene, "新建场景") == "saved")
            {
                Scenes.Add(scene);
                RefreshPoolRefs();
                SaveStatus = "未保存";
            }
        }

        [RelayCommand]
        private async Task EditSceneAsync(Scene? scene)
        {
            if (scene is null) return;
            var result = await EditSceneDialogAsync(scene, $"设计 · {scene.Name}");
            if (result == "deleted")
            {
                Scenes.Remove(scene);
                // 清理轨道场景带上的引用
                foreach (var chapter in Volumes.SelectMany(v => v.Chapters))
                {
                    chapter.Track?.Scenes.RemoveAll(m => m.RefId == scene.Id);
                }
                SaveStatus = "未保存";
            }
            else if (result == "saved")
            {
                RefreshPoolRefs();
                SaveStatus = "未保存";
            }
        }

        /// <summary>场景设计抽屉（1 基本信息 / 2 环境氛围 / 3 配乐 / 4 关联）。返回 saved / deleted / cancelled。</summary>
        private async Task<string> EditSceneDialogAsync(Scene scene, string title)
        {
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
            foreach (var t in BgmCatalog.Tracks) bgmList.Add(t);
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
                    Clips = { new TrackClip { Start = 6 + laneIndex * 4, Dur = 4, Type = "对话", Label = "对话" } },
                });
                laneIndex++;
            }

            var markStart = 2.0;
            foreach (var evt in TimelineEvents)
            {
                if (!EventInScope(evt, ids)) continue;
                track.Events.Add(new TrackMark { RefId = evt.Id, Start = markStart, Dur = 4 });
                markStart += 8;
            }
            var sceneStart = 0.0;
            foreach (var scene in Scenes)
            {
                if (!scene.ChapterIds.Contains(chapter.Id)) continue;
                track.Scenes.Add(new TrackMark { RefId = scene.Id, Start = sceneStart, Dur = 6 });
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
            var desc = new TextBox
            {
                PlaceholderText = "人物简介、性格与动机…",
                AcceptsReturn = true,
                Height = 110,
                TextWrapping = TextWrapping.Wrap,
            };
            var tags = new TextBox { PlaceholderText = "标签（逗号分隔）" };
            var avatarPicker = BuildAvatarPicker(null);
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(name);
            panel.Children.Add(role);
            panel.Children.Add(desc);
            panel.Children.Add(tags);
            panel.Children.Add(new TextBlock { Text = "内置头像", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(avatarPicker);
            var dialog = new ContentDialog
            {
                Title = "添加人物",
                PrimaryButtonText = "添加",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = panel,
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary || string.IsNullOrWhiteSpace(name.Text)) return;

            Characters.Add(new Character
            {
                Name = name.Text.Trim(),
                Role = role.Text.Trim(),
                Description = desc.Text.Trim(),
                Tags = tags.Text.Trim(),
                Avatar = chosenAvatar(avatarPicker),
                Color = "#5B5BD6",
                X = 200 + Random.Shared.Next(0, 380),
                Y = 120 + Random.Shared.Next(0, 280),
            });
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

        [RelayCommand]
        private async Task AddRelationAsync()
        {
            if (Characters.Count < 2)
            {
                SaveStatus = "请先在右侧「角色」栏添加至少两位人物";
                return;
            }
            var comboA = new ComboBox { Header = "人物 A", HorizontalAlignment = HorizontalAlignment.Stretch, DisplayMemberPath = "Name", ItemsSource = Characters };
            var comboB = new ComboBox { Header = "人物 B", HorizontalAlignment = HorizontalAlignment.Stretch, DisplayMemberPath = "Name", ItemsSource = Characters };
            var name = new TextBox { PlaceholderText = "关系名称，如：青梅竹马、结拜兄弟" };
            var type = new ComboBox { Header = "关系类型", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = RelationTypes, SelectedIndex = RelationTypes.Length - 1 };
            var desc = new TextBox { PlaceholderText = "关系说明（可选）", AcceptsReturn = true, Height = 90, TextWrapping = TextWrapping.Wrap };
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(comboA);
            panel.Children.Add(comboB);
            panel.Children.Add(name);
            panel.Children.Add(type);
            panel.Children.Add(desc);

            var dialog = new ContentDialog
            {
                Title = "添加人物关系",
                PrimaryButtonText = "添加",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = panel,
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary) return;

            if (comboA.SelectedItem is not Character a || comboB.SelectedItem is not Character b)
            {
                SaveStatus = "请选择关系双方的人物";
                return;
            }
            if (a.Id == b.Id)
            {
                SaveStatus = "关系的两端不能是同一个人物";
                return;
            }
            if (string.IsNullOrWhiteSpace(name.Text))
            {
                SaveStatus = "请填写关系名称";
                return;
            }

            var relationType = type.SelectedItem as string ?? "其他";
            Relationships.Add(new Relationship
            {
                FromId = a.Id,
                ToId = b.Id,
                Name = name.Text.Trim(),
                Type = relationType,
                Description = desc.Text.Trim(),
                Color = TypeColor(relationType),
                EndpointsText = $"{a.Name} ⇄ {b.Name}",
            });
            ActiveRelationIndex = Relationships.Count - 1;
            SaveStatus = "未保存";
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

        /// <summary>在独立编辑窗口中修改既有关系（人物 / 类型 / 颜色 / 备注，可删除）。</summary>
        [RelayCommand]
        private async Task EditRelationAsync(Relationship? relation)
        {
            if (relation is null) return;
            var comboA = new ComboBox
            {
                Header = "人物 A",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                DisplayMemberPath = "Name",
                ItemsSource = Characters,
                SelectedItem = Characters.FirstOrDefault(c => c.Id == relation.FromId),
            };
            var comboB = new ComboBox
            {
                Header = "人物 B",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                DisplayMemberPath = "Name",
                ItemsSource = Characters,
                SelectedItem = Characters.FirstOrDefault(c => c.Id == relation.ToId),
            };
            var name = new TextBox { Text = relation.Name, PlaceholderText = "关系名称，如：青梅竹马、结拜兄弟" };
            var type = new ComboBox
            {
                Header = "关系类型",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = RelationTypes,
                SelectedItem = RelationTypes.Contains(relation.Type) ? relation.Type : RelationTypes.Last(),
            };
            var palette = BuildPalette(relation.Color, out var _);
            var desc = new TextBox
            {
                Text = relation.Description,
                PlaceholderText = "这条关系背后的故事、秘密或发展走向…",
                AcceptsReturn = true,
                Height = 90,
                TextWrapping = TextWrapping.Wrap,
            };
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(comboA);
            panel.Children.Add(comboB);
            panel.Children.Add(name);
            panel.Children.Add(type);
            panel.Children.Add(new TextBlock { Text = "关系颜色", FontSize = 11.5, Foreground = AppBrush("WenshuInkSecondaryBrush") });
            panel.Children.Add(palette);
            panel.Children.Add(desc);

            var dialog = new ContentDialog
            {
                Title = "编辑人物关系",
                PrimaryButtonText = "保存关系",
                SecondaryButtonText = "删除关系",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = App.Window.Content.XamlRoot,
                Content = panel,
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Secondary)
            {
                DeleteRelation(relation);
                return;
            }
            if (result != ContentDialogResult.Primary) return;

            if (comboA.SelectedItem is not Character a || comboB.SelectedItem is not Character b)
            {
                SaveStatus = "请选择关系双方的人物";
                return;
            }
            if (a.Id == b.Id)
            {
                SaveStatus = "关系的两端不能是同一个人物";
                return;
            }
            if (string.IsNullOrWhiteSpace(name.Text))
            {
                SaveStatus = "请填写关系名称";
                return;
            }

            relation.FromId = a.Id;
            relation.ToId = b.Id;
            relation.Name = name.Text.Trim();
            relation.Type = type.SelectedItem as string ?? relation.Type;
            relation.Description = desc.Text.Trim();
            relation.Color = palette.Children.OfType<Button>()
                .FirstOrDefault(b => b.BorderThickness.Left > 1)?.Tag as string ?? relation.Color;
            relation.EndpointsText = $"{a.Name} ⇄ {b.Name}";

            ActiveRelationIndex = Relationships.IndexOf(relation);
            RefreshRelScope();
            SaveStatus = "未保存";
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
