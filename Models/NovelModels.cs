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
        [ObservableProperty] private string _description = "";
        [ObservableProperty] private string _tags = "";

        /// <summary>节点颜色（#RRGGBB）。</summary>
        [ObservableProperty] private string _color = "#5B5BD6";

        /// <summary>内置头像 id（AvatarCatalog），空则回退姓氏首字。</summary>
        [ObservableProperty] private string? _avatar;

        /// <summary>标签拆分（chips 展示用）。</summary>
        [JsonIgnore]
        public string[] TagList => Tags
            .Split(',', '，')
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToArray();

        partial void OnTagsChanged(string value) => OnPropertyChanged(nameof(TagList));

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

    /// <summary>整部小说的项目数据（序列化为 JSON 保存）。</summary>
    public class NovelProject
    {
        public string Title { get; set; } = "未命名小说";
        public string Author { get; set; } = "";
        public string Synopsis { get; set; } = "";

        public List<Volume> Volumes { get; set; } = new();
        public List<Character> Characters { get; set; } = new();
        public List<Relationship> Relationships { get; set; } = new();
        public List<WorldTerm> WorldTerms { get; set; } = new();
        public List<Note> Notes { get; set; } = new();
        public List<TimelineEvent> TimelineEvents { get; set; } = new();

        /// <summary>每日写作目标（字）。</summary>
        public int DailyGoal { get; set; } = 2000;

        /// <summary>今日已完成字数（保存时回写）。</summary>
        public int TodayBase { get; set; }

        /// <summary>今日字数归属的日期（yyyy-MM-dd），跨天自动清零。</summary>
        public string TodayDate { get; set; } = "";
    }
}
