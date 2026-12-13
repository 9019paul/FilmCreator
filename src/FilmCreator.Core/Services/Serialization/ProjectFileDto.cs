namespace FilmCreator.Core.Services.Serialization;

// .filmcreator JSON 파일의 모양. 도메인 모델과 분리해 두어 파일 형식을 바꿔도 모델이 흔들리지 않게 한다.
// 열거형은 문자열로 저장한다(사람이 읽기 쉽고, 알 수 없는 값을 만나도 파일 전체가 깨지지 않도록).

internal sealed class ProjectFileDto
{
    public string? Format { get; set; }

    public int FormatVersion { get; set; }

    public List<FilmCreator.Core.Models.SavedRange>? SavedRanges { get; set; }
    public string? Name { get; set; }
    public FilmCreator.Core.Models.MovieSettings? Settings { get; set; }
    public List<FilmCreator.Core.Models.TextOverlay>? Titles { get; set; }

    public List<MediaItemDto?>? MediaItems { get; set; }

    public List<ClipDto?>? Clips { get; set; }

    public List<TrackDto?>? Tracks { get; set; }
}

internal sealed class MediaItemDto
{
    public int Id { get; set; }

    public string? FilePath { get; set; }

    public string? MediaType { get; set; }

    public double Duration { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    /// <summary>v0.1-B에서 추가. 이전 파일에는 없으므로 0(모름)으로 읽힌다.</summary>
    public double FrameRate { get; set; }
}

internal sealed class ClipDto
{
    public int Id { get; set; }

    public int MediaItemId { get; set; }

    public double Duration { get; set; }

    public double InTime { get; set; }

    public double OutTime { get; set; }

    public double Speed { get; set; } = 1.0;
    public FilmCreator.Core.Models.ClipStyle? Style { get; set; }
}

internal sealed class TrackDto
{
    public string? Kind { get; set; }

    public List<int>? ClipIds { get; set; }
}
