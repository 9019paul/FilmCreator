using FilmCreator.Core.Models;
using FilmCreator.Core.Services;

namespace FilmCreator.Core.Tests;

/// <summary>실제 파일을 디코딩하지 않고 정해진 값을 돌려주는 가짜 원본 정보 제공자.</summary>
internal sealed class FakeMediaInfoProvider : IMediaInfoProvider
{
    public Dictionary<string, MediaProbeResult> Results { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Throwing { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int ProbeCount { get; private set; }

    public Task<MediaProbeResult> ProbeAsync(string filePath, MediaType mediaType, CancellationToken cancellationToken = default)
    {
        ProbeCount++;
        if (Throwing.Contains(Path.GetFileName(filePath)))
            throw new InvalidOperationException("디코더 오류(테스트)");
        if (Results.TryGetValue(Path.GetFileName(filePath), out MediaProbeResult? result))
            return Task.FromResult(result);
        return Task.FromResult(mediaType == MediaType.Video
            ? new MediaProbeResult(10, 640, 360)
            : new MediaProbeResult(0, 640, 360));
    }
}

/// <summary>테스트마다 새로 만들고 끝나면 지우는 임시 폴더.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FilmCreatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>내용은 의미 없는 더미 파일을 만든다(가짜 제공자는 내용을 읽지 않는다).</summary>
    public string CreateDummy(string name)
    {
        string path = File(name);
        System.IO.File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
