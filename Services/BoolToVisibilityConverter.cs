using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace Novel.Services
{
    /// <summary>bool → Visibility 转换器（Invert=true 时取反）。</summary>
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var b = value is bool v && v;
            if (Invert) b = !b;
            return b ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }
}
