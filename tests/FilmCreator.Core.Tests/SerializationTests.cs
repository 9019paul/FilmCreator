using System.Text.Json;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Serialization;

namespace FilmCreator.Core.Tests;

public class SerializationTests
{
    private readonly FilmCreatorProjectSerializer _serializer = new();

    private static Project CreateSampleProject(string dir)
    {
        var project = new Project();
        MediaItem red = project.AddMediaItem(Path.Combine(dir, "red.png"), MediaType.Image, 0, 640, 360);
        MediaItem video = project.AddMediaItem(Path.Combine(dir, "video.mp4"), MediaType.Video, 10, 640, 360);
        MediaItem blue = project.AddMediaItem(Path.Combine(dir, "blue.png"), MediaType.Image, 0, 1920, 1080);

        project.AddToMain(red);
        Clip head = project.AddToMain(video);
        project.AddToMain(blue);
        Clip tail = project.AddToMain(video); // 같은 원본을 두 번 사용

        // Movie Maker Split에서 관측한 비정수 경계값을 그대로 보존하는지 확인한다 [MM-W016].
        head.OutTime = 4.9666666666666668;
        tail.InTime = 4.9666666666666668;
        tail.OutTime = 10;
        project.GetClip(1)!.Duration = 11;

        project.Main.Move(2, 0); // blue, red, video(head), video(tail)
        return project;
    }

    // 5. Save → Load roundtrip
    [Fact]
    public void SaveThenLoad_RestoresMediaItemsClipsAndStoryboardOrderExactly()
    {
        using var temp = new TempDirectory();
        Project original = CreateSampleProject(temp.Path);
        string path = temp.File("roundtrip.filmcreator");

        _serializer.Save(original, path);
        ProjectLoadResult result = _serializer.Load(path);
        Project loaded = result.Project;

        Assert.Empty(result.Warnings);
        Assert.Equal(original.Name, loaded.Name);

        Assert.Equal(original.MediaItems.Count, loaded.MediaItems.Count);
        foreach (MediaItem expected in original.MediaItems)
        {
            MediaItem actual = loaded.GetMediaItem(expected.Id)!;
            Assert.Equal(expected.FilePath, actual.FilePath);
            Assert.Equal(expected.MediaType, actual.MediaType);
            Assert.Equal(expected.Duration, actual.Duration);
            Assert.Equal(expected.Width, actual.Width);
            Assert.Equal(expected.Height, actual.Height);
        }

        Assert.Equal(original.Clips.Count, loaded.Clips.Count);
        foreach (Clip expected in original.Clips)
        {
            Clip actual = loaded.GetClip(expected.Id)!;
            Assert.Equal(expected.MediaItemId, actual.MediaItemId);
            Assert.Equal(expected.Duration, actual.Duration);
            Assert.Equal(expected.InTime, actual.InTime);   // double 비트 단위 동일
            Assert.Equal(expected.OutTime, actual.OutTime);
            Assert.Equal(expected.Speed, actual.Speed);
        }

        Assert.Equal(original.Main.ClipIds, loaded.Main.ClipIds);
        Assert.Equal(4.9666666666666668, loaded.GetClip(2)!.OutTime);
        Assert.Equal(original.GetMainDuration(), loaded.GetMainDuration());
    }

    [Fact]
    public void LoadedProject_ContinuesIdAllocationAfterExistingIds()
    {
        using var temp = new TempDirectory();
        string path = temp.File("ids.filmcreator");
        _serializer.Save(CreateSampleProject(temp.Path), path);

        Project loaded = _serializer.Load(path).Project;
        MediaItem added = loaded.AddMediaItem(temp.File("green.png"), MediaType.Image, 0, 1, 1);
        Clip clip = loaded.AddToMain(added);

        Assert.Equal(4, added.Id);
        Assert.Equal(5, clip.Id);
    }

    [Fact]
    public void SavedFile_IsReadableJsonWithFormatMarker()
    {
        using var temp = new TempDirectory();
        string path = temp.File("marker.filmcreator");
        _serializer.Save(CreateSampleProject(temp.Path), path);

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal("FilmCreator.Project", doc.RootElement.GetProperty("format").GetString());
        Assert.Equal(FilmCreatorProjectSerializer.CurrentFormatVersion, doc.RootElement.GetProperty("formatVersion").GetInt32());
        Assert.Equal("Main", doc.RootElement.GetProperty("tracks")[0].GetProperty("kind").GetString());
        Assert.False(File.Exists(path + ".saving")); // 임시 파일이 남지 않는다.
    }

