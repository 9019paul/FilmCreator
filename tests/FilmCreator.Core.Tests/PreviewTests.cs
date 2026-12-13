using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Preview;

namespace FilmCreator.Core.Tests;

/// <summary>실제 영상을 열지 않고, 호출 기록과 위치만 흉내 내는 재생 장치.</summary>
internal sealed class FakePlaybackEngine : IMediaPlaybackEngine
{
    public event EventHandler? MediaOpened;

    public event EventHandler<string>? MediaFailed;

    public event EventHandler? MediaEnded;

    public List<string> Calls { get; } = new();

    public string? OpenedPath { get; private set; }

    public bool Playing { get; private set; }

    public double? NaturalDuration { get; set; }

    public double Position { get; set; }

    public bool HasAudio { get; set; } = true;

    public double SpeedRatio { get; set; } = 1;

    public bool ThrowOnPlay { get; set; }

    public void Open(string filePath)
    {
        Calls.Add("Open");
        OpenedPath = filePath;
        Position = 0;
    }

    public void Close()
    {
        Calls.Add("Close");
        OpenedPath = null;
        Playing = false;
    }

    public void Play()
    {
        if (ThrowOnPlay)
            throw new InvalidOperationException("장치 오류(테스트)");
        Calls.Add("Play");
        Playing = true;
    }

    public void Pause()
    {
        Calls.Add("Pause");
        Playing = false;
    }

    public void Seek(double sourceSeconds)
    {
        Calls.Add($"Seek {sourceSeconds:0.###}");
        Position = sourceSeconds;
    }

    public void RaiseOpened(double naturalDuration)
    {
        NaturalDuration = naturalDuration;
        MediaOpened?.Invoke(this, EventArgs.Empty);
    }

    public void RaiseFailed(string reason) => MediaFailed?.Invoke(this, reason);

    public void RaiseEnded() => MediaEnded?.Invoke(this, EventArgs.Empty);
}

public class ClipPlaybackRangeTests
{
    private static (Clip clip, MediaItem media) Video(double duration = 10, double inTime = 0, double outTime = 0, double speed = 1)
    {
        var project = new Project();
        MediaItem media = project.AddMediaItem(@"C:\m\v.mp4", MediaType.Video, duration, 640, 360, 30);
        Clip clip = project.AddToMain(media);
        clip.InTime = inTime;
        clip.OutTime = outTime;
        clip.Speed = speed;
        return (clip, media);
    }

    [Fact]
    public void OutTimeZero_MeansWholeSource()
    {
        var (clip, media) = Video();
        ClipPlaybackRange range = ClipPlaybackRange.ForVideo(clip, media);

        Assert.Equal(0, range.SourceStart);
        Assert.Equal(10, range.SourceEnd);
        Assert.Equal(10, range.Duration);
    }

    [Fact]
    public void TrimAndSpeed_MapClipTimeToSourceTime()
    {
        var (clip, media) = Video(inTime: 2, outTime: 8, speed: 2);
        ClipPlaybackRange range = ClipPlaybackRange.ForVideo(clip, media);

        Assert.Equal(3, range.Duration);          // (8-2)/2 [MM-W008]
        Assert.Equal(2, range.ToSource(0));
        Assert.Equal(5, range.ToSource(1.5));
        Assert.Equal(8, range.ToSource(99));      // clamp
        Assert.Equal(1.5, range.ToClip(5));
        Assert.Equal(0, range.ToClip(0));         // clamp
    }

    [Fact]
    public void NaturalDuration_OverridesStoredLength_AndClampsOutTime()
    {
        var (clip, media) = Video(duration: 0);
        Assert.Equal(12, ClipPlaybackRange.ForVideo(clip, media, naturalDuration: 12).SourceEnd);

        clip.OutTime = 20;
        Assert.Equal(12, ClipPlaybackRange.ForVideo(clip, media, naturalDuration: 12).SourceEnd);
    }

