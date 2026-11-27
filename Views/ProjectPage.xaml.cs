using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Novel.ViewModels;

namespace Novel.Views
{
    public sealed partial class ProjectPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        public ProjectPage() => InitializeComponent();
    }
}
