using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace Novel.Services
{
    /// <summary>取字符串首字，用于人物名册中的印章式字标。</summary>
    public sealed class FirstCharConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (value is string s)
            {
                s = s.Trim();
                if (s.Length > 0) return s[0].ToString();
            }
            return "？";
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    /// <summary>非空字符串显示，否则折叠。用于标签、角色定位等可选信息。</summary>
    public sealed class NonEmptyToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var s = value as string;
            return string.IsNullOrWhiteSpace(s) ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }
}
