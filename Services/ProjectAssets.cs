using System.Text;
using Novel.Models;
using Windows.Storage.Pickers;

namespace Novel.Services;

/// <summary>
/// 工程资源目录：与工程文件同名、位于同一父目录，例如《星海拾遗》.mojiang →《星海拾遗》.assets/。
/// 外部头像 / 音频通过 FileOpenPicker 选择后复制进来，工程文件里只登记相对路径，
/// 因此「工程文件 + 资源目录」可以整体搬迁，引用不会失效。
/// </summary>
public static class ProjectAssets
{
    public const string RootSuffix = ".assets";
    public const string AvatarFolder = "avatars";
    public const string AudioFolder = "audio";
    public const string KindAvatar = "avatar";
    public const string KindAudio = "audio";

    /// <summary>模型里引用工程资源的前缀：scene.bgmId / character.avatar = "asset:" + 资源 Id。</summary>
    public const string IdPrefix = "asset:";

    private static readonly List<ProjectAsset> _assets = new();
    private static string? _projectPath;

    public static IReadOnlyList<ProjectAsset> Assets => _assets;

    /// <summary>当前绑定的工程文件路径；新建 / 样例工程尚未落盘时为 null。</summary>
    public static string? ProjectPath => _projectPath;

    public static string RootOf(string projectPath)
    {
        var dir = Path.GetDirectoryName(projectPath) ?? AppContext.BaseDirectory;
        return Path.Combine(dir, Path.GetFileNameWithoutExtension(projectPath) + RootSuffix);
    }

    public static string? Root => _projectPath is { Length: > 0 } path ? RootOf(path) : null;

    /// <summary>装载 / 新建 / 另存为时绑定工程与资源清单，并让外部音频解码缓存失效。</summary>
    public static void Bind(string? projectPath, IEnumerable<ProjectAsset>? assets)
    {
        _projectPath = string.IsNullOrWhiteSpace(projectPath) ? null : projectPath;
        _assets.Clear();
        if (assets is not null) _assets.AddRange(assets);
        BgmService.InvalidateExternalCache();
    }

    /// <summary>建立工程目录结构（avatars / audio）并写入说明文件。</summary>
    public static void EnsureDirectories(string projectPath)
    {
        try
        {
            var root = RootOf(projectPath);
            Directory.CreateDirectory(Path.Combine(root, AvatarFolder));
            Directory.CreateDirectory(Path.Combine(root, AudioFolder));
            var readme = Path.Combine(root, "README.txt");
            if (File.Exists(readme)) return;
            File.WriteAllText(readme,
                "墨匠工程资源目录\n" +
                "================\n" +
                "与工程文件同名、同一父目录；工程文件内的 assets 清单用相对路径引用这里的文件。\n" +
                "搬迁时请把工程文件与本目录一起移动。\n\n" +
                "avatars/  外部头像图片（png / jpg），由角色设计面板「载入图片」导入\n" +
                "audio/    外部音频（mp3 / wav），由场景设计面板 BGM「载入」导入\n\n" +
                "请勿手动改文件名；文件缺失时，引用它的场景 / 人物会回退到内置资源。\n",
                new UTF8Encoding(false));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>资源相对路径 → 当前工程的绝对路径。</summary>
    public static string? Resolve(string relativePath)
    {
        if (Root is not { } root || string.IsNullOrWhiteSpace(relativePath)) return null;
        return Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
    }

    /// <summary>按资源 Id（可带 asset: 前缀）查清单项。</summary>
    public static ProjectAsset? Find(string id)
    {
        var key = id.StartsWith(IdPrefix, StringComparison.Ordinal) ? id[IdPrefix.Length..] : id;
        return _assets.FirstOrDefault(a => a.Id == key);
    }

    /// <summary>按资源 Id 取绝对路径；工程未保存 / 清单里没有时返回 null。</summary>
    public static string? AbsoluteOfId(string id) =>
        Find(id) is { } asset ? Resolve(asset.Path) : null;

    /// <summary>工程音频 → BGM 曲目（供 BgmCatalog.Find / AllTracks 使用）。</summary>
    public static BgmTrack? FindAudio(string id) => AudioTracks.FirstOrDefault(t => t.Id == id);

    public static IEnumerable<BgmTrack> AudioTracks =>
        _assets.Where(a => a.Kind == KindAudio)
            .Select(a => new BgmTrack
            {
                Id = IdPrefix + a.Id,
                Emoji = "🎵",
                Name = a.Name,
                Desc = $"工程音频 · {a.Name}{a.Extension}",
                Chords = Array.Empty<double[]>(),
                FilePath = a.Path,
            });

    /// <summary>弹出文件选择器，把外部文件复制进对应资源目录并登记；取消返回 null。</summary>
    public static async Task<ProjectAsset?> ImportAsync(string kind, params string[] extensions)
    {
        var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
        foreach (var ext in extensions) picker.FileTypeFilter.Add(ext);
        var file = await picker.PickSingleFileAsync();
        return file is null ? null : ImportFromPath(file.Path, kind);
    }

    /// <summary>复制文件到资源目录（生成唯一文件名，不覆盖同名），并加入清单。</summary>
    public static ProjectAsset ImportFromPath(string sourcePath, string kind)
    {
        if (Root is not { } root)
            throw new InvalidOperationException("请先保存工程，再载入外部资源");
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("选择的外部文件不存在", sourcePath);

        var folder = kind == KindAvatar ? AvatarFolder : AudioFolder;
        Directory.CreateDirectory(Path.Combine(root, folder));
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        var id = Guid.NewGuid().ToString("N")[..12];
        var fileName = id + extension;
        File.Copy(sourcePath, Path.Combine(root, folder, fileName), overwrite: false);

        var asset = new ProjectAsset
        {
            Id = id,
            Kind = kind,
            Name = Path.GetFileNameWithoutExtension(sourcePath),
            Path = $"{folder}/{fileName}",
            Extension = extension,
        };
        _assets.Add(asset);
        return asset;
    }

    /// <summary>另存为后把资源目录搬到新工程旁，并重新绑定路径（相对路径保持不变）。</summary>
    public static void Relocate(string newProjectPath)
    {
        var oldRoot = Root;
        var newRoot = RootOf(newProjectPath);
        if (oldRoot is not null && Directory.Exists(oldRoot)
            && !string.Equals(oldRoot, newRoot, StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(newRoot);
            foreach (var file in Directory.GetFiles(oldRoot, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(newRoot, Path.GetRelativePath(oldRoot, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, overwrite: true);
            }
        }
        EnsureDirectories(newProjectPath);
        // 路径没变时不清空解码缓存，避免每次保存都重新解码工程音频
        if (!string.Equals(_projectPath, newProjectPath, StringComparison.OrdinalIgnoreCase))
            Bind(newProjectPath, _assets.ToList());
    }
}
