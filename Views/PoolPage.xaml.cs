using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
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
            // 页签可能由其他视图（如轨道场景带右键菜单）切换，缓存页面需在属性变化时刷新
            ViewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.PoolView)) UpdatePoolVisibility();
            };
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
            var view = ViewModel.PoolView;
            CharPool.Visibility = view == "chars" ? Visibility.Visible : Visibility.Collapsed;
            EventPool.Visibility = view == "events" ? Visibility.Visible : Visibility.Collapsed;
            ScenePool.Visibility = view == "scenes" ? Visibility.Visible : Visibility.Collapsed;
            AddCharacterBtn.Visibility = view == "chars" ? Visibility.Visible : Visibility.Collapsed;
            AddEventBtn.Visibility = view == "events" ? Visibility.Visible : Visibility.Collapsed;
            AddSceneBtn.Visibility = view == "scenes" ? Visibility.Visible : Visibility.Collapsed;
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

        /// <summary>资源池卡片右键菜单（原型 9.5 / 9.6 / 9.7）：设计 / 关联 / 轨道 / 试听 / BGM。</summary>
        private void OnCardRightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe) return;
            var position = e.GetPosition(fe);
            switch (fe.DataContext)
            {
                case Character c:
                    Novel.Services.ContextMenuService.Show(fe, position, c.Name,
                        Novel.Services.ContextMenuService.CharacterItems(c));
                    break;
                case TimelineEvent evt:
                    Novel.Services.ContextMenuService.Show(fe, position, evt.DisplayTitle,
                        Novel.Services.ContextMenuService.EventItems(evt));
                    break;
                case Scene scene:
                    Novel.Services.ContextMenuService.Show(fe, position, scene.Name,
                        Novel.Services.ContextMenuService.SceneItems(scene));
                    break;
            }
            e.Handled = true;
        }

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

        private void OnSceneDesign(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Scene scene)
            {
                ViewModel.EditSceneCommand.Execute(scene);
            }
        }

        private void OnSceneBgm(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is Scene scene)
            {
                ViewModel.TrySceneBgmCommand.Execute(scene);
            }
        }

        private void OnAddScene(object sender, RoutedEventArgs e)
            => ViewModel.AddSceneCommand.Execute(null);
    }
}
