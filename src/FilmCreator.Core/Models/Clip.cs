namespace FilmCreator.Core.Models;

/// <summary>
/// 프로젝트에 배치된 편집 인스턴스(Movie Maker의 Extent/Clip에 해당).
/// 원본을 복사하지 않고 <see cref="MediaItemId"/>로 참조만 한다. 하나의 MediaItem을 여러 Clip이 공유할 수 있다
/// [MM-W007: Split 후 두 VideoClip이 mediaItemID1 공유].
///
/// 시간 값은 모두 초 단위다 [MM-W005, MM-W006].
/// <list type="bullet">
///   <item><see cref="Duration"/>: 사진의 표시 길이. 영상은 InTime/OutTime/Speed로 길이가 정해지므로 사용하지 않는다(0).</item>
///   <item><see cref="InTime"/>/<see cref="OutTime"/>: 원본(source) 시간 기준 구간.</item>
///   <item><see cref="OutTime"/> = 0 은 "원본 끝까지"를 뜻한다. Movie Maker가 처음 추가한 영상에 outTime=0을 저장하고도
///         전체 10초를 재생한 관측[MM-W014]을 따른 것이다. 이 해석 자체는 통제 실험에서 LIKELY 등급이다.</item>
///   <item>프로젝트상 길이 = (끝 − InTime) ÷ Speed [MM-W008].</item>
/// </list>
/// 효과·전환·음량은 Style, 글자는 Project.Titles에서 관리한다.
/// </summary>
public sealed class Clip
{
    /// <summary>
    /// 사진을 처음 추가했을 때의 표시 길이. 통제 실험에서 사진 clip 기본 duration=7을 관측했다 [MM-W005의 02 샘플].
    /// </summary>
    public const double DefaultImageDuration = 7.0;

    private double _duration;
    private double _inTime;
    private double _outTime;
    private double _speed = 1.0;

    public Clip(int id, int mediaItemId, double duration = 0, double inTime = 0, double outTime = 0, double speed = 1.0)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id, "Clip Id는 1 이상이어야 합니다.");
        if (mediaItemId <= 0)
            throw new ArgumentOutOfRangeException(nameof(mediaItemId), mediaItemId, "MediaItemId는 1 이상이어야 합니다.");

        Id = id;
        MediaItemId = mediaItemId;
        Duration = duration;
        InTime = inTime;
        OutTime = outTime;
        Speed = speed;
    }

    /// <summary>Clip 고유 번호. MediaItem Id와는 별개의 번호 공간이다.</summary>
    public int Id { get; }

    public ClipStyle Style { get; set; } = new();

    /// <summary>참조하는 원본 <see cref="MediaItem.Id"/>.</summary>
    public int MediaItemId { get; }

    public double Duration
    {
        get => _duration;
        set => _duration = RequireNonNegative(value, nameof(Duration));
    }

    public double InTime
    {
        get => _inTime;
        set => _inTime = RequireNonNegative(value, nameof(InTime));
    }

    public double OutTime
    {
        get => _outTime;
        set => _outTime = RequireNonNegative(value, nameof(OutTime));
    }

    public double Speed
    {
        get => _speed;
        set
        {
            if (!double.IsFinite(value) || value <= 0)
                throw new ArgumentOutOfRangeException(nameof(Speed), value, "Speed는 0보다 커야 합니다.");
            _speed = value;
        }
    }

    /// <summary>스토리보드에서 이 clip이 차지하는 길이(초).</summary>
    public double GetProjectDuration(MediaItem? media)
    {
        if (media is null || media.MediaType == MediaType.Image)
            return Duration;

        if (media.Id != MediaItemId)
            throw new ArgumentException("이 clip이 참조하는 MediaItem이 아닙니다.", nameof(media));

        double end = OutTime > 0 ? OutTime : media.Duration;
        return Math.Max(0, end - InTime) / Speed;
    }

    private static double RequireNonNegative(double value, string name) =>
        double.IsFinite(value) && value >= 0
            ? value
            : throw new ArgumentOutOfRangeException(name, value, $"{name}은(는) 0 이상의 값이어야 합니다.");
}
