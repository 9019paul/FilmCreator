using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services.Preview;

public enum PreviewState
{
    /// <summary>선택한 항목 없음.</summary>
    Empty,

    /// <summary>영상 파일을 여는 중.</summary>
    Loading,

    /// <summary>사진(정지 화면) 표시 중.</summary>
    Image,

    /// <summary>영상이 열려 있고 멈춰 있음.</summary>
    Ready,

    /// <summary>영상 재생 중.</summary>
    Playing,

    /// <summary>파일이 없거나 열 수 없음. 앱은 계속 동작한다.</summary>
    Error,
}

/// <summary>
/// 스토리보드에서 선택한 Clip 하나를 미리 보기로 재생하는 규칙.
/// <list type="bullet">
///   <item>Clip이 가리키는 MediaItem 파일을 열고, Clip의 InTime~OutTime 구간만 재생한다.</item>
///   <item>화면에 보이는 시간·seek 위치는 모두 clip 시간(0~길이)이고, 실제 장치에는 원본 시간으로 바꿔 전달한다.</item>
///   <item>Speed는 재생 장치의 속도 배율로 넘긴다.</item>
///   <item>구간 끝 감지는 <see cref="Tick"/>을 주기적으로(UI 타이머) 불러 확인한다.</item>
/// </list>
/// 프로젝트 전체를 이어서 재생하는 타임라인 재생은 아직 아니다(선택한 clip 단위 미리 보기).
/// </summary>
public sealed class ClipPreviewController
{
    /// <summary>끝으로 간주하는 여유(초). 장치가 보고하는 위치가 정확히 끝값이 되지 않는 경우를 위해.</summary>
    public const double EndTolerance = 0.02;

    /// <summary>
    /// 실제 재생 위치가 기대 위치와 이만큼(초) 넘게 어긋나면 다시 맞춘다.
    /// 영상을 빠르게 바꿔 선택할 때 열기 직후의 seek가 재생 장치에서 무시되는 경우를 실제 화면 검증에서 확인했다.
    /// </summary>
    public const double PositionDriftTolerance = 0.25;

    private readonly IMediaPlaybackEngine _engine;
    private readonly Func<string, bool> _fileExists;
    private bool _playWhenOpened;
    private double _pendingClipTime;

    public ClipPreviewController(IMediaPlaybackEngine engine, Func<string, bool>? fileExists = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _fileExists = fileExists ?? File.Exists;
        _engine.MediaOpened += OnMediaOpened;
        _engine.MediaFailed += OnMediaFailed;
        _engine.MediaEnded += OnMediaEnded;
    }

    /// <summary>상태·시간 등 화면에 보일 값이 바뀌었음.</summary>
    public event EventHandler? Changed;

    public PreviewState State { get; private set; } = PreviewState.Empty;

    public string? ErrorMessage { get; private set; }

    public Clip? Clip { get; private set; }

    public MediaItem? MediaItem { get; private set; }

    /// <summary>영상일 때만 값이 있다.</summary>
    public ClipPlaybackRange? Range { get; private set; }

    /// <summary>clip 기준 현재 위치(초).</summary>
    public double CurrentTime { get; private set; }

    /// <summary>clip 기준 전체 길이(초). 사진은 표시 길이.</summary>
    public double Duration => State == PreviewState.Image
        ? Clip?.Duration ?? 0
        : Range?.Duration ?? 0;

    public double CurrentSourceTime => Range?.ToSource(CurrentTime) ?? 0;

    public bool IsPlaying => State == PreviewState.Playing;

    public bool CanControlPlayback => State is PreviewState.Ready or PreviewState.Playing;

    public double FrameRate => MediaItem?.FrameRate ?? 0;

    public bool CanStepFrame => CanControlPlayback && FrameRate > 0;

    public bool HasAudio => CanControlPlayback && SafeHasAudio();

    /// <summary>Clip을 미리 보기에 올린다. null이면 비운다. <paramref name="clipTime"/>은 시작 위치.</summary>
    public void Load(Clip? clip, MediaItem? media, double clipTime = 0)
    {
        SafeEngine(() => _engine.Close());
        _playWhenOpened = false;
        _pendingClipTime = Math.Max(0, clipTime);
        Clip = clip;
        MediaItem = media;
        Range = null;
        ErrorMessage = null;
        CurrentTime = 0;

        if (clip is null || media is null)
        {
            SetState(PreviewState.Empty);
            return;
        }

        if (!SafeExists(media.FilePath))
        {
            Fail("원본 파일을 찾을 수 없습니다.");
            return;
        }

        switch (media.MediaType)
        {
            case MediaType.Image:
                SetState(PreviewState.Image);
                return;
            case MediaType.Video:
                break;
            default:
                Fail("미리 볼 수 없는 형식입니다.");
                return;
        }

        Range = ClipPlaybackRange.ForVideo(clip, media);
        SetState(PreviewState.Loading);
        try
        {
            _engine.Open(media.FilePath);
        }
        catch (Exception ex)
        {
            Fail($"영상을 열 수 없습니다. ({ex.Message})");
        }
    }

    public void Unload() => Load(null, null);

    /// <summary>미리 보기 밖에서 발견한 문제(예: 사진 파일을 읽을 수 없음)를 오류 상태로 표시한다.</summary>
    public void ReportError(string message) => Fail(message);

    public void Play()
    {
        if (State == PreviewState.Loading)
        {
            _playWhenOpened = true;
            return;
        }
        if (State != PreviewState.Ready || Range is null)
            return;

        if (CurrentTime >= Duration - EndTolerance)
            SeekCore(0);

        // 장치 위치가 clip 구간과 어긋나 있으면(seek 유실) 먼저 맞춘다.
        double expected = Range.ToSource(CurrentTime);
        if (Math.Abs(SafePosition() - expected) > PositionDriftTolerance)
            SafeEngine(() => _engine.Seek(expected));

        if (!SafeEngine(() => _engine.Play()))
            return;
        SetState(PreviewState.Playing);
    }

