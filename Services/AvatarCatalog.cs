using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Novel.Services;

/// <summary>内置头像项：Gender 为空表示动物 / 未区分，男 / 女用于头像选择器分组。</summary>
public sealed record AvatarItem(string Id, string Group, string Label, string Glyph, string Gender = "");

/// <summary>
/// 内置头像清单：全部为图片头像——「写实人物 / 写实动物」（RealVisXL 生成）与
/// 「插画」组（动漫风生成），资源位于 Assets/Avatars/{id}.jpg。
/// 早期 emoji 头像 id（man1 / cat 等）直接沿用为写实头像 id，旧工程引用无缝延续。
/// </summary>
public static class AvatarCatalog
{
    public const string RealisticPeopleGroup = "写实人物";
    public const string RealisticAnimalGroup = "写实动物";

    /// <summary>图片头像组名：该组成员渲染为 Assets/Avatars 图片而非姓名首字。</summary>
    public const string ImageGroup = "插画";

    public const string Male = "男";
    public const string Female = "女";

    public const int RealisticPeopleCount = 100;
    public const int RealisticAnimalCount = 30;
    public const int ImageAvatarCount = 100;

    // 旧 emoji 头像 id 与中文标签：写实头像沿用，保证旧工程里引用这些 id 的人物不掉头像
    private static readonly string[] _legacyPeopleIds =
        { "man1", "man2", "woman1", "woman2", "boy", "oldman", "oldwoman", "worker", "mech",
          "science", "doctor", "teacher", "police", "detective", "business", "artist" };
    private static readonly string[] _legacyPeopleLabels =
        { "男子", "成年男性", "女子", "女孩", "男孩", "老者", "老妇", "工人", "修理师",
          "科学家", "医生", "教师", "警察", "侦探", "职员", "艺术家" };
    private static readonly string[] _legacyAnimalIds =
        { "cat", "dog", "fox", "wolf", "rabbit", "bear", "panda", "bird", "fish",
          "dragon", "owl", "horse", "tiger", "mouse" };
    private static readonly string[] _legacyAnimalLabels =
        { "猫", "狗", "狐狸", "狼", "兔子", "熊", "熊猫", "鸟", "鱼", "龙", "猫头鹰", "马", "虎", "鼠" };
    private static readonly string[] _animalExtLabels =
        { "狮子", "大象", "梅花鹿", "猴子", "鹦鹉", "企鹅", "海豚", "雄鹰", "蛇", "鳄鱼",
          "鲸", "羊驼", "浣熊", "松鼠", "刺猬", "考拉" };

    // 人工标注的女性头像 id；其余写实人物 / 插画头像归入男性组，动物不做性别区分。
    private static readonly HashSet<string> _femaleLegacyIds = new(StringComparer.Ordinal)
        { "woman1", "woman2", "oldwoman", "science", "teacher", "artist" };
    private static readonly HashSet<int> _femaleRealisticNumbers = new()
    {
        18, 19, 23, 25, 27, 28, 30, 33, 39, 41, 44, 47, 48, 49, 50, 52,
        59, 60, 63, 64, 65, 72, 74, 75, 76, 81, 83, 87, 88, 89, 90, 91,
        92, 93, 94, 97, 98, 99,
    };
    private static readonly HashSet<int> _femaleImageNumbers = new()
    {
        1, 2, 4, 6, 7, 8, 9, 11, 12, 14, 16, 19, 21, 22, 23, 24, 27, 28,
        29, 32, 34, 36, 40, 41, 43, 44, 46, 47, 49, 50, 51, 52, 54, 56,
        57, 61, 62, 64, 66, 67, 71, 75, 76, 77, 81, 82, 84, 85, 86, 87,
        89, 90, 93, 94, 98, 99,
    };

    private static readonly (string Group, string Gender)[] _groupOrder =
    {
        (RealisticPeopleGroup, Male),
        (RealisticPeopleGroup, Female),
        (RealisticAnimalGroup, ""),
        (ImageGroup, Male),
        (ImageGroup, Female),
    };

    public static readonly AvatarItem[] Items = BuildItems();

