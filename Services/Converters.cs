using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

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

    /// <summary>内置头像 id → emoji 字形（无头像返回空串）。</summary>
    public sealed class AvatarGlyphConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) =>
            value is string id ? AvatarCatalog.GlyphOf(id) : "";

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    /// <summary>内置头像 id → Visibility（Invert=true 时：无头像才显示）。</summary>
    public sealed class AvatarToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            // 图片头像（写实 / 插画）由 Ellipse 单独渲染：emoji 与姓名首字两个分支都必须隐藏
            if (value is string vid && AvatarCatalog.IsImageAvatar(vid)) return Visibility.Collapsed;

            var has = value is string id && AvatarCatalog.Find(id) is not null;
            if (Invert) has = !has;
            return has ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    /// <summary>图片头像（插画组）→ 圆形头像画刷（用于 Ellipse.Fill）；其余返回 null。</summary>
    public sealed class AvatarImageSourceConverter : IValueConverter
    {
        public object? Convert(object value, Type targetType, object parameter, string language) =>
            value is string id && AvatarCatalog.ImageSourceOf(id) is { } src
                ? new ImageBrush { ImageSource = src, Stretch = Stretch.UniformToFill }
                : null;

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    /// <summary>是否图片头像 → Visibility（用于 Ellipse 显隐）。</summary>
    public sealed class AvatarImageVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) =>
            value is string id && AvatarCatalog.IsImageAvatar(id)
                ? Visibility.Visible
                : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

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

    /// <summary>当前键等于参数时显示（用于顶栏页签与右侧栏页签的选中态）。</summary>
    public sealed class KeyEqualsToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) =>
            string.Equals(value as string, parameter as string, StringComparison.Ordinal)
                ? Visibility.Visible
                : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    /// <summary>章节状态 → 状态圆点画刷（已完成绿、写作中与待修改橙、草稿灰）。</summary>
    public sealed class StatusToBrushConverter : IValueConverter
    {
        private static Brush? Resource(string key) =>
            Application.Current.Resources.TryGetValue(key, out var v) ? v as Brush : null;

        public object Convert(object value, Type targetType, object parameter, string language)
        {
            var status = value as string ?? "";
            return status switch
            {
                Models.ChapterStatus.Done => Resource("WenshuSuccessBrush") ?? new SolidColorBrush(Microsoft.UI.Colors.Green),
                Models.ChapterStatus.Writing or Models.ChapterStatus.Revise => Resource("WenshuWarningBrush") ?? new SolidColorBrush(Microsoft.UI.Colors.Orange),
                _ => Resource("WenshuInkTertiaryBrush") ?? new SolidColorBrush(Microsoft.UI.Colors.Gray),
            };
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    /// <summary>#RRGGBB 字符串 → SolidColorBrush（用于关系图节点 / 连线自定颜色）。</summary>
    public sealed class HexToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            try
            {
                var hex = (value as string ?? "").TrimStart('#');
                if (hex.Length == 6 && byte.TryParse(hex[..2], System.Globalization.NumberStyles.HexNumber, null, out var r)
                    && byte.TryParse(hex.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
                    && byte.TryParse(hex.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
                {
                    return new SolidColorBrush(Windows.UI.Color.FromArgb(255, r, g, b));
                }
            }
            catch { }
            return new SolidColorBrush(Microsoft.UI.Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }

    /// <summary>笔记时间 → 「今天 HH:mm / 昨天 HH:mm / MM-dd HH:mm」。</summary>
    public sealed class DateTimeToShortTextConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            if (value is DateTime t)
            {
                var now = DateTime.Now;
                if (t.Date == now.Date) return $"今天 {t:HH:mm}";
                if (t.Date == now.Date.AddDays(-1)) return $"昨天 {t:HH:mm}";
                return $"{t:MM-dd HH:mm}";
            }
            return "";
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language) =>
            throw new NotSupportedException();
    }
}
