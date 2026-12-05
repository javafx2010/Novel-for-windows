using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Text.Json.Serialization;

namespace Novel.Models
{
    /// <summary>章节状态（原型口径：已完成 / 写作中 / 待修改 / 草稿）。</summary>
    public static class ChapterStatus
    {
        public const string Done = "已完成";
        public const string Writing = "写作中";
        public const string Revise = "待修改";
        public const string Draft = "草稿";

        public static readonly string[] All = { Done, Writing, Revise, Draft };
    }

    /// <summary>章节：标题、属性与正文（RTF）。</summary>
    public partial class Chapter : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private string _title = "新章节";
        [ObservableProperty] private string _status = ChapterStatus.Draft;
        [ObservableProperty] private string _pov = "";
        [ObservableProperty] private string _tags = "";
        [ObservableProperty] private string _summary = "";
        [ObservableProperty] private string _notes = "";

        /// <summary>正文（RichEditBox 的 RTF 表示）。</summary>
        [ObservableProperty] private string _rtf = "";

        /// <summary>轨道设计数据（首次进入轨道视图时惰性生成）。</summary>
        public ChapterTrack? Track { get; set; }

        /// <summary>正文纯文本缓存（不序列化；由编辑器或 RTF 解析填充）。</summary>
        [JsonIgnore]
        [ObservableProperty] private string _plainText = "";

        /// <summary>正文字数（不含空白）缓存。</summary>
        [JsonIgnore]
        [ObservableProperty] private int _wordCount;

        /// <summary>惰性补齐纯文本与字数（用于大纲 / 检索 / 统计）。</summary>
        public void EnsurePlainText()
        {
            if (WordCount == 0 && string.IsNullOrEmpty(PlainText) && !string.IsNullOrEmpty(Rtf))
            {
                PlainText = Services.RtfText.ToPlainText(Rtf);
            }
            WordCount = CountChars(PlainText);
        }

