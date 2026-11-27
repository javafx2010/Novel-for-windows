using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Novel.Models;
using Novel.Services;

namespace Novel.ViewModels
{
    /// <summary>应用主视图模型：项目级状态、人物与关系的增删改查、文件保存。</summary>
    public partial class MainViewModel : ObservableObject
    {
        public NovelProject Project { get; private set; } = new();

        public ObservableCollection<Character> Characters { get; } = new();
        public ObservableCollection<Relationship> Relationships { get; } = new();
        public ObservableCollection<RelationRow> RelationRows { get; } = new();

        public string[] RelationTypes { get; } =
            { "亲属", "爱情", "友情", "敌对", "师徒", "同门", "上下级", "同事", "其他" };

        [ObservableProperty] private Character? _selectedCharacter;
        [ObservableProperty] private string _characterFilterText = "";
        [ObservableProperty] private RelationRow? _selectedRelationRow;
        [ObservableProperty] private string _statusText = "就绪";

        public bool HasSelectedRelationRow => SelectedRelationRow is not null;

        // —— 新建关系表单 ——
        [ObservableProperty] private Character? _newRelationFrom;
        [ObservableProperty] private Character? _newRelationTo;
        [ObservableProperty] private string _newRelationName = "";
        [ObservableProperty] private string _newRelationType = "其他";
        [ObservableProperty] private bool _newRelationBidirectional = true;
        [ObservableProperty] private string _newRelationDescription = "";

        // —— 作品资料表单（缓存，保存时写回 Project）——
        [ObservableProperty] private string _projectTitle = "";
        [ObservableProperty] private string _projectAuthor = "";
        [ObservableProperty] private string _projectSynopsis = "";

        public string CurrentFilePath { get; private set; } = "";

        public bool HasSelectedCharacter => SelectedCharacter is not null;

        public ObservableCollection<Character> FilteredCharacters { get; } = new();

        public MainViewModel()
        {
            SyncProjectFields();
            ApplyCharacterFilter();
            RebuildRelationRows();
        }

        partial void OnCharacterFilterTextChanged(string value) => ApplyCharacterFilter();

        partial void OnSelectedRelationRowChanged(RelationRow? value) =>
            OnPropertyChanged(nameof(HasSelectedRelationRow));

        partial void OnSelectedCharacterChanged(Character? value)
        {
            OnPropertyChanged(nameof(HasSelectedCharacter));
            RebuildRelationRows();
        }

        private void ApplyCharacterFilter()
        {
            FilteredCharacters.Clear();
            var kw = CharacterFilterText?.Trim() ?? "";
            foreach (var c in Characters)
            {
                if (kw.Length == 0
                    || c.Name.Contains(kw, StringComparison.OrdinalIgnoreCase)
                    || c.Aliases.Contains(kw, StringComparison.OrdinalIgnoreCase)
                    || c.Tags.Contains(kw, StringComparison.OrdinalIgnoreCase))
                {
                    FilteredCharacters.Add(c);
                }
            }
        }

        private void RebuildRelationRows()
        {
            var map = Characters.ToDictionary(c => c.Id, c => c.Name);
            RelationRows.Clear();
            foreach (var r in Relationships)
            {
                RelationRows.Add(new RelationRow(
                    r,
                    map.GetValueOrDefault(r.FromId, "（未知）"),
                    map.GetValueOrDefault(r.ToId, "（未知）")));
            }
            SelectedRelationRow = null;
        }

        private void SyncProjectFields()
        {
            ProjectTitle = Project.Title;
            ProjectAuthor = Project.Author;
            ProjectSynopsis = Project.Synopsis;
        }

        public void LoadProject(NovelProject project, string? filePath)
        {
            Project = project;
            CurrentFilePath = filePath ?? "";
            OnPropertyChanged(nameof(Project));

            Characters.Clear();
            foreach (var c in project.Characters) Characters.Add(c);
            Relationships.Clear();
            foreach (var r in project.Relationships) Relationships.Add(r);

            SelectedCharacter = Characters.FirstOrDefault();
            ApplyCharacterFilter();
            RebuildRelationRows();
            SyncProjectFields();

            StatusText = filePath is null ? "已创建新项目" : $"已打开：{filePath}";
        }

        private NovelProject CollectProject()
        {
            Project.Title = ProjectTitle;
            Project.Author = ProjectAuthor;
            Project.Synopsis = ProjectSynopsis;
            Project.Characters = Characters.ToList();
            Project.Relationships = Relationships.ToList();
            return Project;
        }

        [RelayCommand]
        private void NewProject() => LoadProject(new NovelProject(), null);

        [RelayCommand]
        private async Task OpenProjectAsync()
        {
            var project = await ProjectService.OpenAsync();
            if (project is not null) LoadProject(project, ProjectService.LastOpenedPath);
        }

        [RelayCommand]
        private async Task SaveProjectAsync()
        {
            var project = CollectProject();
            try
            {
                if (CurrentFilePath.Length > 0)
                {
                    await ProjectService.SaveToPathAsync(project, CurrentFilePath);
                    StatusText = $"已保存：{CurrentFilePath}";
                }
                else
                {
                    var path = await ProjectService.SaveAsAsync(project, project.Title);
                    if (path is not null)
                    {
                        CurrentFilePath = path;
                        OnPropertyChanged(nameof(CurrentFilePath));
                        StatusText = $"已保存：{path}";
                    }
                }
            }
            catch (Exception ex)
            {
                StatusText = $"保存失败：{ex.Message}";
            }
        }

        [RelayCommand]
        private void AddCharacter()
        {
            var c = new Character();
            Characters.Add(c);
            ApplyCharacterFilter();
            SelectedCharacter = c;
            StatusText = "已添加人物";
        }

        [RelayCommand]
        private void DeleteCharacter(Character? character)
        {
            if (character is null) return;
            Characters.Remove(character);
            for (var i = Relationships.Count - 1; i >= 0; i--)
            {
                var r = Relationships[i];
                if (r.FromId == character.Id || r.ToId == character.Id) Relationships.RemoveAt(i);
            }
            if (SelectedCharacter == character) SelectedCharacter = Characters.FirstOrDefault();
            ApplyCharacterFilter();
            RebuildRelationRows();
            StatusText = $"已删除人物：{character.Name}";
        }

        [RelayCommand]
        private void AddRelation()
        {
            if (NewRelationFrom is null || NewRelationTo is null)
            {
                StatusText = "请先选择关系双方的人物";
                return;
            }
            if (NewRelationFrom == NewRelationTo)
            {
                StatusText = "关系的两端不能是同一个人物";
                return;
            }
            if (string.IsNullOrWhiteSpace(NewRelationName))
            {
                StatusText = "请填写关系名称（如：青梅竹马、结拜兄弟）";
                return;
            }

            var r = new Relationship
            {
                FromId = NewRelationFrom.Id,
                ToId = NewRelationTo.Id,
                Name = NewRelationName.Trim(),
                Type = NewRelationType,
                IsBidirectional = NewRelationBidirectional,
                Description = NewRelationDescription,
            };
            Relationships.Add(r);
            RebuildRelationRows();
            SelectedRelationRow = RelationRows.FirstOrDefault(x => x.Source == r);
            NewRelationName = "";
            NewRelationDescription = "";
            StatusText = "已添加关系";
        }

        [RelayCommand]
        private void DeleteRelation(RelationRow? row)
        {
            if (row is null) return;
            Relationships.Remove(row.Source);
            RebuildRelationRows();
            StatusText = "已删除关系";
        }

        [RelayCommand]
        private void RefreshRelationRows() => RebuildRelationRows();
    }
}
