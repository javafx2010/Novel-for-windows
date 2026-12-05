using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Novel.Models;
using Novel.Services;
using Windows.UI;

namespace Novel.Views;

/// <summary>
/// 右侧滑入设计抽屉（原型 7.2–7.4 / 8.1）：角色 5 区、事件 4 区、场景 4 区。
/// 所有面板由代码构建，保存时直接写回模型并刷新资源池 / 右栏 / 轨道。
/// </summary>
public sealed partial class DesignDrawer : UserControl
{
    private static readonly string[] Palette =
        { "#5B5BD6", "#2E9E6B", "#E8A33D", "#E5484D", "#B8578F", "#5A6B7D" };

    /// <summary>BGM 卡片区里「载入外部音频」这张特殊卡片的标记。</summary>
    private const string LoadCardId = "__load__";

    private static readonly (string Id, string Name, string Desc)[] VoicePresets =
    {
        ("", "默认", "系统默认 · 自动分配"),
        ("zh-CN-XiaoxiaoNeural", "温柔女声", "柔和 · 亲近"),
        ("zh-CN-YunyangNeural", "沉稳男声", "播报 · 冷静"),
        ("zh-CN-YunxiNeural", "活力男声", "自然 · 少年气"),
        ("zh-CN-YunjianNeural", "叙事男声", "厚实 · 沉稳"),
        ("zh-CN-YunxiaNeural", "少年声", "清亮 · 年少"),
    };

    private readonly Dictionary<string, Control> _controls = new();
    private object? _item;
    private string _color = "#5B5BD6";
    private string _avatar = "";
    private string _gender = "";
    private string _voice = "";
    private string _bgmId = "";
    private string _previewBgmId = "";
    private StackPanel? _bgmCardsSlot;   // 载入音频后原地重建 BGM 卡片
    private List<Guid> _chapterDraft = new();
    private List<Guid> _charDraft = new();
    private List<Guid> _eventDraft = new();

    public DesignDrawer()
    {
        InitializeComponent();
    }

