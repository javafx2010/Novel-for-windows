# 墨匠 · Novel for Windows

面向中文长篇小说创作的结构化写作工作台。以"书 → 卷 → 章"组织稿本，以**轨道设计**为核心视图编排场景、人物泳道与对话台词，提供大纲、时间线、检索、人物关系图谱与人物资源池等创作视图，并内置基于 Edge TTS 的轨道配音试听与整章语音导出（配音 + BGM 混音）。

## 功能

### 启动台
- 最近项目列表、打开样例工程、新建工程，一键回主创作台

### 三栏创作台
- **左侧**：项目树（卷 / 章节层级，支持标题过滤、右键菜单）+ 全书统计
- **中央**：六个视图页签切换（默认轨道设计）
  - **轨道设计**：音频工作站式画布，详见下节
  - **大纲**：全卷章节的状态、视角、简介一览
  - **时间线**：事件按分卷分组排列的创作时间轴
  - **检索**：标题与正文全文检索，命中句高亮
  - **关系图**：Canvas 人物关系图谱，画布内右键建人、头像触点牵线建关系，关系标签直接编辑 / 删除，分层展开互不遮挡，支持节点拖拽与画布导航小视图
  - **人物池**：人物卡片网格（含内置头像），卡片可拖入轨道
- **右侧**：创作资料栏 —— 本章人物池（头像 chips，可拖入轨道）与笔记
- **设计抽屉**：人物 / 事件 / 场景的设计详情（头像、音色、内在驱动、BGM、叙事功能等分区）自右侧滑入，由资源池与轨道片段等入口打开

### 轨道设计（核心视图）
- **画布结构**：时钟标尺 + 场景带（场景色块，内嵌 BGM 试听按钮）+ 人物泳道（⠿ 手柄拖动排序、双击重命名）+ 事件标注行 + 红色播放头
- **空白抓手区**：事件轨道下方为独立分割的一行空白区，仅该区域鼠标呈手型、按住可拖动画布（左右 / 上下）；其余区域保持原有编辑 / 框选交互
- **片段交互**：人物池（旁白 / 人物头像 chip）拖入即建片段；拖拽移动、右缘拉伸定长；双击编辑台词；点击选中后由检查条精确调整类型 / 标签 / 台词 / 起止；0.5–3.0× 缩放
- **对话链**：相邻台词片段之间首尾相连的贝塞尔虚线（含方向箭头），配音时已播链段点亮、流光沿曲线跟随朗读进度；拖动 / 拉伸 / 轨道排序过程中曲线实时跟随
- **事件标注**：按事件关联人物画虚线连到对应泳道片段
- **播放头**：点标尺 / 拖红线定位，拖到轨道边缘自动滚动；试听从播放头当前位置起播（暂停后拖动红线再点「继续」即从新位置重新配音），支持右键「从此处播放」

### 配音与语音导出（Edge TTS）
- 多音色：旁白固定「晓伊」，角色按 Id 稳定分配 5 个 zh-CN 音色池（晓晓 / 云希 / 云健 / 云扬 / 云夏），可在人物设计中显式指定并试听
- 轨道试听：按对话链顺序逐段合成播放，片段红框高亮、播放头跟随，播放 / 暂停 / 继续 / 停止
- 语音导出：按轨道时间轴逐段角色配音（无台词章节回退为正文旁白朗读），叠加章节内场景 BGM 混音，输出 44.1kHz 单声道 16bit WAV；后台执行并显示进度，支持章节 / 卷 / 整本三种范围

### 场景池与 BGM
- 内置 9 首程序合成的氛围 BGM（无外部音频素材依赖），可调音量、循环、淡入淡出
- **背景音乐调制控制台**：轨道页底部按本章场景选曲目、实时调音量 / 循环 / 淡入并试听；参数写回场景，语音导出时按场景铺 BGM
- **BGM 波形图**：按合成 PCM 峰值绘制当前曲目波形，试听时已播放段高亮并显示播放头 / 时间，点击波形可从该位置定位试听

### 工程文件
- 保存 / 打开 / 另存为：JSON 格式（`.json`），含书稿结构、章节文本、人物、关系、词条、时间线、轨道、场景与笔记；内置「工程文件格式规范」文档与样例下载
- 配套命令行工具 `tools/txt_to_mojiang.py`：把 TXT 书稿按卷章转换为工程文件
- 自动保存：每 30 秒静默保存，可 `Ctrl+S` 手动保存

