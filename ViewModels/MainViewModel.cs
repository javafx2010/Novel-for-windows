using System.Collections.ObjectModel;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
        public ObservableCollection<VolumeNode> TreeNodes { get; private set; } = new();
        public ObservableCollection<SearchResult> SearchResults { get; private set; } = new();

        public string[] RelationTypes { get; } =
            { "亲属", "爱情", "友情", "敌对", "师徒", "同门", "上下级", "同事", "其他" };

        public string[] StatusOptions { get; } = ChapterStatus.All;

        /// <summary>叙事视角候选（人物名单）。</summary>
        public ObservableCollection<string> PovOptions { get; private set; } = new();

        [ObservableProperty] private Chapter? _currentChapter;
        [ObservableProperty] private string _currentViewKey = "editor";
        [ObservableProperty] private string _sideTab = "chars";
        [ObservableProperty] private string _treeFilterText = "";
        [ObservableProperty] private string _searchInput = "";
        [ObservableProperty] private string _saveStatus = "就绪";
        [ObservableProperty] private string _ttsStatus = "朗读就绪";
        [ObservableProperty] private bool _ttsActive;
        [ObservableProperty] private bool _ttsPaused;
        [ObservableProperty] private int _activeRelationIndex = -1;
        [ObservableProperty] private string _bookTitle = "";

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
            CurrentViewKey = prefs.LastViewKey;

            // 朗读状态回传（事件来自后台线程，切回 UI 线程更新）
            Services.TtsService.Instance.ProgressChanged += OnTtsProgress;
            Services.TtsService.Instance.SegmentStarted += OnTtsSegmentStarted;
            Services.TtsService.Instance.Stopped += OnTtsStopped;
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
        }

        partial void OnTreeFilterTextChanged(string value) => RebuildTree();

        public string ViewTitle => CurrentViewKey switch
        {
            "outline" => "大纲视图",
            "timeline" => "故事时间线",
            "search" => "全文检索",
            "relations" => "人物关系",
            _ => "章节编辑",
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
            TimelineEvents.Clear();
            var chapterTitles = project.Volumes
                .SelectMany(v => v.Chapters)
                .ToDictionary(c => c.Id, c => c.Title);
            foreach (var e in project.TimelineEvents)
            {
                e.ChapterRef = e.ChapterId is { } id && chapterTitles.TryGetValue(id, out var title)
                    ? $"→ {title}"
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
            Project.TodayBase = TodayWords;
            Project.TodayDate = DateTime.Now.ToString("yyyy-MM-dd");
            return Project;
        }

        private void RebuildTree()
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
            CurrentViewKey = "editor";
            PersistPrefs();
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
            CurrentViewKey = "editor";
            RebuildTree();
            RefreshCounts();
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
            picker.FileTypeChoices.Add("文本文件", new List<string> { ".txt" });

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var sb = new StringBuilder();
            sb.AppendLine(Project.Title);
            if (!string.IsNullOrWhiteSpace(Project.Author)) sb.AppendLine($"作者：{Project.Author}");
            sb.AppendLine();
            foreach (var v in Volumes)
            {
                sb.AppendLine(v.Title);
                foreach (var c in v.Chapters)
                {
                    c.EnsurePlainText();
                    sb.AppendLine(c.Title);
                    sb.AppendLine(c.PlainText.Replace("\r", "").Replace("\n", Environment.NewLine));
                    sb.AppendLine();
                }
            }
            await Windows.Storage.FileIO.WriteTextAsync(file, sb.ToString());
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
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(name);
            panel.Children.Add(role);
            panel.Children.Add(desc);
            panel.Children.Add(tags);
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
