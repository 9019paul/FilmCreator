using FilmCreator.Core.Models;
using FilmCreator.Core.Services;

namespace FilmCreator.Core.Tests;

public class MediaImportTests
{
    [Fact]
    public async Task Import_AddsClipsInSelectionOrder_AndReusesMediaItemForSamePath()
    {
        using var temp = new TempDirectory();
        string red = temp.CreateDummy("red.png");
        string video = temp.CreateDummy("video.mp4");
        var provider = new FakeMediaInfoProvider();
        provider.Results["video.mp4"] = new MediaProbeResult(12.5, 1920, 1080);
        var project = new Project();
        var service = new MediaImportService(provider);

        ImportResult result = await service.ImportToMainAsync(project, new[] { red, video, red });

        Assert.Empty(result.Failures);
        Assert.Equal(3, result.AddedClips.Count);
        Assert.Equal(2, project.MediaItems.Count);
        Assert.Equal(2, provider.ProbeCount); // 같은 파일은 다시 읽지 않는다.
        Assert.Equal(new[] { 1, 2, 3 }, project.Main.ClipIds);
        Assert.Equal(project.Clips[0].MediaItemId, project.Clips[2].MediaItemId);

        MediaItem videoItem = project.GetMediaItem(project.Clips[1].MediaItemId)!;
        Assert.Equal(MediaType.Video, videoItem.MediaType);
        Assert.Equal(12.5, videoItem.Duration);
        Assert.Equal(1920, videoItem.Width);
        Assert.Equal(MediaType.Image, project.GetMediaItem(1)!.MediaType);
        Assert.Equal(0, project.GetMediaItem(1)!.Duration);
    }

    [Fact]
    public async Task Import_ContinuesAfterFailures()
    {
        using var temp = new TempDirectory();
        string ok = temp.CreateDummy("ok.jpg");
        string unsupported = temp.CreateDummy("song.mp3"); // v0.1-A에서는 음악 미지원
        string broken = temp.CreateDummy("broken.mp4");
        string zeroLength = temp.CreateDummy("zero.mov");
        var provider = new FakeMediaInfoProvider();
        provider.Throwing.Add("broken.mp4");
        provider.Results["zero.mov"] = new MediaProbeResult(0, 0, 0);
        var project = new Project();

        ImportResult result = await new MediaImportService(provider)
            .ImportToMainAsync(project, new[] { unsupported, broken, temp.File("gone.png"), zeroLength, ok });

        Assert.Single(result.AddedClips);
        Assert.Equal(4, result.Failures.Count);
        Assert.Single(project.MediaItems);
        Assert.Equal("ok.jpg", project.MediaItems[0].FileName);
    }

    [Theory]
    [InlineData("a.JPG", MediaType.Image)]
    [InlineData("a.png", MediaType.Image)]
    [InlineData("a.Mp4", MediaType.Video)]
    [InlineData("a.wmv", MediaType.Video)]
    [InlineData("a.wav", MediaType.Unknown)]
    [InlineData("a", MediaType.Unknown)]
    public void Detect_UsesExtension(string path, MediaType expected)
    {
        Assert.Equal(expected, MediaFileTypes.Detect(path));
    }

    [Theory]
    [InlineData(0, "00:00.00")]
    [InlineData(7, "00:07.00")]
    [InlineData(4.9666666666666668, "00:04.97")]
    [InlineData(12.5, "00:12.50")]
    [InlineData(3725.5, "1:02:05.50")]
    [InlineData(-3, "00:00.00")]
    public void TimeFormat_MatchesMovieMakerStyle(double seconds, string expected)
    {
        Assert.Equal(expected, TimeFormat.Format(seconds));
    }
}