    public void Show(object item)
    {
        _item = item;
        _controls.Clear();
        _previewBgmId = "";
        TitleText.Text = item switch
        {
            Character c => $"角色设计面板 · {c.Name}",
            TimelineEvent e => $"事件设计面板 · {e.DisplayTitle}",
            Scene s => $"场景设计面板 · {s.Name}",
            _ => "设计面板",
        };

        Host.Children.Clear();
        switch (item)
        {
            case Character c: BuildCharacter(c); break;
            case TimelineEvent e: BuildEvent(e); break;
            case Scene s: BuildScene(s); break;
        }

        Layer.Visibility = Visibility.Visible;
        var transform = new TranslateTransform { X = 470 };
        Sheet.RenderTransform = transform;
        var animation = new DoubleAnimation
        {
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(220)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(animation, transform);
        Storyboard.SetTargetProperty(animation, "X");
        var storyboard = new Storyboard { Children = { animation } };
        storyboard.Begin();
    }

    public void Close() => Layer.Visibility = Visibility.Collapsed;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnMaskTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => Close();

    // ———————————————————— 面板：角色 5 区 ————————————————————

    private void BuildCharacter(Character c)
    {
        _color = c.Color;
        _avatar = c.Avatar ?? "";
        _gender = c.Gender ?? "";
        _voice = c.Voice ?? "";
        _chapterDraft = c.ChapterIds.ToList();

        Host.Children.Add(Section(1, "基本信息"));
        Host.Children.Add(BuildAvatarPicker());
        AddField("name", "姓名", c.Name);
        AddField("role", "身份 / 定位", c.Role, "主角 · 钟表修理师");
        AddCombo("gender", "性别", new[] { "未指定", "男", "女" },
            _gender is "男" or "女" ? _gender : "未指定");
        AddField("tags", "标签（逗号分隔）", c.Tags);
        Host.Children.Add(Label("卡片主色"));
        Host.Children.Add(BuildPalette());

        Host.Children.Add(Section(2, "形象设计"));
        AddField("appearance", "外貌形象", c.Appearance, "衣着、体态、标志性细节…", 70);
        AddField("personality", "性格特质（逗号分隔）", c.Personality, "寡言，敏锐，固执");
        AddField("speech", "语言风格 / 口头禅", c.Speech, "多用短句，几乎不用语气词…", 70);
        AddField("desc", "人物简介", c.Description, "人物简介…", 80);

        Host.Children.Add(Section(3, "朗读音色（轨道对话用 TTS 逐级对生效）"));
        Host.Children.Add(BuildVoiceCards(c));
        Host.Children.Add(new TextBlock
        {
            Text = "旁白固定使用「晓伊」；角色音色可在轨道朗读时逐一生效",
            FontSize = 10.5,
            Foreground = Brush("WenshuInkTertiaryBrush"),
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });

        Host.Children.Add(Section(4, "内在驱动"));
        AddField("background", "背景", c.Background, "身世与过往…", 70);
        AddField("goal", "目标", c.Goal, "他 / 她想要什么…", 70);
        AddField("arc", "人物弧光", c.Arc, "从…走向…", 70);

        Host.Children.Add(Section(5, "参演关联"));
        Host.Children.Add(BuildChapterChips());
    }

    private void BuildEvent(TimelineEvent e)
    {
        _color = e.Color;
        _chapterDraft = e.EffectiveChapterIds.ToList();
        _charDraft = e.CharacterIds.ToList();

        Host.Children.Add(Section(1, "基本信息"));
        AddField("title", "事件名称", e.Title);
        AddField("date", "事件时间", e.Date, "星历 2147.03.12 · 深夜");
        AddCombo("etype", "事件类型", TimelineEvent.ETypes, e.EType);
        AddField("desc", "事件描述", e.Text, "发生了什么…", 80);

        Host.Children.Add(Section(2, "情节设计"));
        AddField("cause", "起因", e.Cause, "…", 60);
        AddField("process", "经过", e.Process, "…", 60);
        AddField("result", "结果", e.Result, "…", 60);

        Host.Children.Add(Section(3, "叙事功能"));
        AddField("foreshadow", "悬念与伏笔", e.Foreshadow, "…", 60);
        AddField("mood", "情绪基调", e.Mood, "神秘、压抑、尾音带一点温柔");
        Host.Children.Add(Label("主题色"));
        Host.Children.Add(BuildPalette());

        Host.Children.Add(Section(4, "关联设定"));
        AddCombo("volume", "所属分卷", UiShell.Vm.Volumes.Select(v => v.Title).ToArray(),
            UiShell.Vm.Volumes.FirstOrDefault(v => v.Id == e.VolumeId)?.Title ?? "");
        Host.Children.Add(BuildChapterChips());
        Host.Children.Add(BuildCharacterChips());
    }

    private void BuildScene(Scene s)
    {
        _color = s.Color;
        _bgmId = s.BgmId;
        _chapterDraft = s.ChapterIds.ToList();
        _charDraft = s.CharIds.ToList();
        _eventDraft = s.EventIds.ToList();

        Host.Children.Add(Section(1, "基本信息"));
        AddField("number", "场景编号", s.Number);
        AddField("name", "场景名称", s.Name);
        AddCombo("stype", "场景类型", Scene.STypes, s.SType);
        AddField("emoji", "场景图标（emoji）", s.Emoji, "🏚");
        AddField("tags", "标签（逗号分隔）", s.Tags);
        Host.Children.Add(Label("卡片主色"));
        Host.Children.Add(BuildPalette());

        Host.Children.Add(Section(2, "环境与氛围"));
        AddField("desc", "场景描述", s.Description, "…", 80);
        AddTwoFields("time", "时间", s.Time, "深夜 · 23:47", "weather", "天气", s.Weather, "雨后");
        AddTwoFields("light", "光线 / 色调", s.Light, "冷色 / 街灯昏黄", "mood", "氛围标签", s.Mood, "孤寂、悬疑");

        Host.Children.Add(Section(3, "BGM 背景音乐（内置曲库 / 工程音频）"));
        _bgmCardsSlot = new StackPanel();
        _bgmCardsSlot.Children.Add(BuildBgmCards());
        Host.Children.Add(_bgmCardsSlot);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 8, 0, 0) };
        var volume = new Slider
        {
            Header = "音量",
            Width = 180,
            Minimum = 0,
            Maximum = 1,
            StepFrequency = 0.1,
            Value = s.BgmVolume,
        };
        _controls["bgmVolume"] = volume;
        var loop = new CheckBox { Content = "循环", IsChecked = s.BgmLoop, VerticalAlignment = VerticalAlignment.Center };
        _controls["bgmLoop"] = loop;
        var fade = new CheckBox { Content = "淡入", IsChecked = s.BgmFade, VerticalAlignment = VerticalAlignment.Center };
        _controls["bgmFade"] = fade;
        row.Children.Add(volume);
        row.Children.Add(loop);
        row.Children.Add(fade);
        Host.Children.Add(row);

