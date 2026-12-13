using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services;

public sealed record ImportFailure(string FilePath, string Reason);

public sealed class ImportResult
{
    public List<Clip> AddedClips { get; } = new();

    /// <summary>이번 가져오기에서 새로 등록된 원본(기존 원본을 재사용한 경우는 포함하지 않음).</summary>
    public List<MediaItem> AddedMediaItems { get; } = new();

    public List<ImportFailure> Failures { get; } = new();
}

/// <summary>
/// "비디오 및 사진 추가": 파일마다 MediaItem을 등록(이미 있으면 재사용)하고 새 Clip을 스토리보드 끝에 붙인다.
/// 한 파일이 실패해도 나머지는 계속 처리하며, 예외 대신 <see cref="ImportResult.Failures"/>로 알려 준다.
/// </summary>
/// <remarks>
/// 같은 경로를 다시 추가할 때 MediaItem을 재사용하는 것은 FilmCreator의 설계 선택이다.
/// Movie Maker가 같은 파일을 두 번 가져올 때 MediaItem을 재사용하는지는 연구 문서에서 확인되지 않았다.
/// </remarks>
public sealed class MediaImportService
{
    private readonly IMediaInfoProvider _mediaInfoProvider;

    public MediaImportService(IMediaInfoProvider mediaInfoProvider)
    {
        _mediaInfoProvider = mediaInfoProvider ?? throw new ArgumentNullException(nameof(mediaInfoProvider));
    }

    // 주의: Project를 UI 스레드에서만 바꾸도록 여기서는 ConfigureAwait(false)를 쓰지 않는다.
    public async Task<ImportResult> ImportToMainAsync(
        Project project,
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(filePaths);

        var result = new ImportResult();

        foreach (string rawPath in filePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(rawPath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                result.Failures.Add(new ImportFailure(rawPath ?? string.Empty, "파일 경로가 올바르지 않습니다."));
                continue;
            }

            MediaType type = MediaFileTypes.Detect(fullPath);
            if (type is not (MediaType.Image or MediaType.Video))
            {
                result.Failures.Add(new ImportFailure(fullPath, "지원하지 않는 파일 형식입니다."));
                continue;
            }

            MediaItem? media = project.FindMediaItemByPath(fullPath);
            if (media is null)
            {
                if (!File.Exists(fullPath))
                {
                    result.Failures.Add(new ImportFailure(fullPath, "파일을 찾을 수 없습니다."));
                    continue;
                }

                MediaProbeResult probe;
                try
                {
                    probe = await _mediaInfoProvider.ProbeAsync(fullPath, type, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    result.Failures.Add(new ImportFailure(fullPath, $"파일 정보를 읽지 못했습니다. ({ex.Message})"));
                    continue;
                }

                if (type == MediaType.Video && !(probe.Duration > 0))
                {
                    result.Failures.Add(new ImportFailure(fullPath, "영상 길이를 확인할 수 없습니다. 이 PC에서 재생할 수 없는 형식일 수 있습니다."));
                    continue;
                }

                double sourceDuration = type == MediaType.Image ? 0 : probe.Duration;
                double frameRate = type == MediaType.Video && double.IsFinite(probe.FrameRate) && probe.FrameRate > 0 ? probe.FrameRate : 0;
                media = project.AddMediaItem(fullPath, type, sourceDuration, Math.Max(0, probe.Width), Math.Max(0, probe.Height), frameRate);
                result.AddedMediaItems.Add(media);
            }

            result.AddedClips.Add(project.AddToMain(media));
        }

        return result;
    }
}
