using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using FilmCreator.Core.Services.Preview;

namespace FilmCreator.App.Services;

/// <summary>
/// WPF에 들어 있는 MediaElement(Windows Media Foundation 기반)로 영상·소리를 재생한다.
/// 추가 라이브러리 없이 H.264/AAC MP4 등 Windows가 재생할 수 있는 형식을 다룬다.
/// <para>
/// 처음에는 MediaPlayer + VideoDrawing으로 만들었지만, 일시 정지 상태에서 위치를 바꾸면 시간 값만 바뀌고
/// 화면이 갱신되지 않는 문제를 실제 화면 검증에서 확인했다. MediaElement는 ScrubbingEnabled=true일 때
/// 일시 정지 중 seek한 위치의 프레임을 다시 그린다. 그래서 MediaElement를 화면에 직접 배치한다
/// (<see cref="VideoElement"/>를 미리 보기 영역에 넣는다).
/// </para>
/// </summary>
public sealed class WpfMediaPlaybackEngine : IMediaPlaybackEngine
{
    private readonly MediaElement _element;

    public WpfMediaPlaybackEngine()
    {
        _element = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            ScrubbingEnabled = true,
            Volume = 1.0,
            Stretch = Stretch.Uniform,
        };
        RenderOptions.SetBitmapScalingMode(_element, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(_element, "영상 화면");

        _element.MediaOpened += (_, _) => MediaOpened?.Invoke(this, EventArgs.Empty);
        _element.MediaFailed += (_, e) =>
            MediaFailed?.Invoke(this, e.ErrorException?.Message ?? "알 수 없는 재생 오류");
        _element.MediaEnded += (_, _) => MediaEnded?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? MediaOpened;

    public event EventHandler<string>? MediaFailed;

    public event EventHandler? MediaEnded;

    /// <summary>영상 화면 컨트롤. 미리 보기 영역에 한 번 배치한다.</summary>
    public FrameworkElement VideoElement => _element;

    public double? NaturalDuration =>
        _element.NaturalDuration.HasTimeSpan ? _element.NaturalDuration.TimeSpan.TotalSeconds : null;

    public double Position => _element.Position.TotalSeconds;

    public bool HasAudio => _element.HasAudio;

    public double SpeedRatio
    {
        get => _element.SpeedRatio;
        set => _element.SpeedRatio = value;
    }

    public void Open(string filePath)
    {
        _element.Source = new Uri(filePath, UriKind.Absolute);
        // LoadedBehavior=Manual에서는 Play/Pause를 불러야 파일이 열린다. 멈춘 상태로 연다.
        _element.Pause();
    }

    public void Close()
    {
        _element.Close();
        _element.Source = null;
    }

    public void Play() => _element.Play();

    public void Pause() => _element.Pause();

    public void Seek(double sourceSeconds) =>
        _element.Position = TimeSpan.FromSeconds(Math.Max(0, sourceSeconds));
}