        Host.Children.Add(Section(4, "关联设定"));
        Host.Children.Add(BuildChapterChips());
        Host.Children.Add(BuildCharacterChips());
        Host.Children.Add(BuildEventChips());
    }

    // ———————————————————— 保存 ————————————————————

    private void OnSave(object sender, RoutedEventArgs e)
    {
        switch (_item)
        {
            case Character c: SaveCharacter(c); break;
            case TimelineEvent ev: SaveEvent(ev); break;
            case Scene s: SaveScene(s); break;
        }
        UiShell.Vm.RefreshPoolRefs();
        UiShell.Vm.SaveStatus = "未保存";
        UiShell.Track?.RefreshFromDesign();
        Close();
    }

    private void SaveCharacter(Character c)
    {
        var oldName = c.Name;
        c.Name = Text("name");
        c.Role = Text("role");
        var gender = Combo("gender");
        c.Gender = gender is "男" or "女" ? gender : "";
        c.Tags = Text("tags");
        c.Appearance = Text("appearance");
        c.Personality = Text("personality");
        c.Speech = Text("speech");
        c.Description = Text("desc");
        c.Background = Text("background");
        c.Goal = Text("goal");
        c.Arc = Text("arc");
        c.Avatar = _avatar.Length > 0 ? _avatar : null;
        c.Color = _color;
        c.Voice = _voice;
        c.ChapterIds = _chapterDraft;
        if (oldName != c.Name)
        {
            UiShell.Vm.PovOptions.Remove(oldName);
            UiShell.Vm.PovOptions.Add(c.Name);
        }
    }

    private void SaveEvent(TimelineEvent e)
    {
        e.Title = Text("title");
        e.Date = Text("date");
        e.EType = Combo("etype");
        e.Text = Text("desc");
        e.Cause = Text("cause");
        e.Process = Text("process");
        e.Result = Text("result");
        e.Foreshadow = Text("foreshadow");
        e.Mood = Text("mood");
        e.Color = _color;
        var volumes = UiShell.Vm.Volumes;
        var volumeTitle = Combo("volume");
        e.VolumeId = volumes.FirstOrDefault(v => v.Title == volumeTitle)?.Id;
        e.ChapterIds = _chapterDraft;
        e.CharacterIds = _charDraft;
        if (e.ChapterIds.Count > 0) e.ChapterId = e.ChapterIds[0];
    }

    private void SaveScene(Scene s)
    {
        s.Number = Text("number");
        s.Name = Text("name");
        s.SType = Combo("stype");
        s.Emoji = Text("emoji");
        s.Tags = Text("tags");
        s.Description = Text("desc");
        s.Time = Text("time");
        s.Weather = Text("weather");
        s.Light = Text("light");
        s.Mood = Text("mood");
        s.Color = _color;
        s.BgmId = _bgmId;
        s.BgmVolume = (_controls["bgmVolume"] as Slider)?.Value ?? 0.5;
        s.BgmLoop = (_controls["bgmLoop"] as CheckBox)?.IsChecked == true;
        s.BgmFade = (_controls["bgmFade"] as CheckBox)?.IsChecked == true;
        s.ChapterIds = _chapterDraft;
        s.CharIds = _charDraft;
        s.EventIds = _eventDraft;
    }

    // ———————————————————— 控件工厂 ————————————————————

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private static UIElement Section(int number, string text)
    {
        var circle = new Border
        {
            Width = 17,
            Height = 17,
            CornerRadius = new CornerRadius(9),
            Background = Brush("WenshuAccentBrush"),
        };
        circle.Child = new TextBlock
        {
            Text = number.ToString(),
            FontSize = 10,
            Foreground = new SolidColorBrush(Microsoft.UI.Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            Margin = new Thickness(0, 16, 0, 8),
        };
        row.Children.Add(circle);
        row.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = Brush("WenshuAccentBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        return row;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        Foreground = Brush("WenshuInkSecondaryBrush"),
        Margin = new Thickness(0, 6, 0, 3),
    };

    private void AddField(string key, string label, string value, string placeholder = "", double height = 34)
    {
        var box = new TextBox
        {
            Text = value,
            PlaceholderText = placeholder,
            Height = height,
            AcceptsReturn = height > 50,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _controls[key] = box;
        var panel = new StackPanel { Spacing = 0 };
        panel.Children.Add(Label(label));
        panel.Children.Add(box);
        Host.Children.Add(panel);
    }

    private void AddTwoFields(
        string keyA, string labelA, string valueA, string placeholderA,
        string keyB, string labelB, string valueB, string placeholderB)
    {
        var panel = new Grid { ColumnSpacing = 8 };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel();
        var right = new StackPanel();
        var boxA = new TextBox { Text = valueA, PlaceholderText = placeholderA, FontSize = 12 };
        var boxB = new TextBox { Text = valueB, PlaceholderText = placeholderB, FontSize = 12 };
        _controls[keyA] = boxA;
        _controls[keyB] = boxB;
        left.Children.Add(Label(labelA));
        left.Children.Add(boxA);
        right.Children.Add(Label(labelB));
        right.Children.Add(boxB);
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        panel.Children.Add(left);
        panel.Children.Add(right);
        Host.Children.Add(panel);
    }

    private void AddCombo(string key, string label, IEnumerable<string> values, string selected)
    {
        var list = values.ToList();
        var combo = new ComboBox
        {
            ItemsSource = list,
            SelectedItem = list.Contains(selected) ? selected : list.FirstOrDefault(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontSize = 12,
            MinWidth = 0,
        };
        _controls[key] = combo;
        var panel = new StackPanel();
        panel.Children.Add(Label(label));
        panel.Children.Add(combo);
        Host.Children.Add(panel);
    }

    private UIElement BuildPalette()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
        foreach (var hex in Palette)
        {
            var button = new Button
            {
                Tag = hex,
                Width = 24,
                Height = 24,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(HexColor(hex)),
                BorderBrush = new SolidColorBrush(Microsoft.UI.Colors.White),
                BorderThickness = new Thickness(hex == _color ? 2.5 : 1),
            };
            button.Click += (_, _) =>
            {
                _color = hex;
                foreach (var other in row.Children.OfType<Button>())
                {
                    other.BorderThickness = new Thickness((string)other.Tag == _color ? 2.5 : 1);
                }
            };
            row.Children.Add(button);
        }
        return row;
    }

    private UIElement BuildAvatarPicker()
    {
        var root = new StackPanel { Spacing = 8 };
        var current = new Border
        {
            Width = 42,
            Height = 42,
            CornerRadius = new CornerRadius(10),
            Background = Brush("WenshuAccentSoftBrush"),
            BorderBrush = Brush("WenshuStrokeBrush"),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        UpdateAvatarPreview(current, _avatar);
        root.Children.Add(current);

        // 头像网格收纳进选择器，默认收起；点当前头像或标题即可展开
        var expander = new Expander
        {
            Header = "内置头像（标签分组）· 点击展开",
            IsExpanded = false,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        current.PointerPressed += (_, _) => expander.IsExpanded = true;
        root.Children.Add(expander);

        var groups = AvatarCatalog.GenderedGroups().ToList();
        int PreferredTab(string gender) => string.IsNullOrWhiteSpace(gender)
            ? 0
            : Math.Max(0, groups.FindIndex(g => g.Items.Any(a => a.Gender == gender)));
        var selectedTab = PreferredTab(_gender);
        if (AvatarCatalog.Find(_avatar) is { } currentItem)
        {
            var hit = groups.FindIndex(g => g.Items.Any(a => a.Id == currentItem.Id));
            if (hit >= 0) selectedTab = hit;
        }

        var avatarButtons = new List<Button>();
        var tabItems = new List<TabViewItem>();
        var tabs = new TabView
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = Brush("WenshuPaneBrush"),
            IsAddTabButtonVisible = false,
            TabWidthMode = TabViewWidthMode.SizeToContent,
        };

        foreach (var (title, items) in groups)
        {
            var wrap = new StackPanel { Spacing = 4 };
            StackPanel? row = null;
            var n = 0;
            foreach (var item in items)
            {
                if (n % 9 == 0)
                {
                    row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                    wrap.Children.Add(row);
                }
                var button = new Button
                {
                    Content = AvatarCatalog.IsImageAvatar(item.Id)
                        ? new Ellipse
                        {
                            Width = 30,
                            Height = 30,
                            Fill = AvatarCatalog.ImageBrushOf(item.Id, 72),
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center,
                        }
                        : (object)item.Glyph,
                    Tag = item.Id,
                    Width = 42,
                    Height = 36,
                    MinWidth = 0,
                    MinHeight = 0,
                    Padding = new Thickness(0),
                    FontSize = 16,
                    CornerRadius = new CornerRadius(7),
                    BorderThickness = new Thickness(_avatar == item.Id ? 2.5 : 1),
                    BorderBrush = _avatar == item.Id ? Brush("WenshuAccentBrush") : Brush("WenshuStrokeBrush"),
                };
                ToolTipService.SetToolTip(button, item.Gender.Length > 0
                    ? $"{item.Label} · {item.Gender}"
                    : item.Label);
                avatarButtons.Add(button);
                button.Click += (_, _) =>
                {
                    _avatar = item.Id;
                    UpdateAvatarPreview(current, _avatar);
                    expander.IsExpanded = false;
                    foreach (var other in avatarButtons)
                    {
                        var selected = (string?)other.Tag == _avatar;
                        other.BorderThickness = new Thickness(selected ? 2.5 : 1);
                        other.BorderBrush = selected ? Brush("WenshuAccentBrush") : Brush("WenshuStrokeBrush");
                    }
                };
                row!.Children.Add(button);
                n++;
            }

            var tab = new TabViewItem
            {
                Header = title,
                FontSize = 11,
                IsClosable = false,
                Content = new ScrollViewer
                {
                    Height = 200,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = wrap,
                },
            };
            tabItems.Add(tab);
            tabs.TabItems.Add(tab);
        }

        void SelectTab()
        {
            if (tabItems.Count > 0)
                tabs.SelectedItem = tabItems[Math.Clamp(selectedTab, 0, tabItems.Count - 1)];
        }
        SelectTab();
        tabs.Loaded += (_, _) => SelectTab();
        expander.Content = tabs;

        var import = new Button
        {
            Content = "📥 载入图片（收入工程）",
            FontSize = 11,
            Padding = new Thickness(10, 4, 10, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        import.Click += async (_, _) =>
        {
            try
            {
                var asset = await ImportAssetAsync(ProjectAssets.KindAvatar, ".png", ".jpg", ".jpeg");
                if (asset is null) return;
                _avatar = ProjectAssets.IdPrefix + asset.Id;
                UpdateAvatarPreview(current, _avatar);
                expander.IsExpanded = false;
                foreach (var other in avatarButtons)
                {
                    var selected = (string?)other.Tag == _avatar;
                    other.BorderThickness = new Thickness(selected ? 2.5 : 1);
                    other.BorderBrush = selected ? Brush("WenshuAccentBrush") : Brush("WenshuStrokeBrush");
                }
                UiShell.Vm.SaveStatus = "未保存";
            }
            catch (Exception ex)
            {
                await ShowMessageAsync("载入头像失败", ex.Message);
            }
        };
        root.Children.Add(import);
        return root;
    }

    /// <summary>头像预览：插画组显示图片，其余显示 emoji 字形（无头像回退 🧑）。</summary>
    private static void UpdateAvatarPreview(Border current, string avatarId)
    {
        current.Child = AvatarCatalog.IsImageAvatar(avatarId)
            ? new Ellipse { Fill = AvatarCatalog.ImageBrushOf(avatarId, 84) }
            : new TextBlock
            {
                Text = avatarId.Length > 0 ? AvatarCatalog.GlyphOf(avatarId) : "🧑",
                FontSize = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
    }

    private UIElement BuildVoiceCards(Character character)
    {
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < (VoicePresets.Length + 1) / 2; i++) grid.RowDefinitions.Add(new RowDefinition());

        var cards = new List<Border>();
        foreach (var (preset, index) in VoicePresets.Select((p, i) => (p, i)))
        {
            var card = new Border
            {
                Tag = preset.Id,
                Padding = new Thickness(9, 7, 9, 7),
                Background = Brush("WenshuCardBrush"),
                BorderBrush = _voice == preset.Id ? Brush("WenshuAccentBrush") : Brush("WenshuStrokeBrush"),
                BorderThickness = new Thickness(_voice == preset.Id ? 2 : 1),
                CornerRadius = new CornerRadius(9),
            };
            var inner = new Grid();
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inner.Children.Add(new TextBlock
            {
                Text = preset.Id.Length == 0 ? "🎚" : "🎙",
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0),
            });
            var info = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = preset.Name, FontSize = 11.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            info.Children.Add(new TextBlock { Text = preset.Desc, FontSize = 9.5, Foreground = Brush("WenshuInkTertiaryBrush") });
            Grid.SetColumn(info, 1);
            inner.Children.Add(info);
            var play = new Button
            {
                Content = "▶",
                FontSize = 10,
                Width = 26,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(13),
                Background = Brush("WenshuAccentSoftBrush"),
                Foreground = Brush("WenshuAccentBrush"),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            play.Click += (_, _) =>
            {
                var voice = preset.Id.Length > 0 ? preset.Id : VoiceCatalog.ResolveVoice(character);
                TtsService.Instance.Play(new[]
                {
                    new TtsSegment { Text = $"你好，我是{character.Name}。", Voice = voice },
                });
            };
            Grid.SetColumn(play, 2);
            inner.Children.Add(play);
            card.Child = inner;
            card.Tapped += (_, _) =>
            {
                _voice = preset.Id;
                foreach (var other in cards)
                {
                    var selected = (string?)other.Tag == _voice;
                    other.BorderBrush = selected ? Brush("WenshuAccentBrush") : Brush("WenshuStrokeBrush");
                    other.BorderThickness = new Thickness(selected ? 2 : 1);
                }
            };
            cards.Add(card);
            Grid.SetRow(card, index / 2);
            Grid.SetColumn(card, index % 2);
            grid.Children.Add(card);
        }
        return grid;
    }

    private UIElement BuildBgmCards()
    {
        var options = new List<(string Id, string Emoji, string Name, string Desc)>
        {
            ("", "🚫", "无 BGM", "该场景不播放背景音乐"),
            (LoadCardId, "📥", "载入", "选择外部音频，收入工程文件"),
        };
        foreach (var track in BgmCatalog.AllTracks)
        {
            options.Add((track.Id, track.Emoji, track.Name, track.Desc));
        }
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < (options.Count + 1) / 2; i++) grid.RowDefinitions.Add(new RowDefinition());

        var cards = new List<Border>();
        foreach (var (option, index) in options.Select((p, i) => (p, i)))
        {
            var card = new Border
            {
                Tag = option.Id,
                Padding = new Thickness(9, 7, 9, 7),
                Background = Brush("WenshuCardBrush"),
                BorderBrush = _bgmId == option.Id ? Brush("WenshuAccentBrush") : Brush("WenshuStrokeBrush"),
                BorderThickness = new Thickness(_bgmId == option.Id ? 2 : 1),
                CornerRadius = new CornerRadius(9),
            };
            var inner = new Grid();
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inner.Children.Add(new TextBlock { Text = option.Emoji, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
            var info = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = option.Name, FontSize = 11.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            info.Children.Add(new TextBlock { Text = option.Desc, FontSize = 9.5, Foreground = Brush("WenshuInkTertiaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(info, 1);
            inner.Children.Add(info);
            if (option.Id != LoadCardId)
            {
                var play = new Button
                {
                    Content = "▶",
                    FontSize = 10,
                    Width = 26,
                    MinWidth = 0,
                    MinHeight = 0,
                    Padding = new Thickness(0),
                    CornerRadius = new CornerRadius(13),
                    Background = Brush("WenshuAccentSoftBrush"),
                    Foreground = Brush("WenshuAccentBrush"),
                    BorderThickness = new Thickness(0),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                play.Click += (_, _) =>
                {
                    if (option.Id.Length == 0) { BgmService.Instance.Stop(); return; }
                    if (_previewBgmId == option.Id && BgmService.Instance.IsPlaying)
                    {
                        BgmService.Instance.Stop();
                        _previewBgmId = "";
                        return;
                    }
                    var track = BgmCatalog.Find(option.Id);
                    if (track is null) return;
                    BgmService.Instance.Play(track, "试听", 0.5, false);
                    _previewBgmId = option.Id;
                };
                Grid.SetColumn(play, 2);
                inner.Children.Add(play);
            }
            card.Child = inner;
            card.Tapped += async (_, _) =>
            {
                if (option.Id == LoadCardId)
                {
                    await LoadAudioAsync();
                    return;
                }
                _bgmId = option.Id;
                foreach (var other in cards)
                {
                    var selected = (string?)other.Tag == _bgmId;
                    other.BorderBrush = selected ? Brush("WenshuAccentBrush") : Brush("WenshuStrokeBrush");
                    other.BorderThickness = new Thickness(selected ? 2 : 1);
                }
            };
            cards.Add(card);
            Grid.SetRow(card, index / 2);
            Grid.SetColumn(card, index % 2);
            grid.Children.Add(card);
        }
        return grid;
    }

    /// <summary>载入外部音频：复制进工程资源目录、登记清单，并选中新曲目。</summary>
    private async Task LoadAudioAsync()
    {
        try
        {
            var asset = await ImportAssetAsync(ProjectAssets.KindAudio, ".mp3", ".wav");
            if (asset is null) return;
            _bgmId = ProjectAssets.IdPrefix + asset.Id;
            RebuildBgmCards();
            UiShell.Vm.SaveStatus = "未保存";
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("载入音频失败", ex.Message);
        }
    }

    private void RebuildBgmCards()
    {
        if (_bgmCardsSlot is null) return;
        _bgmCardsSlot.Children.Clear();
        _bgmCardsSlot.Children.Add(BuildBgmCards());
    }

    /// <summary>
    /// 导入外部资源；工程尚未保存时先触发保存 —— 资源必须落在工程目录里，
    /// 否则工程文件还没有可写入的位置。
    /// </summary>
    private static async Task<ProjectAsset?> ImportAssetAsync(string kind, params string[] extensions)
    {
        if (ProjectAssets.ProjectPath is null)
        {
            await UiShell.Vm.SaveProjectCommand.ExecuteAsync(null);
            if (ProjectAssets.ProjectPath is null)
            {
                await ShowMessageAsync("需要先保存工程",
                    "外部资源要收入工程目录，请先保存工程（Ctrl+S）后再载入。");
                return null;
            }
        }
        return await ProjectAssets.ImportAsync(kind, extensions);
    }

    private static async Task ShowMessageAsync(string title, string message)
    {
        await new ContentDialog
        {
            Title = title,
            CloseButtonText = "关闭",
            XamlRoot = App.Window.Content.XamlRoot,
            Content = new TextBlock
            {
                Width = 360,
                TextWrapping = TextWrapping.Wrap,
                Text = message,
            },
        }.ShowAsync();
    }

    private UIElement BuildChapterChips() => BuildChips("关联章节（点选建立 / 取消关联，按分卷分组）",
        UiShell.Vm.Volumes.SelectMany(v => v.Chapters.Select(c => (c.Id, Text: v.Title + " · " + c.Title))),
        _chapterDraft);

    private UIElement BuildCharacterChips() => BuildChips("关联角色（可多选）",
        UiShell.Vm.Characters.Select(c => (c.Id, Text: c.Name)), _charDraft);

    private UIElement BuildEventChips() => BuildChips("关联事件（可多选）",
        UiShell.Vm.TimelineEvents.Select(e => (e.Id, Text: e.DisplayTitle)), _eventDraft);

    private static UIElement BuildChips(string label, IEnumerable<(Guid Id, string Text)> items, List<Guid> draft)
    {
        var root = new StackPanel { Spacing = 5 };
        root.Children.Add(Label(label));
        var rows = new StackPanel { Spacing = 5 };
        StackPanel? row = null;
        var n = 0;
        foreach (var item in items)
        {
            if (n % 3 == 0)
            {
                row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
                rows.Children.Add(row);
            }
            var toggle = new ToggleButton
            {
                Content = item.Text,
                Tag = item.Id,
                IsChecked = draft.Contains(item.Id),
                FontSize = 10.5,
                Padding = new Thickness(8, 3, 8, 4),
                MinHeight = 0,
                MinWidth = 0,
                CornerRadius = new CornerRadius(9),
            };
            toggle.Click += (_, _) =>
            {
                if (toggle.IsChecked == true)
                {
                    if (!draft.Contains(item.Id)) draft.Add(item.Id);
                }
                else
                {
                    draft.Remove(item.Id);
                }
            };
            row!.Children.Add(toggle);
            n++;
        }
        if (n == 0)
        {
            rows.Children.Add(new TextBlock
            {
                Text = "暂无可关联项",
                FontSize = 10.5,
                Foreground = Brush("WenshuInkTertiaryBrush"),
            });
        }
        root.Children.Add(rows);
        return root;
    }

    private string Text(string key) => (_controls[key] as TextBox)?.Text.Trim() ?? "";

    private string Combo(string key) => (_controls[key] as ComboBox)?.SelectedItem as string ?? "";

    private static Color HexColor(string hex)
    {
        try
        {
            var value = hex.TrimStart('#');
            if (value.Length == 6)
            {
                return Color.FromArgb(255,
                    Convert.ToByte(value[..2], 16),
                    Convert.ToByte(value.Substring(2, 2), 16),
                    Convert.ToByte(value.Substring(4, 2), 16));
            }
        }
        catch { }
        return Microsoft.UI.Colors.Gray;
    }
}
