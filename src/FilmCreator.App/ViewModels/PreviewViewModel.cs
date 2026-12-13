using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FilmCreator.App.Services;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Preview;

namespace FilmCreator.App.ViewModels;

/// <summary>
/// 미리 보기 영역(영상 화면, 재생 버튼, seek 막대, 시간 표시)의 화면 상태.
/// 실제 재생 규칙은 Core의 <see cref="ClipPreviewController"/>가 맡고,
/// 여기서는 타이머로 위치를 갱신하고 버튼·막대를 그 규칙에 연결한다.
/// </summary>
public sealed class PreviewViewModel : ObservableObject
{
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(40);

    private readonly WpfMediaPlaybackEngine _engine;
    private readonly ClipPreviewController _controller;
    private readonly DispatcherTimer _timer;

    private PreviewState _lastState = PreviewState.Empty;
    private string? _lastError;
    private LoadKey? _loadedKey;
    private int _imageLoadVersion;
    private ImageSource? _stillImage;
    private double _position;
    private bool _syncingPosition;
    private bool _isScrubbing;
    private bool _resumeAfterScrub;

    public PreviewViewModel(WpfMediaPlaybackEngine engine)
    {
        _engine = engine;
        _controller = new ClipPreviewController(engine);
        _controller.Changed += (_, _) => OnControllerChanged();

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TickInterval };
        _timer.Tick += (_, _) => _controller.Tick();

