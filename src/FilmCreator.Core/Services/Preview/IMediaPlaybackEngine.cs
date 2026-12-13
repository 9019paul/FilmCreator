namespace FilmCreator.Core.Services.Preview;

/// <summary>
/// 실제 영상·소리를 재생하는 장치(백엔드)에 대한 최소 약속.
/// App에서는 WPF MediaPlayer로 구현하고, 테스트에서는 가짜 구현으로 바꿔 끼운다.
/// 모든 시간은 원본(source) 기준 초 단위다. UI 스레드에서만 호출한다.
/// </summary>
public interface IMediaPlaybackEngine
{
    /// <summary>Open 후 파일을 재생할 준비가 끝남.</summary>
    event EventHandler? MediaOpened;

    /// <summary>파일을 열거나 재생하는 중 실패함. 인수는 사람이 읽을 수 있는 이유.</summary>
    event EventHandler<string>? MediaFailed;

    /// <summary>원본 파일의 끝에 도달함.</summary>
    event EventHandler? MediaEnded;

    /// <summary>원본 파일 길이. 아직 모르면 null.</summary>
    double? NaturalDuration { get; }

    /// <summary>현재 재생 위치(원본 기준 초).</summary>
    double Position { get; }

    bool HasAudio { get; }

    /// <summary>재생 속도 배율(1 = 보통). Clip.Speed를 그대로 넘긴다.</summary>
    double SpeedRatio { get; set; }

    void Open(string filePath);

    void Close();

    void Play();

    void Pause();

    /// <summary>원본 기준 초 위치로 이동한다. 일시 정지 상태에서도 그 위치의 화면이 보여야 한다.</summary>
    void Seek(double sourceSeconds);
}