    [Theory]
    [InlineData(4.98, 30, 4.966666666666667)]
    [InlineData(5.0, 30, 5.0)]
    [InlineData(1.02, 24, 1.0)]
    [InlineData(1.23, 0, 1.23)]
    public void FrameTime_SnapsToNearestFrame(double seconds, double fps, double expected)
    {
        Assert.Equal(expected, FrameTime.Snap(seconds, fps), 9);
    }
}

public class ClipPreviewControllerTests
{
    private readonly FakePlaybackEngine _engine = new();
    private readonly Project _project = new();

    private ClipPreviewController CreateController(params string[] existingFiles)
    {
        var files = new HashSet<string>(existingFiles, StringComparer.OrdinalIgnoreCase);
        return new ClipPreviewController(_engine, files.Contains);
    }

    private (Clip clip, MediaItem media) AddVideo(string path = @"C:\m\v.mp4", double duration = 10, double fps = 30)
    {
        MediaItem media = _project.AddMediaItem(path, MediaType.Video, duration, 640, 360, fps);
        return (_project.AddToMain(media), media);
    }

    private ClipPreviewController OpenedVideo(out Clip clip, double inTime = 0, double outTime = 0, double speed = 1)
    {
        var (c, media) = AddVideo();
        c.InTime = inTime;
        c.OutTime = outTime;
        c.Speed = speed;
        clip = c;
        ClipPreviewController controller = CreateController(media.FilePath);
        controller.Load(c, media);
        _engine.RaiseOpened(10);
        return controller;
    }

    [Fact]
    public void Load_Image_ShowsStillWithoutOpeningEngine()
    {
        MediaItem photo = _project.AddMediaItem(@"C:\m\p.jpg", MediaType.Image, 0, 100, 100);
        Clip clip = _project.AddToMain(photo);
        ClipPreviewController controller = CreateController(photo.FilePath);

        controller.Load(clip, photo);

        Assert.Equal(PreviewState.Image, controller.State);
        Assert.Equal(7, controller.Duration);
        Assert.DoesNotContain("Open", _engine.Calls);
        controller.Play(); // 사진은 재생 동작 없음(예외 없이 무시)
        Assert.Equal(PreviewState.Image, controller.State);
    }

    [Fact]
    public void Load_MissingFile_ShowsErrorWithoutThrowing()
    {
        var (clip, media) = AddVideo();
        ClipPreviewController controller = CreateController(); // 아무 파일도 없음

        controller.Load(clip, media);
        controller.Play();
        controller.Seek(3);
        controller.StepFrame(1);

        Assert.Equal(PreviewState.Error, controller.State);
        Assert.Contains("찾을 수 없습니다", controller.ErrorMessage);
        Assert.DoesNotContain("Open", _engine.Calls);
    }

    [Fact]
    public void Load_Video_OpensThenShowsFirstFrameOfClipRange()
    {
        ClipPreviewController controller = OpenedVideo(out _, inTime: 2, outTime: 8, speed: 2);

        Assert.Equal(PreviewState.Ready, controller.State);
        Assert.Equal(3, controller.Duration);
        Assert.Equal(2, _engine.SpeedRatio);
        Assert.Equal(2, _engine.Position);   // InTime 위치의 화면
        Assert.False(_engine.Playing);
        Assert.True(controller.HasAudio);
    }

    [Fact]
    public void PlayPauseAndTick_FollowRealEnginePosition()
    {
        ClipPreviewController controller = OpenedVideo(out _, inTime: 2, outTime: 8);

        controller.Play();
        Assert.True(_engine.Playing);
        Assert.Equal(PreviewState.Playing, controller.State);

        _engine.Position = 5.5; // 장치가 실제로 진행한 위치
        controller.Tick();
        Assert.Equal(3.5, controller.CurrentTime, 9);

        _engine.Position = 6.0;
        controller.Pause();
        Assert.False(_engine.Playing);
        Assert.Equal(PreviewState.Ready, controller.State);
        Assert.Equal(4.0, controller.CurrentTime, 9);
    }

