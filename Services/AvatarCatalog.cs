using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Novel.Services;

/// <summary>内置头像项。</summary>
public sealed record AvatarItem(string Id, string Group, string Label, string Glyph);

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

    public static readonly AvatarItem[] Items = BuildItems();

    private static AvatarItem[] BuildItems()
    {
        var list = new List<AvatarItem>(RealisticPeopleCount + RealisticAnimalCount + ImageAvatarCount);
        for (var i = 1; i <= RealisticPeopleCount; i++)
        {
            var legacy = i <= _legacyPeopleIds.Length;
            list.Add(new AvatarItem(
                legacy ? _legacyPeopleIds[i - 1] : $"p{i:000}",
                RealisticPeopleGroup,
                legacy ? _legacyPeopleLabels[i - 1] : $"写实人物 {i}",
                ""));
        }
        for (var i = 1; i <= RealisticAnimalCount; i++)
        {
            var legacy = i <= _legacyAnimalIds.Length;
            list.Add(new AvatarItem(
                legacy ? _legacyAnimalIds[i - 1] : $"a{i:000}",
                RealisticAnimalGroup,
                legacy ? _legacyAnimalLabels[i - 1]
                    : _animalExtLabels[i - _legacyAnimalIds.Length - 1],
                ""));
        }
        for (var i = 1; i <= ImageAvatarCount; i++)
            list.Add(new AvatarItem($"av{i:000}", ImageGroup, $"头像 {i}", ""));
        return list.ToArray();
    }

    public static AvatarItem? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : Items.FirstOrDefault(a => a.Id == id);

    public static string GlyphOf(string? id) => Find(id)?.Glyph ?? "";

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
        bmp.UriSource = new Uri($"ms-appx:///Assets/Avatars/{id}.jpg");
        return bmp;
    }

    /// <summary>图片头像 → 圆形填充画刷（用于 Ellipse.Fill）；非图片头像返回 null。</summary>
    public static Brush? ImageBrushOf(string? id, int decodePixelWidth = 128) =>
        ImageSourceOf(id, decodePixelWidth) is { } src
            ? new ImageBrush { ImageSource = src, Stretch = Stretch.UniformToFill }
            : null;
}
