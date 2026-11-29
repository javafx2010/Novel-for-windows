using System.Text.Json;
using System.Text.Json.Serialization;
using Novel.Models;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Novel.Services
{
    /// <summary>
    /// 小说工程文件的打开与保存（UTF-8 JSON，通过文件选取器）。
    /// 格式规范见 docs/工程文件格式规范.md：扩展名 .mojiang，
    /// 顶层对象为 NovelProject（含 format / formatVersion 标识）。
    /// </summary>
    public static class ProjectService
    {
        /// <summary>墨匠工程文件扩展名；旧版 .json 工程文件仍可打开。</summary>
        public const string FileExtension = ".mojiang";

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            // 规范与样例工程统一使用 camelCase 字段名；应用早期版本保存的是 PascalCase，
            // 读取时不区分大小写，两种写法都能打开；新保存的文件一律写 camelCase。
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() },
        };

        public static string? LastOpenedPath { get; private set; }

        /// <summary>弹出打开对话框，反序列化项目；取消返回 null。</summary>
        public static async Task<NovelProject?> OpenAsync()
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
            picker.FileTypeFilter.Add(FileExtension);
            picker.FileTypeFilter.Add(".json");
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;

            var file = await picker.PickSingleFileAsync();
            if (file is null) return null;

            var json = await FileIO.ReadTextAsync(file);
            NovelProject? project;
            try
            {
                project = JsonSerializer.Deserialize<NovelProject>(json, Options);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException("JSON 解析失败：" + ex.Message, ex);
            }
            if (project is not null) LastOpenedPath = file.Path;
            return project;
        }

        /// <summary>弹出另存为对话框并写入 JSON；取消返回 null。</summary>
        public static async Task<string?> SaveAsAsync(NovelProject project, string suggestedName)
        {
            var picker = new FileSavePicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;

            var invalid = Path.GetInvalidFileNameChars();
            var safe = string.IsNullOrWhiteSpace(suggestedName)
                ? "未命名小说"
                : string.Join('_', suggestedName.Split(invalid, StringSplitOptions.RemoveEmptyEntries));
            picker.SuggestedFileName = safe;
            picker.FileTypeChoices.Add("墨匠工程", new List<string> { FileExtension });

            var file = await picker.PickSaveFileAsync();
            if (file is null) return null;

            await FileIO.WriteTextAsync(file, JsonSerializer.Serialize(project, Options));
            return file.Path;
        }

        /// <summary>直接写入已有路径（保存/另存为之后的再次保存）。</summary>
        public static async Task SaveToPathAsync(NovelProject project, string path)
        {
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(project, Options));
        }

        /// <summary>按路径装载项目文件（启动时恢复上次工程用）；失败返回 null。</summary>
        public static NovelProject? TryLoadFromPath(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
                var project = JsonSerializer.Deserialize<NovelProject>(File.ReadAllText(path), Options);
                if (project is not null) LastOpenedPath = path;
                return project;
            }
            catch
            {
                return null;
            }
        }
    }
}
