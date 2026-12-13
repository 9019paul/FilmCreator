using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Editing;
using FilmCreator.Core.Services.Preview;
using FilmCreator.Core.Services.Serialization;

namespace FilmCreator.Core.Tests;

public class EditingTests
{
    private readonly Project _project = new();
    private readonly EditHistory _history = new();

    private (Clip clip, MediaItem media) AddVideo(double duration = 10)
    {
        MediaItem media = _project.AddMediaItem(@"C:\m\video.mp4", MediaType.Video, duration, 640, 360, 30);
        return (_project.AddToMain(media), media);
    }

    // ---- Split ----

    [Fact]
    public void Split_KeepsOneMediaItem_AndCreatesTwoClipsSharingIt()
    {
        var (clip, media) = AddVideo();
        double s = FrameTime.Snap(4.98, 30); // 4.9666… (149/30) — 프레임 경계

        var command = new SplitClipCommand(_project, clip.Id, s);
        _history.Execute(command);

        Assert.Single(_project.MediaItems);                       // 원본 복제 없음 [MM-W007]
        Assert.Equal(2, _project.Clips.Count);
        Clip second = command.SecondClip!;
        Assert.Equal(media.Id, second.MediaItemId);
        Assert.Equal(new[] { clip.Id, second.Id }, _project.Main.ClipIds);
        Assert.Equal(0, clip.InTime);
        Assert.Equal(s, clip.OutTime);
        Assert.Equal(s, second.InTime);                            // 같은 경계값
        Assert.Equal(10, second.OutTime);                          // 뒤쪽은 끝을 명시 [MM-W007]
        Assert.Equal(10, _project.GetMainDuration(), 9);           // 전체 길이 불변
    }

    [Fact]
    public void Split_InsertsSecondPartRightAfterOriginal_AndKeepsSpeed()
    {
        MediaItem photo = _project.AddMediaItem(@"C:\m\a.png", MediaType.Image, 0, 1, 1);
        _project.AddToMain(photo);
        var (clip, media) = AddVideo();
        _project.AddToMain(photo);
        clip.InTime = 2;
        clip.OutTime = 8;
        clip.Speed = 2;

        var command = new SplitClipCommand(_project, clip.Id, 5);
        _history.Execute(command);

        Assert.Equal(1, _project.Main.IndexOf(clip.Id));
        Assert.Equal(2, _project.Main.IndexOf(command.SecondClip!.Id));
        Assert.Equal(2, command.SecondClip.Speed);
        Assert.Equal(1.5, clip.GetProjectDuration(media), 9);               // (5-2)/2
        Assert.Equal(1.5, command.SecondClip.GetProjectDuration(media), 9); // (8-5)/2
    }

    [Theory]
    [InlineData(0.005)]
    [InlineData(9.995)]
    [InlineData(-1)]
    [InlineData(12)]
    public void Split_TooCloseToEdgeOrOutside_IsRejected(double at)
    {
        var (clip, _) = AddVideo();
        Assert.NotNull(ClipEditRules.CheckSplit(_project, clip.Id, at));
        Assert.Throws<InvalidOperationException>(() => new SplitClipCommand(_project, clip.Id, at));
        Assert.Single(_project.Clips);
    }

    [Fact]
    public void Split_Photo_IsRejected()
    {
        MediaItem photo = _project.AddMediaItem(@"C:\m\a.png", MediaType.Image, 0, 1, 1);
        Clip clip = _project.AddToMain(photo);
        Assert.NotNull(ClipEditRules.CheckSplit(_project, clip.Id, 3));
    }

    [Fact]
    public void Split_UndoRestoresSingleClip_RedoRestoresSameSplit()
    {
        var (clip, _) = AddVideo();
        var command = new SplitClipCommand(_project, clip.Id, 5);
        _history.Execute(command);
        int secondId = command.SecondClip!.Id;

        _history.Undo();
        Assert.Single(_project.Clips);
        Assert.Equal(new[] { clip.Id }, _project.Main.ClipIds);
        Assert.Equal(0, clip.OutTime);   // 원래 sentinel 복원 [MM-W012]

        _history.Redo();
        Assert.Equal(new[] { clip.Id, secondId }, _project.Main.ClipIds);
        Assert.Equal(5, clip.OutTime);
        Assert.Equal(5, _project.GetClip(secondId)!.InTime);
    }

