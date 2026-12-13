using FilmCreator.Core.Models;

namespace FilmCreator.Core.Tests;

public class ProjectModelTests
{
    private const string VideoPath = @"C:\media\video.mp4";
    private const string RedPath = @"C:\media\red.png";
    private const string BluePath = @"C:\media\blue.png";

    // 1. MediaItem 생성
    [Fact]
    public void AddMediaItem_CreatesMediaItemWithSequentialIdAndSourceProperties()
    {
        var project = new Project();

        MediaItem video = project.AddMediaItem(VideoPath, MediaType.Video, 10, 640, 360);
        MediaItem image = project.AddMediaItem(RedPath, MediaType.Image, 0, 640, 360);

        Assert.Equal(1, video.Id);
        Assert.Equal(VideoPath, video.FilePath);
        Assert.Equal(MediaType.Video, video.MediaType);
        Assert.Equal(10, video.Duration);
        Assert.Equal(640, video.Width);
        Assert.Equal(360, video.Height);
        Assert.Equal(2, image.Id);
        Assert.Equal(0, image.Duration);
        Assert.Equal(2, project.MediaItems.Count);
        Assert.Empty(project.Clips); // 원본 등록만으로는 스토리보드에 아무것도 생기지 않는다.
        Assert.Equal(0, project.Main.Count);
    }

    [Theory]
    [InlineData(0, "a.png", 0, 0, 0)]
    [InlineData(1, "", 0, 0, 0)]
    [InlineData(1, "a.mp4", -1, 0, 0)]
    [InlineData(1, "a.mp4", double.NaN, 0, 0)]
    [InlineData(1, "a.mp4", 1, -1, 0)]
    public void MediaItem_RejectsInvalidValues(int id, string path, double duration, int width, int height)
    {
        Assert.ThrowsAny<ArgumentException>(() => new MediaItem(id, path, MediaType.Video, duration, width, height));
    }

    // 2. Clip → MediaItem 참조
    [Fact]
    public void AddToMain_CreatesClipThatReferencesMediaItemById()
    {
        var project = new Project();
        MediaItem video = project.AddMediaItem(VideoPath, MediaType.Video, 10, 640, 360);

        Clip clip = project.AddToMain(video);

        Assert.Equal(video.Id, clip.MediaItemId);
        Assert.Same(video, project.GetMediaItem(clip.MediaItemId));
        Assert.Same(clip, project.GetClip(clip.Id));
        Assert.Equal(0, clip.InTime);
        Assert.Equal(0, clip.OutTime);
        Assert.Equal(1, clip.Speed);
        Assert.Equal(new[] { clip.Id }, project.Main.ClipIds);
    }

    [Fact]
    public void ImageClip_GetsDefaultDisplayDurationOfSevenSeconds()
    {
        var project = new Project();
        MediaItem image = project.AddMediaItem(RedPath, MediaType.Image, 0, 640, 360);

        Clip clip = project.AddToMain(image);

        Assert.Equal(Clip.DefaultImageDuration, clip.Duration);
        Assert.Equal(7, clip.GetProjectDuration(image));
    }

    [Fact]
    public void CreateClip_RejectsMediaItemFromAnotherProject()
    {
        var other = new Project();
        MediaItem foreign = other.AddMediaItem(VideoPath, MediaType.Video, 10, 640, 360);

        Assert.Throws<InvalidOperationException>(() => new Project().AddToMain(foreign));
    }

    // 3. 하나의 MediaItem을 여러 Clip이 공유
    [Fact]
    public void OneMediaItem_CanBeSharedByMultipleClips()
    {
        var project = new Project();
        MediaItem video = project.AddMediaItem(VideoPath, MediaType.Video, 10, 640, 360);

        Clip first = project.AddToMain(video);
        Clip second = project.AddToMain(video);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(video.Id, first.MediaItemId);
        Assert.Equal(video.Id, second.MediaItemId);
        Assert.Single(project.MediaItems); // 원본은 복제되지 않는다.
        Assert.Equal(2, project.Clips.Count);
        Assert.Equal(2, project.CountClipsUsing(video.Id));

        // 각 Clip은 독립된 편집 상태를 가진다(향후 Trim/Split의 기반).
        first.OutTime = 5;
        Assert.Equal(0, second.OutTime);
    }

