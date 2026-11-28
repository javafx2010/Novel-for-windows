using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Novel.Models;
using Novel.ViewModels;

namespace Novel.Views
{
    /// <summary>资源池：角色池 / 事件池卡片视图（原型 pool 页签）。</summary>
    public sealed partial class PoolPage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        public PoolPage()
        {
            InitializeComponent();
            NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
            UpdatePoolVisibility();
        }

        // ———— 子页签 ————

        private void OnPoolTabClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is string view)
            {
                ViewModel.PoolView = view;
                UpdatePoolVisibility();
            }
        }

        private void UpdatePoolVisibility()
        {
            var isChars = ViewModel.PoolView != "events";
            CharPool.Visibility = isChars ? Visibility.Visible : Visibility.Collapsed;
            EventPool.Visibility = isChars ? Visibility.Collapsed : Visibility.Visible;
        }

        // ———— 跳转 ————

        private void OnChapterChip(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Guid id)
            {
                ViewModel.OpenChapterById(id);
            }
        }

        private void OnEventChip(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Guid id)
            {
                ViewModel.FocusPoolCard("events", id);
                UpdatePoolVisibility();
            }
        }

        private void OnCharChip(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Guid id)
            {
                ViewModel.FocusPoolCard("chars", id);
                UpdatePoolVisibility();
            }
        }

        // ———— 设计 / 关联 / 新建 ————

        private void OnCharDesign(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Character character)
            {
                ViewModel.EditCharacterCommand.Execute(character);
            }
        }

        private void OnCharLink(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Character character)
            {
                ViewModel.LinkCharacterCommand.Execute(character);
            }
        }

        private void OnEventDesign(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TimelineEvent evt)
            {
                ViewModel.EditEventCommand.Execute(evt);
            }
        }

        private void OnEventLink(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TimelineEvent evt)
            {
                ViewModel.LinkEventCommand.Execute(evt);
            }
        }

        private void OnAddCharacter(object sender, RoutedEventArgs e)
            => ViewModel.AddCharacterCommand.Execute(null);

        private void OnAddEvent(object sender, RoutedEventArgs e)
            => ViewModel.AddEventCommand.Execute(null);
    }
}