    [Fact]
    public void Split_Twice_ThenUndoAll_ReturnsToOriginal()
    {
        var (clip, _) = AddVideo();
        var first = new SplitClipCommand(_project, clip.Id, 5);
        _history.Execute(first);
        _history.Execute(new SplitClipCommand(_project, first.SecondClip!.Id, 7.5));

        Assert.Equal(3, _project.Main.Count);
        Assert.Equal(10, _project.GetMainDuration(), 9);

        _history.Undo();
        _history.Undo();
        Assert.Equal(1, _project.Main.Count);
        Assert.Equal(0, clip.OutTime);
        Assert.False(_history.CanUndo);
        Assert.True(_history.CanRedo);
    }

    // ---- Trim ----

    [Fact]
    public void Trim_ChangesOnlyInAndOut_NotTheSourceMedia()
    {
        var (clip, media) = AddVideo();

        _history.Execute(new TrimClipCommand(_project, clip.Id, 2, 8));

        Assert.Equal(2, clip.InTime);
        Assert.Equal(8, clip.OutTime);
        Assert.Equal(10, media.Duration);                  // 원본 정보 불변 [MM-W006]
        Assert.Equal(6, clip.GetProjectDuration(media));

        _history.Undo();
        Assert.Equal(0, clip.InTime);
        Assert.Equal(0, clip.OutTime);
        Assert.Equal(10, clip.GetProjectDuration(media));

        _history.Redo();
        Assert.Equal(6, clip.GetProjectDuration(media));
    }

    [Fact]
    public void Trim_SetStartOnly_KeepsEndSentinel()
    {
        var (clip, media) = AddVideo();
        _history.Execute(new TrimClipCommand(_project, clip.Id, 3, clip.OutTime));
        Assert.Equal(0, clip.OutTime);
        Assert.Equal(7, clip.GetProjectDuration(media));
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(6, 4)]
    [InlineData(0, 11)]
    [InlineData(-1, 4)]
    public void Trim_InvalidRange_IsRejected(double inTime, double outTime)
    {
        var (clip, _) = AddVideo();
        Assert.NotNull(ClipEditRules.CheckTrim(_project, clip.Id, inTime, outTime));
        Assert.Throws<InvalidOperationException>(() => new TrimClipCommand(_project, clip.Id, inTime, outTime));
    }

    // ---- Move / Add ----

    [Fact]
    public void Move_UndoRedo()
    {
        MediaItem a = _project.AddMediaItem(@"C:\m\a.png", MediaType.Image, 0, 1, 1);
        Clip c1 = _project.AddToMain(a);
        Clip c2 = _project.AddToMain(a);
        Clip c3 = _project.AddToMain(a);

        _history.Execute(new MoveClipCommand(_project, 0, 2));
        Assert.Equal(new[] { c2.Id, c3.Id, c1.Id }, _project.Main.ClipIds);
        _history.Undo();
        Assert.Equal(new[] { c1.Id, c2.Id, c3.Id }, _project.Main.ClipIds);
        _history.Redo();
        Assert.Equal(new[] { c2.Id, c3.Id, c1.Id }, _project.Main.ClipIds);
    }

    [Fact]
    public async Task AddMedia_Undo_RemovesNewClipsAndNewMedia_RedoRestores()
    {
        using var temp = new TempDirectory();
        MediaItem existing = _project.AddMediaItem(temp.CreateDummy("old.png"), MediaType.Image, 0, 1, 1);
        Clip old = _project.AddToMain(existing);
        var service = new MediaImportService(new FakeMediaInfoProvider());

        ImportResult result = await service.ImportToMainAsync(_project,
            new[] { temp.CreateDummy("new.mp4"), existing.FilePath });
        _history.Push(new AddClipsCommand(_project, result.AddedClips, result.AddedMediaItems));
        Assert.Equal(3, _project.Main.Count);
        Assert.Equal(2, _project.MediaItems.Count);

        _history.Undo();
        Assert.Equal(new[] { old.Id }, _project.Main.ClipIds);
        Assert.Single(_project.MediaItems);           // 새로 등록된 원본만 빠짐
        Assert.Same(existing, _project.MediaItems[0]);

        _history.Redo();
        Assert.Equal(3, _project.Main.Count);
        Assert.Equal(2, _project.MediaItems.Count);
        Assert.Equal(result.AddedClips.Select(c => c.Id), _project.Main.ClipIds.Skip(1));
    }

