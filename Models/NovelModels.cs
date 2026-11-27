using CommunityToolkit.Mvvm.ComponentModel;

namespace Novel.Models
{
    /// <summary>小说人物。</summary>
    public partial class Character : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private string _name = "新人物";
        [ObservableProperty] private string _aliases = "";
        [ObservableProperty] private string _gender = "";
        [ObservableProperty] private string _age = "";
        [ObservableProperty] private string _role = "配角";
        [ObservableProperty] private string _appearance = "";
        [ObservableProperty] private string _personality = "";
        [ObservableProperty] private string _background = "";
        [ObservableProperty] private string _goal = "";
        [ObservableProperty] private string _notes = "";
        [ObservableProperty] private string _tags = "";
    }

    /// <summary>人物之间的关系。</summary>
    public partial class Relationship : ObservableObject
    {
        public Guid Id { get; set; } = Guid.NewGuid();

        [ObservableProperty] private Guid _fromId;
        [ObservableProperty] private Guid _toId;
        [ObservableProperty] private string _name = "关系";
        [ObservableProperty] private string _type = "其他";
        [ObservableProperty] private string _description = "";
        [ObservableProperty] private bool _isBidirectional = true;
    }

    /// <summary>整部小说的项目数据（序列化为 JSON 保存）。</summary>
    public class NovelProject
    {
        public string Title { get; set; } = "未命名小说";
        public string Author { get; set; } = "";
        public string Synopsis { get; set; } = "";
        public List<Character> Characters { get; set; } = new();
        public List<Relationship> Relationships { get; set; } = new();
    }
}
