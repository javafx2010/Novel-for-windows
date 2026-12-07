using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Novel.Models;
using Novel.Services;
using Novel.ViewModels;
using Windows.UI;

namespace Novel.Views
{
    /// <summary>
    /// 「配音」页签：从轨道设计页底部迁出的本章配音控制台。
    /// 台词音频在后台预制并按真实 PCM 绘制波形，BGM 波形按场景标注铺在同一条章节时间轴上；
    /// 播放使用本页专用的 PreparedVoicePlayer，与顶部轨道朗读（TtsService）完全独立。
    /// </summary>
    public sealed partial class VoicePage : Page
    {
        public MainViewModel ViewModel => App.MainViewModel;

        // 独立配音播放器：与轨道朗读完全隔离
        private readonly PreparedVoicePlayer _voicePlayer = new();
        private double _voiceElapsed;
        // 播放队列对应的轨道片段，用于把进度映射回时间轴位置
        private readonly List<TrackClip> _voicePlayClips = new();

        // 波形图：高密度包络 / 已播放段裁剪 / 播放进度刷新
        private const int WaveBuckets = 420;
        private double[] _bgmWave = Array.Empty<double>();
        private readonly RectangleGeometry _bgmWaveClip = new();
        private readonly RectangleGeometry _dialogueWaveClip = new();
        private double _dialogueWaveDuration = 60;
        private double _bgmWaveDuration = 60;

        /// <summary>一根波形细柱：位置 / 宽度 / 归一化幅度 / 未播与已播画刷。</summary>
        private sealed record WaveBar(double X, double Width, double Amp, Brush Idle, Brush Played);

        private DateTimeOffset _lastVoiceWaveRefresh = DateTimeOffset.MinValue;
        private Guid? _shownChapterId;
        private ContentDialog? _exportDialog;

        public VoicePage()
        {
            InitializeComponent();
            BgmWavePlayed.Clip = _bgmWaveClip;
            DialogueWavePlayed.Clip = _dialogueWaveClip;
            ViewModel.ChapterScenes.CollectionChanged += (_, _) => RefreshBgmWave();
            ChapterVoiceService.Changed += OnChapterVoiceChanged;
            _voicePlayer.StateChanged += OnVoicePlayerStateChanged;
            _voicePlayer.Progress += OnVoicePlayerProgress;
            VoiceVolumeSlider.Value = _voicePlayer.Volume * 100;
            VoiceVolumeText.Text = $"{VoiceVolumeSlider.Value:0}%";
        }

        protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            ViewModel.PropertyChanged += OnExportStateChanged;
            ApplyExportLock();
            RefreshChapter();
        }

        protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            ViewModel.PropertyChanged -= OnExportStateChanged;
            _voicePlayer.Stop(false);   // 离开配音页时收尾，不牵动轨道朗读
            base.OnNavigatedFrom(e);
        }

        /// <summary>切换章节后由 MainPage 调用（页签被缓存时不会重新导航）。</summary>
        public void RefreshChapter()
        {
            var chapterId = ViewModel.CurrentChapter?.Id;
            if (chapterId != _shownChapterId)
            {
                _shownChapterId = chapterId;
                _voicePlayer.Stop(false);   // 章节换了，旧配音不再继续播
                _voicePlayClips.Clear();
            }
            UpdateVoicePlayButton();
            UpdateVoiceState();
            PrepareChapterVoice();
            RefreshBgmWave();
            RefreshDialogueWave();
        }

        // ———— 数据访问 ————

        private ChapterTrack? Track => ViewModel.CurrentChapter is { } chapter
            ? ViewModel.EnsureChapterTrack(chapter)
            : null;

        private double TrackSeconds => Track is { TrackSeconds: > 0 } t ? t.TrackSeconds : 60;

        /// <summary>片段音色：旁白 / 未绑定走旁白音色，角色按人物分配（试听、预制、波形同源）。</summary>
        private string VoiceFor(TrackLane lane, TrackClip clip)
        {
            if (clip.Type == "旁白" || lane.Unbound || lane.CharId == Guid.Empty)
                return VoiceCatalog.NarratorVoice;
            var character = ViewModel.Characters.FirstOrDefault(c => c.Id == lane.CharId);
            return character is null ? VoiceCatalog.NarratorVoice : VoiceCatalog.ResolveVoice(character);
        }

        private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

        private static Color AccentColor
        {
            get
            {
                try { return ((SolidColorBrush)Res("WenshuAccentBrush")).Color; }
                catch { return Color.FromArgb(255, 0, 122, 255); }
            }
        }

        private static Color HexColor(string? hex)
        {
            try
            {
                var value = (hex ?? "").TrimStart('#');
                if (value.Length == 6
                    && byte.TryParse(value[..2], System.Globalization.NumberStyles.HexNumber, null, out var r)
                    && byte.TryParse(value.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g)
                    && byte.TryParse(value.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
                    return Color.FromArgb(255, r, g, b);
            }
            catch { }
            return AccentColor;
        }

        private static string BgmClock(double seconds) =>
            TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"m\:ss");

        // ———— 后台预制 / 独立播放器事件 ————

        /// <summary>按对话链汇总本章台词与音色，交给后台预制服务。</summary>
        private void PrepareChapterVoice()
        {
            if (Track is not { } track) return;
            var plan = TrackLayoutService.OrderDialogues(track)
                .Where(n => !string.IsNullOrWhiteSpace(n.Clip.Text))
                .Select(n => (n.Clip.Text, Voice: VoiceFor(n.Lane, n.Clip)))
                .ToList();
            ChapterVoiceService.Prepare(plan);
            UpdateVoiceState();
        }

        private void UpdateVoiceState() => VoiceStateText.Text = ChapterVoiceService.Status;

        private void OnChapterVoiceChanged()
        {
            // 后台线程触发：一律切回 UI 线程
            if (App.DispatcherQueue is { } dq) dq.TryEnqueue(ApplyChapterVoice);
        }

        private void ApplyChapterVoice()
        {
            UpdateVoiceState();
            if (ChapterVoiceService.IsBuilding
                && DateTimeOffset.UtcNow - _lastVoiceWaveRefresh < TimeSpan.FromMilliseconds(800))
                return;
            _lastVoiceWaveRefresh = DateTimeOffset.UtcNow;
            DrawDialogueWave();
            UpdateDialogueWaveProgress();
        }

        private void OnVoicePlayerStateChanged()
        {
            App.DispatcherQueue?.TryEnqueue(() =>
            {
                UpdateVoicePlayButton();
                UpdateDialogueWaveProgress();
                UpdateBgmWaveProgress();
            });
        }

        private void OnVoicePlayerProgress(double elapsed)
        {
            _voiceElapsed = elapsed;
            App.DispatcherQueue?.TryEnqueue(() =>
            {
                UpdateDialogueWaveProgress();
                UpdateBgmWaveProgress();
            });
        }

        // ———— 播放控制 ————

        private void OnVoicePlayClick(object sender, RoutedEventArgs e)
        {
            if (_voicePlayer.IsActive)
            {
                _voicePlayer.PauseOrResume();
                return;
            }
            PlayVoiceFrom(0);
        }

        private void OnVoiceVolumeChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            VoiceVolumeText.Text = $"{e.NewValue:0}%";
            _voicePlayer.Volume = Math.Clamp(e.NewValue / 100, 0, 1);
        }

        /// <summary>底部播放按钮：只反映本页独立配音播放器的状态。</summary>
        private void UpdateVoicePlayButton()
        {
            VoicePlayBtn.Content = !_voicePlayer.IsActive
                ? "▶ 播放"
                : _voicePlayer.IsPaused ? "▶ 继续" : "⏸ 暂停";
        }

        /// <summary>按对话链顺序收集已预制的音频，并记录每段对应的片段。</summary>
        private (List<string> Files, List<TrackClip> Clips) BuildVoiceQueue()
        {
            var files = new List<string>();
            var clips = new List<TrackClip>();
            if (Track is not { } track) return (files, clips);
            foreach (var node in TrackLayoutService.OrderDialogues(track))
            {
                if (string.IsNullOrWhiteSpace(node.Clip.Text)) continue;
                var file = ChapterVoiceService.CachedFile(node.Clip.Text, VoiceFor(node.Lane, node.Clip));
                if (file is null) continue;
                files.Add(file);
                clips.Add(node.Clip);
            }
            return (files, clips);
        }

        /// <summary>从时间轴 t 起播：找到覆盖该时间点的台词段，从该段开始播放队列。</summary>
        private void PlayVoiceFrom(double t)
        {
            var (files, clips) = BuildVoiceQueue();
            if (files.Count == 0)
            {
                ViewModel.TtsStatus = ChapterVoiceService.IsBuilding
                    ? "配音仍在后台生成，生成完成后即可播放"
                    : "本章暂无已生成的配音";
                return;
            }
            _voicePlayClips.Clear();
            _voicePlayClips.AddRange(clips);
            var start = 0;
            for (var i = 0; i < clips.Count; i++)
            {
                if (clips[i].Start + clips[i].Dur > t) { start = i; break; }
                start = i;
            }
            _voiceElapsed = 0;
            _voicePlayer.Play(files, start);
        }

        /// <summary>配音进度映射到时间轴位置：按当前段在轨道上的区间推进。</summary>
        private double VoiceTimelineTime()
        {
            if (!_voicePlayer.IsActive || _voicePlayClips.Count == 0) return 0;
            var i = Math.Clamp(_voicePlayer.CurrentIndex, 0, _voicePlayClips.Count - 1);
            var clip = _voicePlayClips[i];
            return Math.Clamp(clip.Start + _voicePlayer.CurrentRatio * clip.Dur, 0, TrackSeconds);
        }

        // ———— BGM 波形图：按场景时间铺在章节时间轴上 ————

        private void RefreshBgmWave()
        {
            var duration = TrackSeconds;
            _bgmWaveDuration = duration;
            var wave = new double[WaveBuckets];
            var track = Track;

            void Fill(Scene scene, BgmTrack bgm, double from, double to, double startSeconds)
            {
                var env = BgmService.RenderWaveform(bgm, 256);
                var loop = BgmService.LoopSeconds(bgm);
                if (env.Length == 0 || loop <= 0 || to <= from) return;
                var gain = 0.35 + 0.65 * Math.Clamp(scene.BgmVolume, 0, 1);
                for (var i = 0; i < wave.Length; i++)
                {
                    var t = (double)i / wave.Length;
                    if (t < from || t >= to) continue;
                    var phase = (t * duration - startSeconds) / loop;
                    phase -= Math.Floor(phase);
                    var idx = Math.Min(env.Length - 1, (int)(phase * env.Length));
                    wave[i] = Math.Max(wave[i], env[idx] * gain);
                }
            }

            var marks = track?.Scenes
                .Where(m => ViewModel.Scenes.Any(s => s.Id == m.RefId))
                .ToList() ?? new List<TrackMark>();
            var any = false;
            foreach (var mark in marks)
            {
                var scene = ViewModel.Scenes.FirstOrDefault(s => s.Id == mark.RefId);
                var bgm = BgmCatalog.Find(scene?.BgmId);
                if (scene is null || bgm is null) continue;
                Fill(scene, bgm,
                    Math.Clamp(mark.Start / duration, 0, 1),
                    Math.Clamp((mark.Start + mark.Dur) / duration, 0, 1),
                    mark.Start);
                any = true;
            }
            if (marks.Count == 0)
            {
                var scene = ViewModel.ChapterScenes.FirstOrDefault(s => BgmCatalog.Find(s.BgmId) is not null);
                if (scene is not null && BgmCatalog.Find(scene.BgmId) is { } bgm)
                {
                    Fill(scene, bgm, 0, 1, 0);
                    any = true;
                }
            }

            _bgmWave = wave;
            BgmWaveHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            DrawBgmWave();
            UpdateBgmWaveProgress();
        }

        private void DrawBgmWave()
        {
            var w = BgmWaveCanvas.ActualWidth;
            var h = BgmWaveCanvas.ActualHeight;
            if (w <= 0 || h <= 0 || _bgmWave.Length == 0)
            {
                BgmWaveCanvas.Children.Clear();
                BgmWavePlayed.Children.Clear();
                return;
            }
            var slot = w / _bgmWave.Length;
            var barW = Math.Clamp(slot * 0.66, 1.0, 2.6);
            var idle = FadeBrush(((SolidColorBrush)Res("WenshuStrokeStrongBrush")).Color, 0.9);
            var on = FadeBrush(AccentColor, 1.0);
            var bars = new List<WaveBar>(_bgmWave.Length);
            for (var i = 0; i < _bgmWave.Length; i++)
                bars.Add(new WaveBar(i * slot + (slot - barW) / 2, barW, _bgmWave[i], idle, on));
            DrawWaveBars(BgmWaveCanvas, BgmWavePlayed, bars, h);
        }

        // ———— 人物对话波形 ————

        private void RefreshDialogueWave()
        {
            DrawDialogueWave();
            UpdateDialogueWaveProgress();
        }

        private void DrawDialogueWave()
        {
            DialogueWaveCanvas.Children.Clear();
            DialogueWavePlayed.Children.Clear();
            DialogueWaveBands.Children.Clear();
            var w = DialogueWaveCanvas.ActualWidth;
            var h = DialogueWaveCanvas.ActualHeight;
            var duration = TrackSeconds;
            _dialogueWaveDuration = duration;
            if (w <= 0 || h <= 0 || duration <= 0 || Track is not { } track) return;

            var idleCache = new Dictionary<(Color Color, bool Ready), Brush>();
            var onCache = new Dictionary<Color, Brush>();
            var bars = new List<WaveBar>();
            foreach (var node in TrackLayoutService.OrderDialogues(track))
            {
                var clip = node.Clip;
                if (string.IsNullOrWhiteSpace(clip.Text)) continue;
                var lane = node.Lane;
                var color = HexColor(!lane.Unbound && lane.Color.Length > 0 ? lane.Color : "#8A94A6");
                var voice = VoiceFor(lane, clip);
                var ready = ChapterVoiceService.IsReady(clip.Text, voice);
                if (!idleCache.TryGetValue((color, ready), out var idle))
                {
                    idle = FadeBrush(color, ready ? 0.6 : 0.22);
                    idleCache[(color, ready)] = idle;
                }
                if (!onCache.TryGetValue(color, out var on))
                {
                    on = FadeBrush(color, 1.0);
                    onCache[color] = on;
                }

                var x0 = clip.Start / duration * w;
                var x1 = Math.Min(w, (clip.Start + clip.Dur) / duration * w);
                var span = x1 - x0;
                if (span < 2) continue;
                var env = ChapterVoiceService.Envelope(clip.Text, voice, Math.Clamp((int)(span / 2.2), 6, 80));
                var slot = span / env.Length;
                var barW = Math.Clamp(slot * 0.62, 1.0, 2.4);
                for (var i = 0; i < env.Length; i++)
                    bars.Add(new WaveBar(x0 + i * slot + (slot - barW) / 2, barW, env[i], idle, on));

                var band = new Rectangle
                {
                    Width = Math.Max(2, span - 2),
                    Height = 2.5,
                    RadiusX = 1,
                    RadiusY = 1,
                    Fill = new SolidColorBrush(Color.FromArgb(130, color.R, color.G, color.B)),
                };
                Canvas.SetLeft(band, x0 + 1);
                Canvas.SetTop(band, 3);
                DialogueWaveBands.Children.Add(band);
            }
            DrawWaveBars(DialogueWaveCanvas, DialogueWavePlayed, bars, h);
            DialogueWaveHint.Visibility = bars.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ———— 进度高亮 / 播放头 ————

        private void UpdateDialogueWaveProgress()
        {
            var w = DialogueWaveCanvas.ActualWidth;
            var h = DialogueWaveCanvas.ActualHeight;
            var duration = _dialogueWaveDuration;
            var playing = _voicePlayer.IsActive;
            var t = VoiceTimelineTime();
            var ratio = duration > 0 ? Math.Clamp(t / duration, 0, 1) : 0;
            var x = ratio * w;
            _dialogueWaveClip.Rect = new Windows.Foundation.Rect(0, 0, x, h);
            DialogueWaveHead.Height = h;
            Canvas.SetLeft(DialogueWaveHead, x);
            DialogueWaveHead.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
            var state = playing ? (_voicePlayer.IsPaused ? "暂停" : "配音播放中") : "未播放";
            DialogueTimeText.Text = $"{state} · {BgmClock(t)} / {BgmClock(duration)}";
        }

        private void UpdateBgmWaveProgress()
        {
            var w = BgmWaveCanvas.ActualWidth;
            var h = BgmWaveCanvas.ActualHeight;
            var duration = _bgmWaveDuration;
            var playing = _voicePlayer.IsActive;
            var t = VoiceTimelineTime();
            var ratio = duration > 0 ? Math.Clamp(t / duration, 0, 1) : 0;
            var x = ratio * w;
            _bgmWaveClip.Rect = new Windows.Foundation.Rect(0, 0, x, h);
            BgmWaveHead.Height = h;
            Canvas.SetLeft(BgmWaveHead, x);
            BgmWaveHead.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
            BgmTimeText.Text = $"{BgmClock(t)} / {BgmClock(duration)}";
        }

        private void OnDialogueWaveSizeChanged(object sender, SizeChangedEventArgs e) => RefreshDialogueWave();

        private void OnBgmWaveSizeChanged(object sender, SizeChangedEventArgs e)
        {
            DrawBgmWave();
            UpdateBgmWaveProgress();
        }

        /// <summary>点击波形：本页独立播放器从该时间点起播（不影响轨道朗读与红线）。</summary>
        private void OnDialogueWaveTapped(object sender, TappedRoutedEventArgs e)
        {
            var w = DialogueWaveCanvas.ActualWidth;
            if (w <= 0) return;
            var ratio = Math.Clamp(e.GetPosition(DialogueWaveCanvas).X / w, 0, 1);
            PlayVoiceFrom(ratio * TrackSeconds);
        }

        private void OnBgmWaveTapped(object sender, TappedRoutedEventArgs e)
        {
            var w = BgmWaveCanvas.ActualWidth;
            if (w <= 0) return;
            var ratio = Math.Clamp(e.GetPosition(BgmWaveCanvas).X / w, 0, 1);
            PlayVoiceFrom(ratio * TrackSeconds);
        }

        // ———— 波形绘制工具 ————

        private static void DrawWaveBars(Canvas idle, Canvas played, IReadOnlyList<WaveBar> bars, double height)
        {
            idle.Children.Clear();
            played.Children.Clear();
            if (height <= 0 || bars.Count == 0) return;
            DrawWaveLayer(idle, bars, b => b.Idle, height);
            DrawWaveLayer(played, bars, b => b.Played, height);
        }

        private static void DrawWaveLayer(Canvas canvas, IReadOnlyList<WaveBar> bars, Func<WaveBar, Brush> pick, double height)
        {
            var mid = height / 2;
            foreach (var group in bars.GroupBy(pick))
            {
                var geometry = new PathGeometry { FillRule = FillRule.Nonzero };
                foreach (var bar in group)
                {
                    var amp = Math.Max(0.8, bar.Amp * height * 0.44);
                    AddBarFigure(geometry, bar.X, bar.Width, amp, mid);
                }
                canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = geometry, Fill = group.Key });
            }
        }

        private static void AddBarFigure(PathGeometry geometry, double x, double width, double amp, double mid)
        {
            var figure = new PathFigure
            {
                StartPoint = new Windows.Foundation.Point(x, mid - amp),
                IsClosed = true,
            };
            figure.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(x + width, mid - amp) });
            figure.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(x + width, mid + amp) });
            figure.Segments.Add(new LineSegment { Point = new Windows.Foundation.Point(x, mid + amp) });
            geometry.Figures.Add(figure);
        }

        private static Brush FadeBrush(Color core, double opacity)
        {
            var alpha = (byte)Math.Clamp(opacity * 255, 0, 255);
            var brush = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(0, 1),
            };
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, core.R, core.G, core.B), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(alpha, core.R, core.G, core.B), Offset = 0.5 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, core.R, core.G, core.B), Offset = 1 });
            return brush;
        }

        // ———— 语音导出：合并按钮 / 进度框 / 本章编辑锁 ————

        private void OnExportStateChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainViewModel.IsChapterExportLocked)) ApplyExportLock();
        }

        private async void OnAudioExportBtnClick(object sender, RoutedEventArgs e)
        {
            if ((ViewModel.IsAudioExporting || ViewModel.HasAudioExportResult) && ViewModel.IsChapterInAudioExport)
            {
                await ShowAudioExportDialogAsync();
                return;
            }
            if (Services.UiShell.Main is { } main) _ = main.ExportChapterAudioAsync();
        }

        private async Task ShowAudioExportDialogAsync()
        {
            if (_exportDialog is not null) return;

            Binding Bind(string path) => new()
            {
                Source = ViewModel,
                Path = new PropertyPath(path),
                Mode = BindingMode.OneWay,
            };

            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            status.SetBinding(TextBlock.TextProperty, Bind(nameof(MainViewModel.AudioExportStatus)));

            var bar = new ProgressBar { Minimum = 0 };
            bar.SetBinding(ProgressBar.IsIndeterminateProperty, Bind(nameof(MainViewModel.AudioExportIndeterminate)));
            bar.SetBinding(ProgressBar.MaximumProperty, Bind(nameof(MainViewModel.AudioExportTotal)));
            bar.SetBinding(ProgressBar.ValueProperty, Bind(nameof(MainViewModel.AudioExportDone)));

            var actionButton = new Button { HorizontalAlignment = HorizontalAlignment.Center };
            actionButton.SetBinding(ContentControl.ContentProperty, Bind(nameof(MainViewModel.AudioExportActionText)));

            var dialog = new ContentDialog
            {
                Title = "语音导出进度",
                CloseButtonText = "关闭",
                XamlRoot = App.Window.Content.XamlRoot,
                Content = new StackPanel
                {
                    Width = 400,
                    Spacing = 12,
                    Children = { status, bar, actionButton },
                },
            };
            actionButton.Click += (_, _) =>
            {
                if (ViewModel.IsAudioExporting)
                {
                    ViewModel.CancelAudioExport();
                    return;
                }
                dialog.Hide();
                if (Services.UiShell.Main is { } main) _ = main.ExportChapterAudioAsync();
            };
            dialog.Closed += (_, _) => _exportDialog = null;
            _exportDialog = dialog;
            await dialog.ShowAsync();
        }

        private void ApplyExportLock() => VoicePlayBtn.IsEnabled = !ViewModel.IsChapterExportLocked;
    }
}