    [Fact]
    public void Seek_MovesTheRealEnginePosition_InClipCoordinates()
    {
        ClipPreviewController controller = OpenedVideo(out _, inTime: 2, outTime: 8, speed: 2);

        controller.Seek(1.25);
        Assert.Equal(4.5, _engine.Position, 9);
        Assert.Equal(1.25, controller.CurrentTime, 9);

        controller.Seek(100); // 구간 밖은 끝으로 고정
        Assert.Equal(8, _engine.Position, 9);
        controller.Seek(-5);
        Assert.Equal(2, _engine.Position, 9);
    }

    [Fact]
    public void SeekWhilePlaying_KeepsPlaying()
    {
        ClipPreviewController controller = OpenedVideo(out _);
        controller.Play();

        controller.Seek(6);

        Assert.True(_engine.Playing);
        Assert.Equal(6, _engine.Position);
        Assert.Equal(PreviewState.Playing, controller.State);
    }

    [Fact]
    public void Playback_StopsAtClipOutTime_AndPlayAgainRestartsFromClipStart()
    {
        ClipPreviewController controller = OpenedVideo(out _, inTime: 2, outTime: 8);
        controller.Play();

        _engine.Position = 8.01;
        controller.Tick();

        Assert.Equal(PreviewState.Ready, controller.State);
        Assert.False(_engine.Playing);
        Assert.Equal(6, controller.CurrentTime);

        controller.Play();
        Assert.Equal(2, _engine.Position);
        Assert.True(_engine.Playing);
    }

    [Fact]
    public void MediaEnded_StopsAtEnd()
    {
        ClipPreviewController controller = OpenedVideo(out _);
        controller.Play();

        _engine.RaiseEnded();

        Assert.Equal(PreviewState.Ready, controller.State);
        Assert.Equal(controller.Duration, controller.CurrentTime);
    }

    [Fact]
    public void PlayRequestedWhileLoading_StartsAfterOpen()
    {
        var (clip, media) = AddVideo();
        ClipPreviewController controller = CreateController(media.FilePath);
        controller.Load(clip, media);
        controller.Play();
        Assert.Equal(PreviewState.Loading, controller.State);

        _engine.RaiseOpened(10);

        Assert.Equal(PreviewState.Playing, controller.State);
        Assert.True(_engine.Playing);
    }

    [Fact]
    public void RepeatedPlayPause_IsStable()
    {
        ClipPreviewController controller = OpenedVideo(out _);
        for (int i = 0; i < 50; i++)
        {
            controller.TogglePlayPause();
            _engine.Position = Math.Min(9.9, _engine.Position + 0.1);
            controller.Tick();
        }

        Assert.Equal(PreviewState.Ready, controller.State); // 짝수 번 → 멈춤
        Assert.False(_engine.Playing);
    }

    [Fact]
    public void BrokenFile_ReportedByEngine_BecomesErrorState()
    {
        var (clip, media) = AddVideo();
        ClipPreviewController controller = CreateController(media.FilePath);
        controller.Load(clip, media);

        _engine.RaiseFailed("손상된 파일");
        controller.Play();
        controller.Tick();

        Assert.Equal(PreviewState.Error, controller.State);
        Assert.Contains("손상된 파일", controller.ErrorMessage);
        Assert.False(_engine.Playing);
    }

    [Fact]
    public void EngineException_IsCaught_AndShownAsError()
    {
        ClipPreviewController controller = OpenedVideo(out _);
        _engine.ThrowOnPlay = true;

        controller.Play();

        Assert.Equal(PreviewState.Error, controller.State);
    }