    private static AvatarItem[] BuildItems()
    {
        var list = new List<AvatarItem>(RealisticPeopleCount + RealisticAnimalCount + ImageAvatarCount);
        for (var i = 1; i <= RealisticPeopleCount; i++)
        {
            var legacy = i <= _legacyPeopleIds.Length;
            var id = legacy ? _legacyPeopleIds[i - 1] : $"p{i:000}";
            list.Add(new AvatarItem(
                id,
                RealisticPeopleGroup,
                legacy ? _legacyPeopleLabels[i - 1] : $"写实人物 {i}",
                "",
                GenderFor(id, RealisticPeopleGroup)));
        }
        for (var i = 1; i <= RealisticAnimalCount; i++)
        {
            var legacy = i <= _legacyAnimalIds.Length;
            var id = legacy ? _legacyAnimalIds[i - 1] : $"a{i:000}";
            list.Add(new AvatarItem(
                id,
                RealisticAnimalGroup,
                legacy ? _legacyAnimalLabels[i - 1]
                    : _animalExtLabels[i - _legacyAnimalIds.Length - 1],
                ""));
        }
        for (var i = 1; i <= ImageAvatarCount; i++)
        {
            var id = $"av{i:000}";
            list.Add(new AvatarItem(id, ImageGroup, $"头像 {i}", "", GenderFor(id, ImageGroup)));
        }
        return list.ToArray();
    }

    /// <summary>按「组 + 性别」返回固定顺序的头像分组，供标签页使用。</summary>
    public static IEnumerable<(string Title, AvatarItem[] Items)> GenderedGroups()
    {
        foreach (var (group, gender) in _groupOrder)
        {
            var items = Items.Where(a => a.Group == group && a.Gender == gender).ToArray();
            if (items.Length == 0) continue;
            yield return (gender.Length == 0 ? group : $"{group} · {gender}", items);
        }
    }

    /// <summary>头像是否适用于指定性别：未指定性别 / 动物头像始终可用。</summary>
    public static bool MatchesGender(AvatarItem item, string? gender) =>
        string.IsNullOrWhiteSpace(gender) || item.Gender.Length == 0 || item.Gender == gender;

    /// <summary>内置头像，或引用工程资源目录里外部图片的 asset: id。</summary>
    public static AvatarItem? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null
        : id.StartsWith(ProjectAssets.IdPrefix, StringComparison.Ordinal)
            ? ProjectAssets.Find(id) is { } asset
                ? new AvatarItem(id, ImageGroup, asset.Name, "", "")
                : null
            : Items.FirstOrDefault(a => a.Id == id);

    public static string GlyphOf(string? id) => Find(id)?.Glyph ?? "";

    public static string GenderOf(string? id) => Find(id)?.Gender ?? "";

    /// <summary>是否图片头像（写实 / 插画组）：渲染为图片而非姓名首字。</summary>
    public static bool IsImageAvatar(string? id) =>
        Find(id)?.Group is ImageGroup or RealisticPeopleGroup or RealisticAnimalGroup;

    /// <summary>
    /// 图片头像的图片源（ms-appx 资源）；非图片头像返回 null。
    /// decodePixelWidth 控制解码尺寸以节省内存（0 = 按原图解码）。
    /// </summary>
    public static ImageSource? ImageSourceOf(string? id, int decodePixelWidth = 128)
    {
        if (id is null || !IsImageAvatar(id)) return null;
        var bmp = new BitmapImage();
        if (decodePixelWidth > 0) bmp.DecodePixelWidth = decodePixelWidth;
        if (id.StartsWith(ProjectAssets.IdPrefix, StringComparison.Ordinal))
        {
            var path = ProjectAssets.AbsoluteOfId(id);
            if (path is null || !File.Exists(path)) return null;   // 资源缺失：回退姓名首字
            bmp.UriSource = new Uri(path);
        }
        else
        {
            bmp.UriSource = new Uri($"ms-appx:///Assets/Avatars/{id}.jpg");
        }
        return bmp;
    }

    /// <summary>图片头像 → 圆形填充画刷（用于 Ellipse.Fill）；非图片头像返回 null。</summary>
    public static Brush? ImageBrushOf(string? id, int decodePixelWidth = 128) =>
        ImageSourceOf(id, decodePixelWidth) is { } src
            ? new ImageBrush { ImageSource = src, Stretch = Stretch.UniformToFill }
            : null;

    private static string GenderFor(string id, string group)
    {
        if (group == RealisticAnimalGroup) return "";
        if (group == RealisticPeopleGroup)
            return _femaleLegacyIds.Contains(id) || NumberIn(id, "p", _femaleRealisticNumbers)
                ? Female
                : Male;
        if (group == ImageGroup)
            return NumberIn(id, "av", _femaleImageNumbers) ? Female : Male;
        return "";
    }

    private static bool NumberIn(string id, string prefix, HashSet<int> numbers) =>
        id.StartsWith(prefix, StringComparison.Ordinal)
        && int.TryParse(id.AsSpan(prefix.Length), out var n)
        && numbers.Contains(n);
}
