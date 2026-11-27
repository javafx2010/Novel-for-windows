using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Novel.Models;
using Novel.ViewModels;

namespace Novel.Views
{
    /// <summary>大纲视图：卷 / 章节概要表，点击跳转编辑器。</summary>
    public sealed partial class OutlinePage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        public OutlinePage()
        {
            InitializeComponent();
            NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        }

        private void OnChapterClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Chapter chapter)
                ViewModel.OpenChapterCommand.Execute(chapter);
        }
    }
}
