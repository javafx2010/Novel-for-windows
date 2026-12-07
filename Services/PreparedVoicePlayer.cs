using Windows.Media.Core;
using Windows.Media.Playback;

namespace Novel.Services;

/// <summary>
/// 「本章配音」独立播放器：只按队列播放后台已预制好的 MP3。
/// 与轨道朗读（TtsService）完全隔离——不共享播放状态、不驱动轨道播放头、
/// 不触发对话链流光；暂停 / 继续 / 停止只作用于本播放器。
/// </summary>
public sealed class PreparedVoicePlayer
{
    private readonly MediaPlayer _player = new()
    {
        AudioCategory = MediaPlayerAudioCategory.Speech,
    };
    private readonly Timer _timer;
    private readonly List<string> _queue = new();
    private int _index;
    private double _finishedSeconds;
    private double _currentDuration;
    private double _volume = 1.0;
    private bool _active;
    private bool _paused;

    /// <summary>播放 / 暂停 / 继续 / 停止（可能在后台线程触发，订阅方需自行切回 UI 线程）。</summary>
    public event Action? StateChanged;

    /// <summary>播放进度（已播累计秒，后台线程触发）。</summary>
    public event Action<double>? Progress;

    public bool IsActive => _active;
    public bool IsPaused => _paused;

    /// <summary>当前播放到队列中的第几段（0 起）。</summary>
    public int CurrentIndex { get; private set; }

    /// <summary>当前段内的播放比例（0–1）。</summary>
    public double CurrentRatio { get; private set; }

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 1);
            _player.Volume = _volume;
        }
    }

    public PreparedVoicePlayer()
    {
        _player.Volume = _volume;
        _player.MediaEnded += OnMediaEnded;
        _player.MediaFailed += OnMediaFailed;
        _timer = new Timer(Tick, null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>
    /// 播放已预制的配音文件队列；startIndex 指定从队列的第几段起播（点击波形定位时用），
    /// 已就绪的文件不会被重新合成或复制。
    /// </summary>
    public void Play(IReadOnlyList<string> files, int startIndex = 0)
    {
        Stop(false);
        _queue.Clear();
        _queue.AddRange(files);
        if (_queue.Count == 0) return;
        _index = Math.Clamp(startIndex, 0, _queue.Count - 1);
        _finishedSeconds = 0;
        _active = true;
        _paused = false;
        CurrentIndex = _index;
        CurrentRatio = 0;
        StartCurrent();
        _timer.Change(80, 80);
        StateChanged?.Invoke();
    }

    /// <summary>暂停 / 继续。</summary>
    public void PauseOrResume()
    {
        if (!_active) return;
        _paused = !_paused;
        if (_paused) _player.Pause(); else _player.Play();
        StateChanged?.Invoke();
    }

    /// <summary>停止播放（不影响轨道朗读）。</summary>
    public void Stop(bool notify = true)
    {
        _active = false;
        _paused = false;
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        _player.Pause();
        _player.Source = null;
        _queue.Clear();
        _index = 0;
        _finishedSeconds = 0;
        _currentDuration = 0;
        CurrentIndex = 0;
        CurrentRatio = 0;
        if (notify) StateChanged?.Invoke();
    }

    private void StartCurrent()
    {
        if (!_active || _index >= _queue.Count) return;
        _currentDuration = 0;
        _player.Source = MediaSource.CreateFromUri(new Uri(_queue[_index]));
        _player.Play();
    }

    private void OnMediaEnded(MediaPlayer sender, object args)
    {
        if (!_active) return;
        var duration = _currentDuration;
        if (duration <= 0.05)
        {
            try { duration = _player.PlaybackSession.NaturalDuration.TotalSeconds; } catch { }
        }
        _finishedSeconds += Math.Max(0, duration);
        _index++;
        if (_index >= _queue.Count)
        {
            Stop();
            return;
        }
        StartCurrent();
    }

    private void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        if (_active) Stop();
    }

    private void Tick(object? state)
    {
        if (!_active || _paused) return;
        try
        {
            var session = _player.PlaybackSession;
            var duration = session.NaturalDuration.TotalSeconds;
            if (duration > 0.05) _currentDuration = duration;
            var position = Math.Min(Math.Max(0, session.Position.TotalSeconds), _currentDuration);
            CurrentIndex = _index;
            CurrentRatio = _currentDuration > 0.05
                ? Math.Clamp(position / _currentDuration, 0, 1)
                : 0;
            Progress?.Invoke(_finishedSeconds + position);
        }
        catch { }
    }
}
