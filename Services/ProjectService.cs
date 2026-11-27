using System.Text.Json;
using System.Text.Json.Serialization;
using Novel.Models;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace Novel.Services
{
    /// <summary>小说项目的打开与保存（JSON 文件，通过文件选取器）。</summary>
    public static class ProjectService
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() },
        };

        public static string? LastOpenedPath { get; private set; }

        /// <summary>弹出打开对话框，反序列化项目；取消返回 null。</summary>
        public static async Task<NovelProject?> OpenAsync()
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
            picker.FileTypeFilter.Add(".json");
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;

            var file = await picker.PickSingleFileAsync();
            if (file is null) return null;

            var json = await FileIO.ReadTextAsync(file);
            var project = JsonSerializer.Deserialize<NovelProject>(json, Options);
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
            picker.FileTypeChoices.Add("小说项目", new List<string> { ".json" });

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
