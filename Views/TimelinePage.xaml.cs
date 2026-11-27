using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Novel.Models;
using Novel.ViewModels;

namespace Novel.Views
{
    /// <summary>故事时间线：关键事件列表，可跳转关联章节。</summary>
    public sealed partial class TimelinePage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        public TimelinePage()
        {
            InitializeComponent();
            NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        }

        private void OnJumpClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TimelineEvent timelineEvent
                && timelineEvent.ChapterId is { } id)
            {
                var chapter = ViewModel.Volumes
                    .SelectMany(v => v.Chapters)
                    .FirstOrDefault(c => c.Id == id);
                if (chapter is not null) ViewModel.OpenChapterCommand.Execute(chapter);
            }
        }
    }
}
