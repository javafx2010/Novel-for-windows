using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Novel.ViewModels;
using Windows.System;

namespace Novel.Views
{
    /// <summary>全文检索：跨章节搜索正文与概要。</summary>
    public sealed partial class SearchPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        public SearchPage()
        {
            InitializeComponent();
            NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        }

        private void OnSearchClick(object sender, RoutedEventArgs e) => ViewModel.DoSearchCommand.Execute(null);

        private void OnSearchKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter) ViewModel.DoSearchCommand.Execute(null);
        }

        private void OnResultClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is SearchResult result)
                ViewModel.OpenChapterCommand.Execute(result.Chapter);
        }
    }
}
