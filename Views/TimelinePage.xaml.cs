using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Novel.Models;
using Novel.ViewModels;

namespace Novel.Views
{
    /// <summary>故事时间线：按分卷分组的事件卡网格（原型 timeline 页签）。</summary>
    public sealed partial class TimelinePage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        public TimelinePage()
        {
            InitializeComponent();
            NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
        }

        /// <summary>卡片整体点击 → 打开事件设计对话框。</summary>
        private void OnEventCardClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TimelineEvent evt)
            {
                ViewModel.EditEventCommand.Execute(evt);
            }
        }

        /// <summary>人物标签 → 跳转资源池角色卡。</summary>
        private void OnCharChipClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is Guid id)
            {
                ViewModel.FocusPoolCard("chars", id);
                ViewModel.SwitchViewCommand.Execute("pool");
            }
        }

        /// <summary>「跳转」按钮 → 打开第一个关联章节的正文。</summary>
        private void OnJumpClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TimelineEvent evt
                && evt.EffectiveChapterIds.Count > 0)
            {
                ViewModel.OpenChapterById(evt.EffectiveChapterIds[0]);
            }
        }
    }
}