    [Fact]
    public void SwitchingClipWhilePlaying_ClosesPreviousAndLoadsNew()
    {
        var (first, firstMedia) = AddVideo();
        var (second, secondMedia) = AddVideo(@"C:\m\other.mp4", duration: 6, fps: 24);
        ClipPreviewController controller = CreateController(firstMedia.FilePath, secondMedia.FilePath);
        controller.Load(first, firstMedia);
        _engine.RaiseOpened(10);
        controller.Play();

        controller.Load(second, secondMedia);
        Assert.Equal(PreviewState.Loading, controller.State);
        Assert.False(_engine.Playing);
        _engine.RaiseOpened(6);

        Assert.Equal(PreviewState.Ready, controller.State);
        Assert.Equal(secondMedia.FilePath, _engine.OpenedPath);
        Assert.Equal(6, controller.Duration);
        Assert.Equal(24, controller.FrameRate);
        Assert.False(_engine.Playing);

        controller.Load(first, firstMedia);   // 다시 앞 clip으로
        _engine.RaiseOpened(10);
        Assert.Equal(10, controller.Duration);
    }

    [Fact]
    public void StepFrame_MovesOneFrameAndClampsToRange()
    {
        ClipPreviewController controller = OpenedVideo(out _, inTime: 2, outTime: 3);

        controller.StepFrame(+1);
        Assert.Equal(2 + 1.0 / 30, _engine.Position, 9);

        controller.StepFrame(-5);
        Assert.Equal(2, _engine.Position, 9); // 시작 앞으로는 가지 않음

        controller.Seek(controller.Duration);
        controller.StepFrame(+1);
        Assert.Equal(3 - 1.0 / 30, _engine.Position, 9); // 마지막 프레임에서 멈춤
    }

    [Fact]
    public void StepFrame_PausesPlaybackFirst()
    {
        ClipPreviewController controller = OpenedVideo(out _);
        controller.Play();
        _engine.Position = 1.0;

        controller.StepFrame(+1);

        Assert.False(_engine.Playing);
        Assert.Equal(PreviewState.Ready, controller.State);
        Assert.Equal(1.0 + 1.0 / 30, _engine.Position, 9);
    }

    [Fact]
    public void StepFrame_IsDisabledWhenFrameRateUnknown()
    {
        var (clip, media) = AddVideo(fps: 0);
        ClipPreviewController controller = CreateController(media.FilePath);
        controller.Load(clip, media);
        _engine.RaiseOpened(10);

        Assert.False(controller.CanStepFrame);
        controller.StepFrame(1);
        Assert.Equal(0, _engine.Position);
    }

    [Fact]
    public void Play_ResyncsWhenEngineLostTheInitialSeek()
    {
        // 실제 화면 검증에서 발견: 빠른 clip 전환 후 열기 직후 seek가 유실되어 구간 밖(0초)에서 재생됨
        ClipPreviewController controller = OpenedVideo(out _, inTime: 6, outTime: 10);
        _engine.Position = 0; // 장치가 seek를 무시한 상황

        controller.Play();

        Assert.Equal(6, _engine.Position, 9);
        Assert.True(_engine.Playing);
    }

    [Fact]
    public void Tick_ResyncsWhenPlayingBeforeClipStart()
    {
        ClipPreviewController controller = OpenedVideo(out _, inTime: 6, outTime: 10);
        controller.Play();
        _engine.Position = 3; // 구간 앞을 재생 중

        controller.Tick();

        Assert.Equal(6, _engine.Position, 9);
        Assert.Equal(PreviewState.Playing, controller.State);
    }

    [Fact]
    public void ErrorState_HasZeroDuration()
    {
        var (clip, media) = AddVideo();
        ClipPreviewController controller = CreateController(media.FilePath);
        controller.Load(clip, media);
        _engine.RaiseFailed("손상");

        Assert.Equal(0, controller.Duration);
    }

    [Fact]
    public void Unload_ClosesEngine()
    {
        ClipPreviewController controller = OpenedVideo(out _);
        controller.Play();

        controller.Unload();

        Assert.Equal(PreviewState.Empty, controller.State);
        Assert.Null(_engine.OpenedPath);
        Assert.False(_engine.Playing);
    }
}