    [Fact]
    public void MediaItemIds_AndClipIds_AreSeparateNumberSpaces()
    {
        var project = new Project();
        MediaItem red = project.AddMediaItem(RedPath, MediaType.Image, 0, 640, 360);
        Clip c1 = project.AddToMain(red);
        Clip c2 = project.AddToMain(red);
        Clip c3 = project.AddToMain(red);
        MediaItem blue = project.AddMediaItem(BluePath, MediaType.Image, 0, 640, 360);

        Assert.Equal(new[] { 1, 2, 3 }, new[] { c1.Id, c2.Id, c3.Id });
        Assert.Equal(2, blue.Id); // Clip이 3개 생겼어도 MediaItem 번호는 따로 증가한다.
    }

    // 4. Storyboard ordering
    [Fact]
    public void Storyboard_PreservesInsertionOrder_AndMoveReorders()
    {
        var project = new Project();
        Clip a = project.AddToMain(project.AddMediaItem(RedPath, MediaType.Image, 0, 640, 360));
        Clip b = project.AddToMain(project.AddMediaItem(BluePath, MediaType.Image, 0, 640, 360));
        Clip c = project.AddToMain(project.AddMediaItem(VideoPath, MediaType.Video, 10, 640, 360));

        Assert.Equal(new[] { a.Id, b.Id, c.Id }, project.Main.ClipIds);

        Assert.True(project.Main.Move(0, 2));
        Assert.Equal(new[] { b.Id, c.Id, a.Id }, project.Main.ClipIds);
        Assert.Equal(new[] { b, c, a }, project.GetMainClips());

        Assert.True(project.Main.Move(2, 0));
        Assert.Equal(new[] { a.Id, b.Id, c.Id }, project.Main.ClipIds);

        Assert.False(project.Main.Move(1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => project.Main.Move(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => project.Main.Move(0, 3));

        // 순서를 바꿔도 Clip/MediaItem의 Id와 참조는 변하지 않는다.
        Assert.Equal(1, a.Id);
        Assert.Equal(1, a.MediaItemId);
    }

    [Fact]
    public void AddToMain_CanInsertAtIndex()
    {
        var project = new Project();
        MediaItem red = project.AddMediaItem(RedPath, MediaType.Image, 0, 640, 360);
        Clip first = project.AddToMain(red);
        Clip last = project.AddToMain(red);

        Clip middle = project.AddToMain(red, index: 1);

        Assert.Equal(new[] { first.Id, middle.Id, last.Id }, project.Main.ClipIds);
        Assert.Throws<ArgumentOutOfRangeException>(() => project.AddToMain(red, index: 9));
    }

    [Fact]
    public void ClipTiming_FollowsObservedMovieMakerRules()
    {
        var project = new Project();
        MediaItem video = project.AddMediaItem(VideoPath, MediaType.Video, 10, 640, 360);
        Clip clip = project.AddToMain(video);

        Assert.Equal(10, clip.GetProjectDuration(video)); // outTime 0 = 원본 끝까지 [MM-W014]

        clip.InTime = 2;
        clip.OutTime = 8;
        Assert.Equal(6, clip.GetProjectDuration(video)); // [MM-W006]

        clip.Speed = 2;
        Assert.Equal(3, clip.GetProjectDuration(video)); // [MM-W008]

        Assert.Throws<ArgumentOutOfRangeException>(() => clip.Speed = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => clip.InTime = -1);
    }

    [Fact]
    public void MainDuration_IsSumOfClipDurations()
    {
        var project = new Project();
        project.AddToMain(project.AddMediaItem(RedPath, MediaType.Image, 0, 640, 360));
        project.AddToMain(project.AddMediaItem(VideoPath, MediaType.Video, 10, 640, 360));

        Assert.Equal(17, project.GetMainDuration());
    }

    [Fact]
    public void FindMediaItemByPath_IgnoresCase()
    {
        var project = new Project();
        MediaItem item = project.AddMediaItem(VideoPath, MediaType.Video, 10, 640, 360);

        Assert.Same(item, project.FindMediaItemByPath(VideoPath.ToUpperInvariant()));
        Assert.Null(project.FindMediaItemByPath(RedPath));
    }
}
