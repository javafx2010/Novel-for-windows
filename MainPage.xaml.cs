using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Novel.ViewModels;
using Novel.Views;

namespace Novel
{
    /// <summary>主页面：NavigationView 导航壳，承载作品资料 / 人物设计 / 人物关系三个页面。</summary>
    public sealed partial class MainPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        public MainPage()
        {
            InitializeComponent();
            Nav.SelectedItem = Nav.MenuItems[0];
        }

        private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
            {
                Type pageType = tag switch
                {
                    "characters" => typeof(CharactersPage),
                    "relationships" => typeof(RelationshipsPage),
                    _ => typeof(ProjectPage),
                };
                ContentFrame.Navigate(pageType);
            }
        }

        private void OnNewProject(object sender, RoutedEventArgs e) => ViewModel.NewProjectCommand.Execute(null);

        private void OnOpenProject(object sender, RoutedEventArgs e) => _ = ViewModel.OpenProjectCommand.ExecuteAsync(null);

        private void OnSaveProject(object sender, RoutedEventArgs e) => _ = ViewModel.SaveProjectCommand.ExecuteAsync(null);
    }
}
