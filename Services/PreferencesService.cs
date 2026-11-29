using System.Text.Json;
using System.Text.Json.Serialization;

namespace Novel.Services
{
    /// <summary>用户操作偏好（本地数据库：JSON 键值存储，随应用沙盒持久化）。</summary>
    public sealed class AppPreferences
    {
        // 窗口几何（默认普通窗口，不接近全屏）
        public int WindowWidth { get; set; } = 1200;
        public int WindowHeight { get; set; } = 780;
        /// <summary>窗口左上角 X；-32000 表示未记录（首启动默认居中）。</summary>
        public int WindowX { get; set; } = -32000;
        public int WindowY { get; set; } = -32000;
        /// <summary>仅记录当前是否最大化；兼容旧偏好文件保留，启动时一律以普通窗口打开。</summary>
        public bool IsMaximized { get; set; }

        // 界面偏好
        public bool IsDarkTheme { get; set; }

        // 工作现场
        public string LastProjectPath { get; set; } = "";
        public string LastChapterId { get; set; } = "";
        public string LastViewKey { get; set; } = "track";
        public string LastSideTab { get; set; } = "chars";

        /// <summary>最近打开的工程文件路径（最新在前，最多 8 条，启动台展示）。</summary>
        public List<string> RecentProjects { get; set; } = new();
    }

    /// <summary>
    /// 偏好服务：启动时从本地数据库（prefs.json）读取，任何变更后调用
    /// <see cref="Save"/> 立即落盘。打包应用写入 ApplicationData.LocalFolder
    /// （位于包沙盒 LocalState），数据量小，直接整文件读写。
    /// </summary>
    public static class PreferencesService
    {
        private static readonly object Lock = new();

        private static string? _filePath;
        private static string FilePath
        {
            get
            {
                if (_filePath is null)
                {
                    try
                    {
                        _filePath = Path.Combine(
                            Windows.Storage.ApplicationData.Current.LocalFolder.Path, "prefs.json");
                    }
                    catch
                    {
                        // 非打包环境回退到 LOCALAPPDATA
                        _filePath = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "MoJiang", "prefs.json");
                    }
                }
                return _filePath;
            }
        }

        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        private static AppPreferences? _current;

        /// <summary>当前偏好（首次访问时从本地数据库装载）。</summary>
        public static AppPreferences Current
        {
            get
            {
                if (_current is null) _current = Load();
                return _current;
            }
        }

        /// <summary>把当前偏好写回本地数据库。</summary>
        public static void Save()
        {
            lock (Lock)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, Options));
                }
                catch
                {
                    // 偏好写入失败不应影响主流程
                }
            }
        }

        private static AppPreferences Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var prefs = JsonSerializer.Deserialize<AppPreferences>(File.ReadAllText(FilePath), Options);
                    if (prefs is not null) return prefs;
                }
            }
            catch
            {
                // 数据库损坏时回退默认值
            }
            return new AppPreferences();
        }
    }
}