    [Fact]
    public void Session_SaveAs_AddsExtension_AndOpenRestoresSameState_AndSaveAsLeavesOriginalFile()
    {
        using var temp = new TempDirectory();
        var session = new ProjectSession(_serializer);
        MediaItem red = session.Project.AddMediaItem(temp.File("red.png"), MediaType.Image, 0, 640, 360);
        MediaItem blue = session.Project.AddMediaItem(temp.File("blue.png"), MediaType.Image, 0, 640, 360);
        session.Project.AddToMain(red);
        session.Project.AddToMain(blue);
        session.Project.Main.Move(1, 0);
        session.MarkDirty();

        string firstPath = session.SaveAs(temp.File("내 영화"));

        Assert.EndsWith(".filmcreator", firstPath);
        Assert.True(File.Exists(firstPath));
        Assert.False(session.IsDirty);
        Assert.Equal("내 영화", session.DisplayName);
        string firstFileContent = File.ReadAllText(firstPath);

        // 다른 이름으로 저장하면 원래 파일은 그대로, 이후 Save는 새 경로에 쓴다.
        session.Project.AddToMain(red);
        session.MarkDirty();
        string secondPath = session.SaveAs(temp.File("copy.filmcreator"));
        Assert.Equal(firstFileContent, File.ReadAllText(firstPath));
        Assert.Equal(secondPath, session.FilePath);

        // "종료 후 다시 실행"을 흉내 내어 완전히 새 세션으로 연다.
        var reopened = new ProjectSession(new FilmCreatorProjectSerializer());
        reopened.Open(firstPath);
        Assert.Equal(new[] { 2, 1 }, reopened.Project.Main.ClipIds);
        Assert.Equal(2, reopened.Project.MediaItems.Count);
        Assert.False(reopened.IsDirty);

        var reopenedCopy = new ProjectSession(new FilmCreatorProjectSerializer());
        reopenedCopy.Open(secondPath);
        Assert.Equal(new[] { 2, 1, 3 }, reopenedCopy.Project.Main.ClipIds);
        Assert.Equal(3, reopenedCopy.Project.Clips.Count);
    }

    [Fact]
    public void Session_Save_WithoutPath_Throws()
    {
        var session = new ProjectSession(_serializer);
        Assert.Throws<InvalidOperationException>(() => session.Save());
    }

    [Fact]
    public void Session_FailedOpen_KeepsCurrentProject()
    {
        using var temp = new TempDirectory();
        var session = new ProjectSession(_serializer);
        session.Project.AddToMain(session.Project.AddMediaItem(temp.File("a.png"), MediaType.Image, 0, 1, 1));
        Project before = session.Project;
        string broken = temp.File("broken.filmcreator");
        File.WriteAllText(broken, "{ 이건 JSON이 아님");

        Assert.Throws<ProjectLoadException>(() => session.Open(broken));
        Assert.Same(before, session.Project);
    }

    // 6. 없는 media path를 읽어도 crash하지 않음
    [Fact]
    public void Load_WithMissingMediaFiles_SucceedsAndReportsMissingMedia()
    {
        using var temp = new TempDirectory();
        string missingVideo = Path.Combine(temp.Path, "사라진 폴더", "video.mp4");
        string json = $$"""
            {
              "format": "FilmCreator.Project",
              "formatVersion": 1,
              "name": "missing",
              "mediaItems": [
                { "id": 1, "filePath": {{JsonSerializer.Serialize(missingVideo)}}, "mediaType": "Video", "duration": 10, "width": 640, "height": 360 }
              ],
              "clips": [ { "id": 1, "mediaItemId": 1, "duration": 0, "inTime": 2, "outTime": 8, "speed": 1 } ],
              "tracks": [ { "kind": "Main", "clipIds": [ 1 ] } ]
            }
            """;
        string path = temp.File("missing.filmcreator");
        File.WriteAllText(path, json);

        ProjectLoadResult result = _serializer.Load(path);

        Assert.Empty(result.Warnings);
        Assert.Single(result.Project.Main.ClipIds);
        IReadOnlyList<MediaItem> missing = ProjectHealth.FindMissingMedia(result.Project);
        Assert.Single(missing);
        Assert.Equal(missingVideo, missing[0].FilePath);
        // 파일이 없어도 저장된 원본 정보로 길이를 계산할 수 있다.
        Assert.Equal(6, result.Project.GetMainDuration());
    }

