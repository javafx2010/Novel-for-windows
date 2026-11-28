namespace Novel.Services;

/// <summary>内置头像项。</summary>
public sealed record AvatarItem(string Id, string Group, string Label, string Glyph);

/// <summary>内置头像清单：人物 / 宠物两组，与原型一致。</summary>
public static class AvatarCatalog
{
    public static readonly AvatarItem[] Items =
    {
        new("man1",     "人物", "男子",     "🧑"),
        new("man2",     "人物", "成年男性", "👨"),
        new("woman1",   "人物", "女子",     "👩"),
        new("woman2",   "人物", "女孩",     "👧"),
        new("boy",      "人物", "男孩",     "👦"),
        new("oldman",   "人物", "老者",     "👴"),
        new("oldwoman", "人物", "老妇",     "👵"),
        new("worker",   "人物", "工人",     "👷"),
        new("mech",     "人物", "修理师",   "🧑‍🔧"),
        new("science",  "人物", "科学家",   "👩‍🔬"),
        new("doctor",   "人物", "医生",     "👨‍⚕️"),
        new("teacher",  "人物", "教师",     "🧑‍🏫"),
        new("police",   "人物", "警察",     "👮"),
        new("detective","人物", "侦探",     "🕵️"),
        new("business", "人物", "职员",     "🧑‍💼"),
        new("artist",   "人物", "艺术家",   "👩‍🎨"),
        new("cat",      "宠物", "猫",       "🐱"),
        new("dog",      "宠物", "狗",       "🐶"),
        new("fox",      "宠物", "狐狸",     "🦊"),
        new("wolf",     "宠物", "狼",       "🐺"),
        new("rabbit",   "宠物", "兔子",     "🐰"),
        new("bear",     "宠物", "熊",       "🐻"),
        new("panda",    "宠物", "熊猫",     "🐼"),
        new("bird",     "宠物", "鸟",       "🐦"),
        new("fish",     "宠物", "鱼",       "🐟"),
        new("dragon",   "宠物", "龙",       "🐉"),
        new("owl",      "宠物", "猫头鹰",   "🦉"),
        new("horse",    "宠物", "马",       "🐴"),
        new("tiger",    "宠物", "虎",       "🐯"),
        new("mouse",    "宠物", "鼠",       "🐭"),
    };

    public static AvatarItem? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : Items.FirstOrDefault(a => a.Id == id);

    public static string GlyphOf(string? id) => Find(id)?.Glyph ?? "";
}
