using CommunityToolkit.Mvvm.ComponentModel;
using Novel.Models;

namespace Novel.ViewModels
{
    /// <summary>关系列表中的一行（携带两端人物姓名的展示快照）。</summary>
    public partial class RelationRow : ObservableObject
    {
        public Relationship Source { get; }

        [ObservableProperty] private string _fromName;
        [ObservableProperty] private string _toName;
        [ObservableProperty] private string _display = "";

        public RelationRow(Relationship source, string fromName, string toName)
        {
            Source = source;
            _fromName = fromName;
            _toName = toName;
            Source.PropertyChanged += (_, __) => UpdateDisplay();
            UpdateDisplay();
        }

        private void UpdateDisplay()
        {
            var arrow = Source.IsBidirectional ? " ↔ " : " → ";
            Display = $"{FromName}{arrow}{ToName}　[{Source.Type}]　{Source.Name}";
        }

        partial void OnFromNameChanged(string value) => UpdateDisplay();
        partial void OnToNameChanged(string value) => UpdateDisplay();
    }
}