    [Fact]
    public async Task ImportingMissingFile_ReportsFailureInsteadOfThrowing()
    {
        using var temp = new TempDirectory();
        var project = new Project();
        var service = new MediaImportService(new FakeMediaInfoProvider());

        ImportResult result = await service.ImportToMainAsync(project, new[] { temp.File("없는파일.mp4") });

        Assert.Empty(result.AddedClips);
        Assert.Single(result.Failures);
        Assert.Empty(project.MediaItems);
    }

    [Fact]
    public void Load_WithDanglingReferences_SkipsThemWithWarnings()
    {
        using var temp = new TempDirectory();
        const string json = """
            {
              "format": "FilmCreator.Project",
              "formatVersion": 1,
              "mediaItems": [
                { "id": 1, "filePath": "C:\\media\\a.png", "mediaType": "Image", "duration": 0, "width": 1, "height": 1 },
                { "id": 1, "filePath": "C:\\media\\dup.png", "mediaType": "Image", "duration": 0, "width": 1, "height": 1 },
                { "id": 2, "filePath": "C:\\media\\x.xyz", "mediaType": "Hologram", "duration": 0, "width": 1, "height": 1 }
              ],
              "clips": [
                { "id": 1, "mediaItemId": 1, "duration": 7, "inTime": 0, "outTime": 0, "speed": 1 },
                { "id": 2, "mediaItemId": 99, "duration": 7, "inTime": 0, "outTime": 0, "speed": 1 },
                { "id": 3, "mediaItemId": 1, "duration": 7, "inTime": 0, "outTime": 0, "speed": -5 }
              ],
              "tracks": [
                { "kind": "Main", "clipIds": [ 1, 2, 42, 1 ] },
                { "kind": "Laser", "clipIds": [] }
              ]
            }
            """;
        string path = temp.File("dangling.filmcreator");
        File.WriteAllText(path, json);

        ProjectLoadResult result = _serializer.Load(path);

        Assert.Equal(new[] { 1 }, result.Project.Main.ClipIds);
        Assert.Single(result.Project.MediaItems);
        Assert.Single(result.Project.Clips);
        // dup id, unknown type, clip→99, bad speed, main→2, main→42, duplicate 1, unknown track
        Assert.Equal(8, result.Warnings.Count);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("{ \"format\": \"SomethingElse\", \"formatVersion\": 1 }")]
    [InlineData("{ \"format\": \"FilmCreator.Project\", \"formatVersion\": 99 }")]
    [InlineData("{ \"format\": \"FilmCreator.Project\", \"formatVersion\": 0 }")]
    public void Load_InvalidOrUnsupportedFile_ThrowsProjectLoadException(string content)
    {
        using var temp = new TempDirectory();
        string path = temp.File("bad.filmcreator");
        File.WriteAllText(path, content);

        Assert.Throws<ProjectLoadException>(() => _serializer.Load(path));
    }

    [Fact]
    public void Load_NonexistentProjectFile_ThrowsProjectLoadException()
    {
        using var temp = new TempDirectory();
        Assert.Throws<ProjectLoadException>(() => _serializer.Load(temp.File("nope.filmcreator")));
    }

    [Fact]
    public void Load_WithoutMainTrack_OpensEmptyStoryboardWithWarning()
    {
        using var temp = new TempDirectory();
        string path = temp.File("nomain.filmcreator");
        File.WriteAllText(path, "{ \"format\": \"FilmCreator.Project\", \"formatVersion\": 1 }");

        ProjectLoadResult result = _serializer.Load(path);

        Assert.Equal(0, result.Project.Main.Count);
        Assert.Single(result.Warnings);
    }
}