        PlayPauseCommand = new RelayCommand(_controller.TogglePlayPause,
            () => _controller.CanControlPlayback || _controller.State == PreviewState.Loading);
        GoToStartCommand = new RelayCommand(_controller.GoToStart, () => _controller.CanControlPlayback);
        PreviousFrameCommand = new RelayCommand(() => _controller.StepFrame(-1), () => _controller.CanStepFrame);
        NextFrameCommand = new RelayCommand(() => _controller.StepFrame(+1), () => _controller.CanStepFrame);
    }

    public ICommand PlayPauseCommand { get; }

    public ICommand GoToStartCommand { get; }

    public ICommand PreviousFrameCommand { get; }

    public ICommand NextFrameCommand { get; }

    public PreviewState State => _controller.State;

    /// <summary>영상 화면 컨트롤(재생 장치가 직접 그림).</summary>
    public System.Windows.FrameworkElement VideoElement => _engine.VideoElement;

    /// <summary>사진 clip일 때의 큰 이미지.</summary>
    public ImageSource? StillImage
    {
        get => _stillImage;
        private set => SetProperty(ref _stillImage, value);
    }

    public bool ShowVideo => State is PreviewState.Ready or PreviewState.Playing;

    public bool ShowStill => State == PreviewState.Image;

    /// <summary>영상을 여는 중에는 스토리보드 썸네일을 대신 보여 준다.</summary>
    public bool ShowPlaceholder => State == PreviewState.Loading;

    public bool IsError => State == PreviewState.Error;

    public string? OverlayMessage => State switch
    {
        PreviewState.Empty => "미리 보기",
        PreviewState.Error => _controller.ErrorMessage,
        PreviewState.Image when StillImage is null => "사진을 불러오는 중…",
        _ => null,
    };

    public bool IsPlaying => _controller.IsPlaying;

    public bool HasTransport => _controller.CanControlPlayback || State == PreviewState.Loading;

    /// <summary>재생/일시정지 버튼 아이콘(Segoe MDL2 Assets).</summary>
    public string PlayPauseGlyph => IsPlaying ? "" : "";

    public string PlayPauseToolTip => IsPlaying ? "일시 정지 (Space)" : "재생 (Space)";

    /// <summary>clip 기준 길이(초). seek 막대의 최댓값.</summary>
    public double Duration => _controller.Duration;

    /// <summary>
    /// clip 기준 현재 위치(초). 사용자가 seek 막대를 움직이면 실제 재생 위치를 옮기고,
    /// 재생 중에는 타이머가 실제 재생 위치를 읽어 이 값을 갱신한다.
    /// </summary>
    public double Position
    {
        get => _position;
        set
        {
            if (!SetProperty(ref _position, value))
                return;
            OnPropertyChanged(nameof(TimeText));
            if (!_syncingPosition)
                _controller.Seek(value);
        }
    }

    public string TimeText => $"{TimeFormat.Format(Position)} / {TimeFormat.Format(Duration)}";

    public string RangeText
    {
        get
        {
            ClipPlaybackRange? range = _controller.Range;
            if (range is null || State is PreviewState.Error or PreviewState.Empty)
                return string.Empty;
            string text = $"원본 구간 {TimeFormat.Format(range.SourceStart)} – {TimeFormat.Format(range.SourceEnd)}";
            if (Math.Abs(range.Speed - 1) > 1e-9)
                text += $" · 속도 {range.Speed:0.##}x";
            if (_controller.FrameRate > 0)
                text += $" · {_controller.FrameRate:0.###} fps";
            if (_controller.CanControlPlayback)
                text += _controller.HasAudio ? " · 소리 있음" : " · 소리 없음";
            return text;
        }
    }

    public bool CanControlPlayback => _controller.CanControlPlayback;

    public bool CanStepFrame => _controller.CanStepFrame;

    /// <summary>분할·다듬기용: 원본 기준 현재 위치(초).</summary>
    public double CurrentSourceTime => _controller.CurrentSourceTime;

    /// <summary>분할·다듬기용: 현재 미리 보기 중인 clip.</summary>
    public Clip? CurrentClip => _controller.Clip;

    /// <summary>
    /// Clip을 미리 보기에 올린다. 같은 Clip이고 구간·속도가 그대로면 다시 열지 않는다
    /// (스토리보드 순서만 바뀐 경우 재생을 끊지 않기 위해).
    /// </summary>
    public void Load(Clip? clip, MediaItem? media, double clipTime = 0, bool force = false)
    {
        var key = clip is null || media is null
            ? null
            : new LoadKey(clip, media, clip.InTime, clip.OutTime, clip.Speed, clip.Duration);
        if (!force && Equals(key, _loadedKey))
            return;

        _loadedKey = key;
        _isScrubbing = false;
        _resumeAfterScrub = false;
        StillImage = null;
        int version = ++_imageLoadVersion;

        _controller.Load(clip, media, clipTime);

        // 오류 → 다른 오류처럼 상태 종류가 같아도 문구·정보가 바뀌므로 화면 값을 모두 다시 알린다.
        _lastState = _controller.State;
        RaiseAll();
        CommandManager.InvalidateRequerySuggested();

        if (media is not null && _controller.State == PreviewState.Image)
            _ = LoadStillImageAsync(media.FilePath, version);
    }

    public void Unload() => Load(null, null);

    public void Pause() => _controller.Pause();

    /// <summary>seek 막대 손잡이를 잡았을 때: 재생 중이면 잠시 멈추고, 끄는 동안 화면을 그 위치로 옮긴다.</summary>
    public void BeginScrub()
    {
        if (!_controller.CanControlPlayback)
            return;
        _isScrubbing = true;
        _resumeAfterScrub = _controller.IsPlaying;
        if (_resumeAfterScrub)
            _controller.Pause();
    }

    public void EndScrub()
    {
        if (!_isScrubbing)
            return;
        _isScrubbing = false;
        _controller.Seek(Position);
        if (_resumeAfterScrub)
            _controller.Play();
        _resumeAfterScrub = false;
    }

    private async Task LoadStillImageAsync(string path, int version)
    {
        ImageSource? image = await ThumbnailService.LoadPreviewImageAsync(path);
        if (version != _imageLoadVersion)
            return; // 그 사이 다른 clip이 선택됨
        StillImage = image;
        if (image is null && _controller.State == PreviewState.Image)
        {
            // 확장자는 사진인데 실제로 읽을 수 없는 파일
            _controller.ReportError("사진을 읽을 수 없습니다. 파일이 손상되었거나 지원하지 않는 형식입니다.");
            return;
        }
        RaiseAll();
    }

    private void OnControllerChanged()
    {
        _timer.IsEnabled = _controller.IsPlaying;

        if (!_isScrubbing)
        {
            _syncingPosition = true;
            try
            {
                OnPropertyChanged(nameof(Duration));
                Position = _controller.CurrentTime;
            }
            finally
            {
                _syncingPosition = false;
            }
        }

        if (_controller.State != _lastState || !Equals(_controller.ErrorMessage, _lastError))
        {
            _lastState = _controller.State;
            _lastError = _controller.ErrorMessage;
            RaiseAll();
            CommandManager.InvalidateRequerySuggested();
        }
        else
        {
            OnPropertyChanged(nameof(TimeText));
        }
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(ShowVideo));
        OnPropertyChanged(nameof(ShowStill));
        OnPropertyChanged(nameof(ShowPlaceholder));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(OverlayMessage));
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(HasTransport));
        OnPropertyChanged(nameof(PlayPauseGlyph));
        OnPropertyChanged(nameof(PlayPauseToolTip));
        OnPropertyChanged(nameof(Duration));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(RangeText));
        OnPropertyChanged(nameof(CanControlPlayback));
        OnPropertyChanged(nameof(CanStepFrame));
    }

    private sealed record LoadKey(Clip Clip, MediaItem Media, double InTime, double OutTime, double Speed, double Duration);
}
