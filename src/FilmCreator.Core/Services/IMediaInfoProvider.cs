using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services;

/// <summary>파일에서 읽어 낸 원본 정보. 사진의 Duration은 0. FrameRate는 모르면 0.</summary>
public sealed record MediaProbeResult(double Duration, int Width, int Height, double FrameRate = 0);

/// <summary>
/// 원본 파일의 길이·해상도를 읽는 기능. 실제 구현은 Windows API를 쓰는 App 쪽에 있고,
/// 테스트에서는 가짜 구현으로 바꿔 끼운다.
/// </summary>
public interface IMediaInfoProvider
{
    Task<MediaProbeResult> ProbeAsync(string filePath, MediaType mediaType, CancellationToken cancellationToken = default);
}
