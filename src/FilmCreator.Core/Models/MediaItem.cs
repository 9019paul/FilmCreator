namespace FilmCreator.Core.Models;

/// <summary>
/// 프로젝트가 참조하는 원본 파일 하나. 편집 정보(구간, 속도, 순서)는 갖지 않는다.
/// Movie Maker에서도 MediaItems(원본 표)와 Extents(편집 조각 표)가 분리되어 있고,
/// MediaItem ID와 Extent ID는 서로 다른 식별자 공간이다 [MM-W002, MM-W003].
/// </summary>
public sealed class MediaItem
{
    public MediaItem(int id, string filePath, MediaType mediaType, double duration, int width, int height, double frameRate = 0)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id, "MediaItem Id는 1 이상이어야 합니다.");
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("파일 경로가 비어 있습니다.", nameof(filePath));
        if (!double.IsFinite(duration) || duration < 0)
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "원본 길이는 0 이상이어야 합니다.");
        if (width < 0)
            throw new ArgumentOutOfRangeException(nameof(width), width, "너비는 0 이상이어야 합니다.");
        if (height < 0)
            throw new ArgumentOutOfRangeException(nameof(height), height, "높이는 0 이상이어야 합니다.");
        if (!double.IsFinite(frameRate) || frameRate < 0)
            throw new ArgumentOutOfRangeException(nameof(frameRate), frameRate, "프레임 속도는 0 이상이어야 합니다.");

        Id = id;
        FilePath = filePath;
        MediaType = mediaType;
        Duration = duration;
        Width = width;
        Height = height;
        FrameRate = frameRate;
    }

    public int Id { get; }

    /// <summary>원본 파일의 전체 경로.</summary>
    public string FilePath { get; set; }

    public MediaType MediaType { get; }

    /// <summary>
    /// 원본 길이(초). 사진은 0이다 — Movie Maker도 PNG MediaItem.duration=0을 저장하고
    /// 표시 길이는 clip 쪽에 따로 둔다 [MM-W003 관련 14번 §6].
    /// </summary>
    public double Duration { get; }

    /// <summary>픽셀 너비. 모르면 0.</summary>
    public int Width { get; }

    /// <summary>픽셀 높이. 모르면 0.</summary>
    public int Height { get; }

    /// <summary>
    /// 초당 프레임 수(영상만). 모르면 0. 미리 보기의 "이전/다음 프레임"과 분할 지점의 프레임 맞춤에 쓴다.
    /// v0.1-B에서 추가된 값이라 이전에 저장한 프로젝트에는 0으로 들어 있다.
    /// </summary>
    public double FrameRate { get; private set; }

    public void UpdateFrameRate(double frameRate)
    {
        if (!double.IsFinite(frameRate) || frameRate < 0) throw new ArgumentOutOfRangeException(nameof(frameRate));
        FrameRate = frameRate;
    }

    public string FileName => Path.GetFileName(FilePath);
}
