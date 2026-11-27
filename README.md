# 墨匠 · Novel for Windows

面向中文长篇小说创作的结构化写作工作台。以"书 → 卷 → 章"组织稿本，围绕章节编辑器提供人物、设定、时间线、大纲与全文检索等创作资料视图，并内置基于 Edge TTS 的章节朗读。

## 功能

### 三栏创作台
- **左侧**：项目树（卷 / 章节层级，支持标题过滤）+ 全书统计
- **中央**：五个视图页签切换
  - **编辑器**：RichEditBox 富文本编辑，支持正文 / 标题 1 / 标题 2 / 引用段落样式，加粗、斜体、下划线，撤销 / 重做，实时字数统计
  - **大纲**：全卷章节的状态、视角、简介一览
  - **时间线**：事件按章节排列的创作时间轴
  - **检索**：标题与正文全文检索，命中句高亮
  - **关系图**：Canvas 力导向式人物关系图，节点可拖拽，按关系类型着色
- **右侧**：创作资料栏 —— 笔记（灵感 / 待办 / 伏笔）、人物卡片、设定词条、章节属性（状态 / 视角 / 标签 / 简介）

### 朗读（Edge TTS）
- 编辑器内划选段落 → 右键菜单 →「开始朗读」；无选区时朗读本章全文
- 暂停 / 继续 / 停止，语速 0.5x – 2x 可调
- 逐句合成播放（预合成下一句），编辑器内高亮当前句并滚动跟随
- 音色：晓伊（`zh-CN-XiaoyiNeural`）；状态栏显示朗读进度

### 界面偏好持久化
本地偏好库（JSON 键值存储，位于打包应用沙盒 `LocalState`）自动记住：
- 窗口大小、位置与最大化状态（跨显示器越界自动回退居中）
- 夜间模式与专注模式开关
- 上次项目文件、上次编辑章节、视图与侧栏页签

### 项目文件
- 保存 / 打开 / 另存为：JSON 格式（`.json`），含书稿结构、章节富文本、人物、关系、词条、时间线与笔记
- 导出：整本导出为 TXT（分卷分章、含章节标题）

## 技术栈

| 项 | 说明 |
| --- | --- |
| 框架 | WinUI 3 / Windows App SDK，.NET 10（`net10.0-windows10.0.26100.0`） |
| 架构 | MVVM（CommunityToolkit.Mvvm：`ObservableProperty` / `RelayCommand`） |
| 编辑器 | RichEditBox + RTF 文本块模型（标题 / 引用 / 正文） |
| 数据 | System.Text.Json 项目序列化；本地偏好库 |
| 朗读 | edge-tts 命令行合成 + MediaPlayer 播放 |
| 打包 | 单项目 MSIX（开发调试走 winapp CLI 注册标识） |

## 构建与运行

需要 Windows 10 1809+ / Windows 11、.NET 10 SDK 与 Windows App SDK。

```powershell
# 构建
dotnet build Novel.csproj -c Debug -p:Platform=x64

# 构建并启动（winapp 自动注册调试标识）
dotnet run -c Debug -p:Platform=x64
```

### 朗读功能依赖

朗读通过 [edge-tts](https://github.com/rany2/edge-tts) 命令行在线合成，需要安装 Python 并联网：

```powershell
py -m pip install edge-tts
```

应用按 `edge-tts` → `py -m edge_tts` → `python -m edge_tts` 顺序探测可用命令；未安装或离线时朗读不可用（不影响其他功能）。

## 项目结构

```
Novel/
├── App.xaml(.cs)              # 应用入口
├── MainWindow.xaml(.cs)       # 主窗口（标题栏、几何恢复）
├── MainPage.xaml(.cs)         # 三栏创作台壳
├── Themes/WenshuTheme.xaml    # 主题字典（浅色 / 深色）
├── Models/NovelModels.cs      # Book/Volume/Chapter/Character/... 数据模型
├── ViewModels/
│   ├── MainViewModel.cs       # 主视图模型（章节流、字数目标、检索、保存）
│   └── VolumeNode.cs          # 项目树节点
├── Views/
│   ├── EditorPage.xaml(.cs)   # 章节编辑器（含朗读右键菜单）
│   ├── OutlinePage.xaml(.cs)  # 大纲
│   ├── TimelinePage.xaml(.cs) # 时间线
│   ├── SearchPage.xaml(.cs)   # 全文检索
│   └── RelationsPage.xaml(.cs)# 人物关系图
└── Services/
    ├── ProjectService.cs      # 项目文件打开 / 保存（JSON）
    ├── PreferencesService.cs  # 本地偏好库
    ├── TtsService.cs          # Edge TTS 朗读服务
    ├── RtfText.cs             # RTF ⇄ 纯文本 / 字数统计
    └── Converters.cs          # 值转换器
```

## 许可

仅用于个人学习与创作。