    public void Pause()
    {
        if (State == PreviewState.Loading)
        {
            _playWhenOpened = false;
            return;
        }
        if (State != PreviewState.Playing || Range is null)
            return;

        SafeEngine(() => _engine.Pause());
        CurrentTime = Range.ToClip(SafePosition());
        SetState(PreviewState.Ready);
    }

    public void TogglePlayPause()
    {
        if (IsPlaying || (State == PreviewState.Loading && _playWhenOpened))
            Pause();
        else
            Play();
    }

    /// <summary>멈추고 clip의 처음으로 돌아간다.</summary>
    public void GoToStart()
    {
        Pause();
        Seek(0);
    }

    /// <summary>clip 기준 <paramref name="clipTime"/> 위치로 이동한다(재생 중이면 그 위치에서 계속 재생).</summary>
    public void Seek(double clipTime)
    {
        if (!double.IsFinite(clipTime))
            return;
        if (State == PreviewState.Loading)
        {
            _pendingClipTime = Math.Max(0, clipTime);
            return;
        }
        if (!CanControlPlayback)
            return;

        SeekCore(clipTime);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 프레임 단위로 이동한다(+1 다음, −1 이전). 프레임 속도를 모르면 아무것도 하지 않는다.
    /// 원본 시간을 프레임 경계로 맞춘 뒤 1/fps초씩 이동한다. 재생 중이면 먼저 멈춘다.
    /// </summary>
    public void StepFrame(int frames)
    {
        if (!CanStepFrame || Range is null || frames == 0)
            return;
        if (IsPlaying)
            Pause();

        double frame = FrameTime.FrameDuration(FrameRate);
        double lastFrameStart = Math.Max(Range.SourceStart, FrameTime.Snap(Range.SourceEnd - frame, FrameRate));
        double target = FrameTime.Snap(CurrentSourceTime, FrameRate) + frames * frame;
        target = Math.Clamp(target, Range.SourceStart, lastFrameStart);

        CurrentTime = Range.ToClip(target);
        SafeEngine(() => _engine.Seek(target));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>재생 중일 때 UI 타이머에서 주기적으로 호출한다. 위치를 갱신하고 구간 끝에서 멈춘다.</summary>
    public void Tick()
    {
        if (State != PreviewState.Playing || Range is null)
            return;

        double source = SafePosition();
        if (source < Range.SourceStart - PositionDriftTolerance)
        {
            // clip 구간 앞을 재생 중 — seek가 유실된 경우. 현재 clip 위치로 되돌린다.
            double expected = Range.ToSource(CurrentTime);
            SafeEngine(() => _engine.Seek(expected));
            return;
        }

        if (source >= Range.SourceEnd - EndTolerance)
        {
            StopAtEnd();
            return;
        }

        CurrentTime = Range.ToClip(source);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnMediaOpened(object? sender, EventArgs e)
    {
        if (State != PreviewState.Loading || Clip is null || MediaItem is null)
            return;

        ClipPlaybackRange range = ClipPlaybackRange.ForVideo(Clip, MediaItem, SafeNaturalDuration());
        Range = range;
        if (range.Duration <= 0)
        {
            Fail("재생할 구간이 없습니다.");
            return;
        }

        if (!SafeEngine(() => _engine.SpeedRatio = range.Speed)
            || !SafeEngine(() => _engine.Pause()))
            return;
        SeekCore(_pendingClipTime);
        if (State == PreviewState.Error)
            return;
        SetState(PreviewState.Ready);

        if (_playWhenOpened)
        {
            _playWhenOpened = false;
            Play();
        }
    }

    private void OnMediaFailed(object? sender, string reason)
    {
        if (State is PreviewState.Loading or PreviewState.Ready or PreviewState.Playing)
            Fail($"영상을 열 수 없습니다. ({reason})");
    }

    private void OnMediaEnded(object? sender, EventArgs e)
    {
        if (State == PreviewState.Playing)
            StopAtEnd();
    }

    private void StopAtEnd()
    {
        SafeEngine(() => _engine.Pause());
        CurrentTime = Duration;
        SetState(PreviewState.Ready);
    }

    private void SeekCore(double clipTime)
    {
        if (Range is null)
            return;
        CurrentTime = Math.Clamp(clipTime, 0, Range.Duration);
        double source = Range.ToSource(CurrentTime);
        SafeEngine(() => _engine.Seek(source));
    }

    private void Fail(string message)
    {
        try
        {
            _engine.Close();
        }
        catch (Exception)
        {
            // 이미 실패 처리 중이므로 닫기 오류는 무시한다.
        }

        _playWhenOpened = false;
        ErrorMessage = message;
        CurrentTime = 0;
        Range = null;
        SetState(PreviewState.Error);
    }

    private void SetState(PreviewState state)
    {
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // 재생 장치의 예외가 앱 전체를 멈추지 않도록 한곳에서 막는다.
    private bool SafeEngine(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex) when (State != PreviewState.Error)
        {
            Fail($"재생 장치 오류: {ex.Message}");
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private double SafePosition()
    {
        try
        {
            return _engine.Position;
        }
        catch (Exception)
        {
            return Range?.ToSource(CurrentTime) ?? 0;
        }
    }

    private double? SafeNaturalDuration()
    {
        try
        {
            return _engine.NaturalDuration;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool SafeHasAudio()
    {
        try
        {
            return _engine.HasAudio;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool SafeExists(string path)
    {
        try
        {
            return _fileExists(path);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