    [Fact]
    public void NewAction_ClearsRedo()
    {
        var (clip, _) = AddVideo();
        _history.Execute(new TrimClipCommand(_project, clip.Id, 1, 9));
        _history.Undo();
        Assert.True(_history.CanRedo);

        _history.Execute(new TrimClipCommand(_project, clip.Id, 2, 9));
        Assert.False(_history.CanRedo);
        Assert.Equal("다듬기", _history.UndoName);
    }

    [Fact]
    public void ClipIdsAfterRemove_AreNotReusedByNewClips()
    {
        var (clip, media) = AddVideo();
        var split = new SplitClipCommand(_project, clip.Id, 5);
        _history.Execute(split);
        _history.Undo();

        Clip another = _project.AddToMain(media);

        Assert.NotEqual(split.SecondClip!.Id, another.Id);
        _history.Redo(); // 되살린 Clip과 Id가 겹치지 않아야 한다
        Assert.Equal(3, _project.Clips.Count);
    }

    [Fact]
    public void SplitAndTrim_SurviveSaveAndLoad()
    {
        using var temp = new TempDirectory();
        var (clip, _) = AddVideo();
        _history.Execute(new TrimClipCommand(_project, clip.Id, 1, 9));
        var split = new SplitClipCommand(_project, clip.Id, FrameTime.Snap(4.98, 30));
        _history.Execute(split);

        var serializer = new FilmCreatorProjectSerializer();
        string path = temp.File("edited.filmcreator");
        serializer.Save(_project, path);
        Project loaded = serializer.Load(path).Project;

        Assert.Equal(_project.Main.ClipIds, loaded.Main.ClipIds);
        Assert.Single(loaded.MediaItems);
        Assert.Equal(30, loaded.MediaItems[0].FrameRate);
        Assert.Equal(1, loaded.GetClip(clip.Id)!.InTime);
        Assert.Equal(clip.OutTime, loaded.GetClip(clip.Id)!.OutTime);
        Assert.Equal(9, loaded.GetClip(split.SecondClip!.Id)!.OutTime);
        Assert.Equal(_project.GetMainDuration(), loaded.GetMainDuration(), 9);
    }

    [Fact]
    public void Session_NewAndOpen_ClearHistory()
    {
        using var temp = new TempDirectory();
        var session = new ProjectSession(new FilmCreatorProjectSerializer());
        MediaItem media = session.Project.AddMediaItem(@"C:\m\v.mp4", MediaType.Video, 10, 1, 1, 30);
        Clip clip = session.Project.AddToMain(media);
        session.History.Execute(new TrimClipCommand(session.Project, clip.Id, 1, 9));
        string path = session.SaveAs(temp.File("h"));
        Assert.True(session.History.CanUndo);

        session.Open(path);
        Assert.False(session.History.CanUndo);

        session.History.Execute(new TrimClipCommand(session.Project, clip.Id, 2, 9));
        session.New();
        Assert.False(session.History.CanUndo);
    }

    [Fact]
    public void OldProjectFileWithoutFrameRate_LoadsWithZeroFrameRate()
    {
        using var temp = new TempDirectory();
        string path = temp.File("old.filmcreator");
        File.WriteAllText(path, """
            { "format": "FilmCreator.Project", "formatVersion": 1, "name": "old",
              "mediaItems": [ { "id": 1, "filePath": "C:\\m\\v.mp4", "mediaType": "Video", "duration": 10, "width": 1, "height": 1 } ],
              "clips": [ { "id": 1, "mediaItemId": 1, "duration": 0, "inTime": 0, "outTime": 0, "speed": 1 } ],
              "tracks": [ { "kind": "Main", "clipIds": [ 1 ] } ] }
            """);

        ProjectLoadResult result = new FilmCreatorProjectSerializer().Load(path);

        Assert.Empty(result.Warnings);
        Assert.Equal(0, result.Project.MediaItems[0].FrameRate);
    }
}