        public static int CountChars(string? text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var count = 0;
            foreach (var ch in text)
            {
                if (!char.IsWhiteSpace(ch)) count++;
            }
            return count;
        }
    }

    /// <summary>卷：章节分组。</summary>
    public partial class Volume : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private string _title = "第一卷";

        public ObservableCollection<Chapter> Chapters { get; set; } = new();

        /// <summary>本卷合计字数。</summary>
        [JsonIgnore]
        public int WordCount
        {
            get
            {
                var sum = 0;
                foreach (var c in Chapters) sum += c.WordCount;
                return sum;
            }
        }
    }

    /// <summary>资源池卡片上的可点击标签（跳转到角色 / 事件 / 章节）。</summary>
    public partial class PoolChip : ObservableObject
    {
        public PoolChip(Guid id, string label)
        {
            Id = id;
            _label = label;
        }

        public Guid Id { get; }

        [ObservableProperty]
        private string _label;
    }

    /// <summary>人物（关系图节点）。</summary>
    public partial class Character : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private string _name = "新人物";
        [ObservableProperty] private string _role = "";

        /// <summary>性别：空 = 未指定，男 / 女用于头像与配音辅助区分。</summary>
        [ObservableProperty] private string _gender = "";
        [ObservableProperty] private string _description = "";
        [ObservableProperty] private string _tags = "";

        /// <summary>节点颜色（#RRGGBB）。</summary>
        [ObservableProperty] private string _color = "#5B5BD6";

        /// <summary>内置头像 id（AvatarCatalog），空则回退姓氏首字。</summary>
        [ObservableProperty] private string? _avatar;

        /// <summary>朗读音色（edge-tts 音色 id；空 = 按人物自动分配）。</summary>
        [ObservableProperty] private string _voice = "";

        // 形象设计 / 内在驱动（角色设计面板）
        [ObservableProperty] private string _appearance = "";
        [ObservableProperty] private string _personality = "";
        [ObservableProperty] private string _speech = "";
        [ObservableProperty] private string _background = "";
        [ObservableProperty] private string _goal = "";
        [ObservableProperty] private string _arc = "";

        /// <summary>标签拆分（chips 展示用）。</summary>
        [JsonIgnore]
        public string[] TagList => Tags
            .Split(',', '，')
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToArray();

        partial void OnTagsChanged(string value) => OnPropertyChanged(nameof(TagList));

        /// <summary>卡片副标题：身份后附带性别，供角色池 / 关系图 / 人物选择器直接绑定。</summary>
        [JsonIgnore]
        public string RoleGenderText => Gender.Length == 0
            ? Role
            : Role.Length == 0 ? Gender : $"{Role} · {Gender}";

        partial void OnRoleChanged(string value) => OnPropertyChanged(nameof(RoleGenderText));
        partial void OnGenderChanged(string value) => OnPropertyChanged(nameof(RoleGenderText));

        /// <summary>参演章节（资源池「关联」维护）。</summary>
        public List<Guid> ChapterIds { get; set; } = new();

        /// <summary>资源池统计文案（不序列化，装载 / 变更时计算）。</summary>
        [JsonIgnore]
        [ObservableProperty]
        private string _statsText = "";

        /// <summary>关联事件 chips（不序列化）。</summary>
        [JsonIgnore]
        [ObservableProperty]
        private List<PoolChip> _eventChips = new();

        /// <summary>参演章节 chips（不序列化）。</summary>
        [JsonIgnore]
        [ObservableProperty]
        private List<PoolChip> _chapterChips = new();

        /// <summary>关系图节点坐标。</summary>
        public double X { get; set; }
        public double Y { get; set; }
    }

    /// <summary>人物关系（关系图连线）。</summary>
    public partial class Relationship : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private Guid _fromId;
        [ObservableProperty] private Guid _toId;
        [ObservableProperty] private string _name = "关系";
        [ObservableProperty] private string _type = "其他";
        [ObservableProperty] private string _description = "";
        [ObservableProperty] private bool _isBidirectional = true;

        /// <summary>连线颜色（#RRGGBB）。</summary>
        [ObservableProperty] private string _color = "#5B5BD6";

        /// <summary>两端人物展示文本（不序列化，装载时填充）。</summary>
        [JsonIgnore]
        public string EndpointsText { get; set; } = "";
    }

    /// <summary>世界观设定词条。</summary>
    public partial class WorldTerm : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private string _term = "";
        [ObservableProperty] private string _description = "";
    }

    /// <summary>写作灵感笔记。</summary>
    public partial class Note : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private string _text = "";

        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    /// <summary>故事事件（时间线 + 事件池共用）。</summary>
    public partial class TimelineEvent : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private string _date = "";

        /// <summary>事件标题；旧数据为空时回退到 Text 前 12 字。</summary>
        [ObservableProperty] private string _title = "";

        /// <summary>事件类型（日常铺垫 / 导火索 / 伏笔 / 转折点 / 高潮 / 结局收束）。</summary>
        [ObservableProperty] private string _eType = "";

        /// <summary>概述（旧数据兼容：Text 即概述）。</summary>
        [ObservableProperty] private string _text = "";

        /// <summary>徽章 / 连线颜色（#RRGGBB）。</summary>
        [ObservableProperty] private string _color = "#5B5BD6";

        /// <summary>归属分卷。</summary>
        public Guid? VolumeId { get; set; }

        /// <summary>关联章节（可空；旧数据兼容）。</summary>
        public Guid? ChapterId { get; set; }

        /// <summary>关联角色。</summary>
        public List<Guid> CharacterIds { get; set; } = new();

        /// <summary>关联章节（多选）。</summary>
        public List<Guid> ChapterIds { get; set; } = new();

        [ObservableProperty] private string _cause = "";
        [ObservableProperty] private string _process = "";
        [ObservableProperty] private string _result = "";
        [ObservableProperty] private string _foreshadow = "";
        [ObservableProperty] private string _mood = "";

        /// <summary>关联章节展示文本（不序列化，装载时填充）。</summary>
        [JsonIgnore]
        public string ChapterRef { get; set; } = "";

        /// <summary>归属分卷展示文本（不序列化，装载时填充）。</summary>
        [JsonIgnore]
        public string VolumeTitle { get; set; } = "";

        /// <summary>关联角色 chips（不序列化，装载 / 变更时计算）。</summary>
        [JsonIgnore]
        [ObservableProperty]
        private List<PoolChip> _characterChips = new();

        /// <summary>关联章节 chips（不序列化）。</summary>
        [JsonIgnore]
        [ObservableProperty]
        private List<PoolChip> _chapterChips = new();

        /// <summary>有效标题（旧数据回退）。</summary>
        [JsonIgnore]
        public string DisplayTitle => string.IsNullOrWhiteSpace(Title)
            ? (Text.Length > 14 ? Text[..14] + "…" : Text)
            : Title;

        /// <summary>关联章节列表（ChapterIds 优先，回退旧字段 ChapterId）。</summary>
        [JsonIgnore]
        public List<Guid> EffectiveChapterIds
        {
            get
            {
                if (ChapterIds.Count > 0) return ChapterIds;
                return ChapterId is { } id ? new List<Guid> { id } : new List<Guid>();
            }
        }

        public static readonly string[] ETypes =
            { "日常铺垫", "导火索", "伏笔", "转折点", "高潮", "结局收束" };

        partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(DisplayTitle));
        partial void OnTextChanged(string value) => OnPropertyChanged(nameof(DisplayTitle));
    }

    /// <summary>场景（场景池卡片 + 轨道设计场景带）。</summary>
    public partial class Scene : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        /// <summary>场景编号（创建时按项目内最大号自动生成，格式 S001）。</summary>
        [ObservableProperty] private string _number = "";

        [ObservableProperty] private string _name = "新场景";
        [ObservableProperty] private string _sType = "内景";
        [ObservableProperty] private string _emoji = "";
        [ObservableProperty] private string _color = "#2E9E6B";
        [ObservableProperty] private string _description = "";

        [ObservableProperty] private string _time = "";
        [ObservableProperty] private string _weather = "";
        [ObservableProperty] private string _light = "";
        [ObservableProperty] private string _mood = "";
        [ObservableProperty] private string _tags = "";

        /// <summary>BGM 预设 Id（BgmCatalog），空表示不配乐。</summary>
        [ObservableProperty] private string _bgmId = "";

        /// <summary>BGM 音量 0–1。</summary>
        public double BgmVolume { get; set; } = 0.5;

        /// <summary>BGM 是否循环。</summary>
        public bool BgmLoop { get; set; } = true;

        /// <summary>BGM 是否淡入。</summary>
        public bool BgmFade { get; set; } = true;

        public static readonly string[] STypes = { "内景", "外景" };

        /// <summary>标签拆分（chips 展示用）。</summary>
        [JsonIgnore]
        public string[] TagList => Tags
            .Split(',', '，')
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToArray();

        partial void OnTagsChanged(string value) => OnPropertyChanged(nameof(TagList));

        /// <summary>关联章节（轨道 / 右栏联动）。</summary>
        public List<Guid> ChapterIds { get; set; } = new();

        /// <summary>出场角色。</summary>
        public List<Guid> CharIds { get; set; } = new();

        /// <summary>关联事件。</summary>
        public List<Guid> EventIds { get; set; } = new();

        /// <summary>资源池统计文案（不序列化）。</summary>
        [JsonIgnore]
        [ObservableProperty] private string _statsText = "";

        /// <summary>关联章节 chips（不序列化）。</summary>
        [JsonIgnore]
        [ObservableProperty] private List<PoolChip> _chapterChips = new();

        /// <summary>出场角色 chips（不序列化）。</summary>
        [JsonIgnore]
        [ObservableProperty] private List<PoolChip> _charChips = new();

        /// <summary>关联事件 chips（不序列化）。</summary>
        [JsonIgnore]
        [ObservableProperty] private List<PoolChip> _eventChips = new();

        /// <summary>时间 / 天气 / 光线 / 情绪摘要（卡片底注）。</summary>
        [JsonIgnore]
        public string SceneMeta => string.Join(" · ",
            new[] { Time, Weather, Light, Mood }.Where(s => s.Length > 0));

        partial void OnTimeChanged(string value) => OnPropertyChanged(nameof(SceneMeta));
        partial void OnWeatherChanged(string value) => OnPropertyChanged(nameof(SceneMeta));
        partial void OnLightChanged(string value) => OnPropertyChanged(nameof(SceneMeta));
        partial void OnMoodChanged(string value) => OnPropertyChanged(nameof(SceneMeta));
    }

    /// <summary>轨道片段：泳道上的一段台词 / 旁白 / 出场标记。</summary>
    public class TrackClip
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        /// <summary>起始时间（秒）。</summary>
        public double Start { get; set; }

        /// <summary>时长（秒）。对话 / 旁白默认按「1 秒 3 个字」由台词折算。</summary>
        public double Dur { get; set; } = 3;

        /// <summary>用户手动拉伸过时长：为 true 时不再按台词字数自动折算。</summary>
        public bool DurManual { get; set; }

        /// <summary>片段类型（对话 / 旁白 / 出场）。</summary>
        public string Type { get; set; } = "对话";

        /// <summary>片段标签（默认 = 类型）。</summary>
        public string Label { get; set; } = "对话";

        /// <summary>台词文本。</summary>
        public string Text { get; set; } = "";
    }

    /// <summary>人物泳道：轨道设计中的一个人物轨。</summary>
    public class TrackLane
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        /// <summary>关联人物 Id；旁白轨与空白待绑定轨道为 Guid.Empty。</summary>
        public Guid CharId { get; set; }

        /// <summary>是否为空白待绑定轨道（拖入人物后绑定）。</summary>
        public bool Unbound { get; set; }

        /// <summary>轨道名（旁白轨固定「旁白」）。</summary>
        public string Name { get; set; } = "";

        /// <summary>轨道颜色（#RRGGBB，创建时取自人物）。</summary>
        public string Color { get; set; } = "#5A6B7D";

        public List<TrackClip> Clips { get; set; } = new();
    }

    /// <summary>轨道标注：事件 / 场景在时间轴上的占位。</summary>
    public class TrackMark
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        /// <summary>引用的 TimelineEvent / Scene Id。</summary>
        public Guid RefId { get; set; }

        public double Start { get; set; }

        public double Dur { get; set; } = 4;

        /// <summary>
        /// 用户从事件框触点手动牵出的线索：目标对话片段的 Id 列表。
        /// null = 尚未手动连接（旧存档 / 新建标注），此时按事件关联角色自动推导线索；
        /// 非 null（含空列表）= 交由用户决定，空列表表示不连接任何对话。
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<Guid>? LinkedClipIds { get; set; }
    }

    /// <summary>章节轨道设计数据（音频工作站式布局）。</summary>
    public class ChapterTrack
    {
        /// <summary>时间轴总长（秒）；「插入时间段」会延长，默认 60 兼容旧存档。</summary>
        public double TrackSeconds { get; set; } = 60;

        public List<TrackLane> Lanes { get; set; } = new();
        public List<TrackMark> Events { get; set; } = new();
        public List<TrackMark> Scenes { get; set; } = new();
    }

    /// <summary>
    /// 工程内的外部资源（头像图片 / 音频）：文件位于工程资源目录，
    /// 这里只登记相对路径，工程整体搬迁后引用仍然有效。
    /// </summary>
    public class ProjectAsset
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
        /// <summary>avatar / audio。</summary>
        public string Kind { get; set; } = "";
        /// <summary>显示名（一般为原始文件名去扩展名）。</summary>
        public string Name { get; set; } = "";
        /// <summary>相对工程资源目录的路径，统一用 / 分隔，如 audio/ab12cd.mp3。</summary>
        public string Path { get; set; } = "";
        public string Extension { get; set; } = "";
    }

    /// <summary>整部小说的项目数据（序列化为墨匠工程文件保存）。</summary>
    public class NovelProject
    {
        /// <summary>工程文件格式标识；其他应用按规范生成工程文件时固定写 mojiang-project。</summary>
        public string Format { get; set; } = "mojiang-project";

        /// <summary>工程文件格式版本；结构变更时递增，读取端按版本做向后兼容。</summary>
        public int FormatVersion { get; set; } = 2;

        public string Title { get; set; } = "未命名小说";
        public string Author { get; set; } = "";
        public string Synopsis { get; set; } = "";

        public List<Volume> Volumes { get; set; } = new();
        public List<Character> Characters { get; set; } = new();
        public List<Relationship> Relationships { get; set; } = new();
        public List<WorldTerm> WorldTerms { get; set; } = new();
        public List<Note> Notes { get; set; } = new();
        public List<TimelineEvent> TimelineEvents { get; set; } = new();
        public List<Scene> Scenes { get; set; } = new();

        /// <summary>导入到工程资源目录的头像 / 音频清单（详见 docs/工程文件格式规范.md）。</summary>
        public List<ProjectAsset> Assets { get; set; } = new();

        /// <summary>每日写作目标（字）。</summary>
        public int DailyGoal { get; set; } = 2000;

        /// <summary>今日已完成字数（保存时回写）。</summary>
        public int TodayBase { get; set; }

        /// <summary>今日字数归属的日期（yyyy-MM-dd），跨天自动清零。</summary>
        public string TodayDate { get; set; } = "";
    }
}