### 界面偏好持久化
本地偏好库（JSON 键值存储，位于打包应用沙盒 `LocalState`）自动记住：窗口大小 / 位置 / 最大化状态（跨显示器越界自动回退居中）、夜间模式开关、上次项目文件、上次编辑章节与视图页签、左右侧栏收起状态。

## 技术栈

| 项 | 说明 |
| --- | --- |
| 框架 | WinUI 3 / Windows App SDK，.NET 10（`net10.0-windows10.0.26100.0`） |
| 架构 | MVVM（CommunityToolkit.Mvvm：`ObservableProperty` / `RelayCommand`） |
| 画布 | 轨道画布 / 关系图均为 Canvas 自绘（贝塞尔对话链、力导向布局） |
| 数据 | System.Text.Json 项目序列化；本地偏好库 |
| 语音 | edge-tts 命令行合成 + MediaPlayer 播放；导出为内置 PCM 混音 |
| 打包 | 单项目 MSIX（开发调试走 winapp CLI 注册标识） |

## 构建与运行

需要 Windows 10 1809+ / Windows 11、.NET 10 SDK 与 Windows App SDK。

```powershell
# 构建
dotnet build Novel.csproj -c Debug -p:Platform=x64

# 构建并启动（winapp 自动注册调试标识）
dotnet run -c Debug -p:Platform=x64
```

### 语音功能依赖

配音与导出通过 [edge-tts](https://github.com/rany2/edge-tts) 命令行在线合成，需要安装 Python 并联网：

```powershell
py -m pip install edge-tts
```

应用按 `edge-tts` → `py -m edge_tts` → `python -m edge_tts` 顺序探测可用命令；未安装或离线时语音功能不可用（不影响其他功能）。

## 项目结构

```
Novel/
├── App.xaml(.cs)              # 应用入口
├── MainWindow.xaml(.cs)       # 主窗口（标题栏、几何恢复）
├── MainPage.xaml(.cs)         # 三栏创作台壳（视图切换、抽屉、菜单栏）
├── Themes/WenshuTheme.xaml    # 主题字典（浅色 / 深色）
├── Models/NovelModels.cs      # Book/Volume/Chapter/Track/Scene/Character/... 数据模型
├── ViewModels/
│   ├── MainViewModel.cs       # 主视图模型（章节流、检索、保存、设计弹窗）
│   └── VolumeNode.cs          # 项目树节点
├── Views/
│   ├── LaunchPage.xaml(.cs)   # 启动台（最近项目 / 样例 / 新建）
│   ├── TrackPage.xaml(.cs)    # 轨道设计（画布、对话链、配音试听、语音导出）
│   ├── OutlinePage.xaml(.cs)  # 大纲
│   ├── TimelinePage.xaml(.cs) # 时间线（按分卷分组）
│   ├── SearchPage.xaml(.cs)   # 全文检索
│   ├── RelationsPage.xaml(.cs)# 人物关系图
│   ├── PoolPage.xaml(.cs)     # 人物池
│   ├── DesignDrawer.xaml(.cs) # 人物 / 事件 / 场景设计抽屉
│   └── RelationWindow.xaml(.cs)# 关系编辑浮窗
├── Services/
│   ├── ProjectService.cs      # 项目文件打开 / 保存（JSON）
│   ├── PreferencesService.cs  # 本地偏好库
│   ├── TrackLayoutService.cs  # 轨道布局 / 对话链排序 / 台词时长折算
│   ├── TtsService.cs          # Edge TTS 逐段合成与播放
│   ├── VoiceCatalog.cs        # 音色目录与分配（旁白 + 角色音色池）
│   ├── BgmService.cs          # BGM 合成与循环播放
│   ├── AudioExportService.cs  # 语音导出（配音 + BGM 混音 → WAV）
│   ├── AvatarCatalog.cs       # 内置头像目录
│   ├── UiShell.cs             # 抽屉 / 浮窗 / 关系图 opener 委托
│   ├── ContextMenuService.cs  # 通用右键菜单构建
│   ├── ExportService.cs       # 整本 TXT 导出
│   ├── SampleData.cs          # 样例工程
│   ├── RtfText.cs             # RTF ⇄ 纯文本 / 字数统计
│   └── Converters.cs          # 值转换器
└── tools/
    └── txt_to_mojiang.py      # TXT 书稿 → 工程文件转换脚本
```

## 许可

仅用于个人学习与创作。
