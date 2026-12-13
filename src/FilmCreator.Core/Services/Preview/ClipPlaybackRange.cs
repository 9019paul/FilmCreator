using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services.Preview;

/// <summary>
/// Clip 하나가 원본 영상의 어느 구간을 어떤 속도로 쓰는지를 계산한다.
/// <list type="bullet">
///   <item>clip 시간: 스토리보드에서 이 clip이 시작된 뒤 흐른 시간(0 ~ <see cref="Duration"/>).</item>
///   <item>source 시간: 원본 파일 안의 위치(<see cref="SourceStart"/> ~ <see cref="SourceEnd"/>).</item>
///   <item>source = SourceStart + clip × Speed  [MM-W006, MM-W008]</item>
/// </list>
/// Clip.OutTime=0은 "원본 끝까지"로 해석한다[MM-W014, LIKELY].
/// </summary>
public sealed record ClipPlaybackRange(double SourceStart, double SourceEnd, double Speed)
{
    /// <summary>스토리보드에서 차지하는 길이(초).</summary>
    public double Duration => Math.Max(0, SourceEnd - SourceStart) / Speed;

    /// <param name="naturalDuration">
    /// 실제 파일을 열어 보고 알게 된 원본 길이. 있으면 저장된 MediaItem.Duration보다 우선한다
    /// (파일이 바뀌었거나 저장값이 없을 때를 대비).
    /// </param>
    public static ClipPlaybackRange ForVideo(Clip clip, MediaItem media, double? naturalDuration = null)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(media);

        double sourceLength = naturalDuration is > 0 ? naturalDuration.Value : media.Duration;
        double end = clip.OutTime > 0 ? clip.OutTime : sourceLength;
        if (sourceLength > 0)
            end = Math.Min(end, sourceLength);
        double start = Math.Min(clip.InTime, end);
        return new ClipPlaybackRange(start, end, clip.Speed);
    }

    public double ToSource(double clipTime) => SourceStart + Math.Clamp(clipTime, 0, Duration) * Speed;

    public double ToClip(double sourceTime) => Math.Clamp((sourceTime - SourceStart) / Speed, 0, Duration);
}
