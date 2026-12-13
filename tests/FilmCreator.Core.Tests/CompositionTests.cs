using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Serialization;
namespace FilmCreator.Core.Tests;

public sealed class CompositionTests
{
    static Project Photos()
    {
        var p=new Project();var a=p.AddMediaItem("color:red",MediaType.Image,0,640,360);var b=p.AddMediaItem("color:blue",MediaType.Image,0,640,360);p.AddToMain(a);p.AddToMain(b);return p;
    }
    [Fact] public void Transition_OverlapsInsteadOfAddingTime()
    {
        var p=Photos();p.GetMainClips()[1].Style.Transition=TransitionKind.Fade;
        var timeline=Timeline.Build(p);Assert.Equal(5.5,timeline[1].Start);Assert.Equal(12.5,p.GetMainDuration());
    }
    [Fact] public void ShortTransitions_ClampAndAvoidTripleOverlap()
    {
        var p=Photos();p.GetMainClips()[0].Duration=0.4;p.GetMainClips()[1].Duration=0.2;p.GetMainClips()[1].Style.Transition=TransitionKind.WipeLeft;p.GetMainClips()[1].Style.TransitionSeconds=20;
        Assert.Equal(0.1,Timeline.Build(p)[1].Overlap,8);Assert.Equal(0.5,p.GetMainDuration(),8);
    }
    [Fact] public void Composition_RoundTripsAllTracksAndText()
    {
        var p=Photos();var first=p.GetMainClips()[0];first.Style=new(){Rotation=90,Effect=VisualEffect.Sepia,Volume=.4,Muted=true,PanZoom=true,FadeIn=1,Transition=TransitionKind.Fade};
        var a=p.AddMediaItem("sound.wav",MediaType.Audio,20,0,0);var c=p.CreateClip(a);c.InTime=2;c.OutTime=8;c.Style.StartTime=3;p.AppendClipReference(p.GetOrAddTrack(TrackKind.Narration),c.Id);
        p.Titles.Add(new(){Text="한글 자막\n둘째 줄",Start=1,Duration=3,Color="#FFAACC",Motion=TextMotion.Scroll});p.Settings=new(){StandardAspect=true,Emphasis=AudioEmphasis.Narration};
        var q=FilmCreatorProjectSerializer.Deserialize(FilmCreatorProjectSerializer.Serialize(p));
        Assert.Equal(FilmCreatorProjectSerializer.Serialize(p),FilmCreatorProjectSerializer.Serialize(q));
    }
    [Fact] public void V1_LoadsWithNewDefaults()
    {
        using var temp=new TempDirectory();string file=temp.File("old.filmcreator");File.WriteAllText(file,"{\"format\":\"FilmCreator.Project\",\"formatVersion\":1,\"tracks\":[{\"kind\":\"Main\",\"clipIds\":[]}]}" );
        var p=new FilmCreatorProjectSerializer().Load(file).Project;Assert.False(p.Settings.StandardAspect);Assert.Empty(p.Titles);
    }
    [Fact] public void SavePoint_IsCleanAfterUndoAndDirtyAfterBranch()
    {
        using var temp=new TempDirectory();var s=new ProjectSession(new FilmCreatorProjectSerializer());s.Edit("추가",p=>{var m=p.AddMediaItem("color:red",MediaType.Image,0,640,360);p.AddToMain(m);});s.SaveAs(temp.File("saved"));Assert.False(s.IsDirty);
        s.Edit("길이",p=>p.GetMainClips()[0].Duration=3);Assert.True(s.IsDirty);s.History.Undo();Assert.False(s.IsDirty);s.History.Redo();Assert.True(s.IsDirty);s.History.Undo();s.Edit("다른 길이",p=>p.GetMainClips()[0].Duration=4);Assert.False(s.History.CanRedo);
    }
    [Fact] public void SnapshotEdits_UndoEarlierCommandsAgainstRestoredProject()
    {
        var s=new ProjectSession(new FilmCreatorProjectSerializer());s.Edit("추가",p=>{var m=p.AddMediaItem("color:red",MediaType.Image,0,10,10);p.AddToMain(m);});s.Edit("길이",p=>p.GetMainClips()[0].Duration=4);s.History.Undo();s.History.Undo();Assert.Empty(s.Project.Clips);s.History.Redo();s.History.Redo();Assert.Equal(4,s.Project.GetMainDuration());
    }
    [Fact] public void FailedEdit_RollsBackWithoutHistoryEntry()
    {
        var s=new ProjectSession(new FilmCreatorProjectSerializer());Assert.Throws<InvalidOperationException>(()=>s.Edit("실패",p=>{p.Name="broken";throw new InvalidOperationException();}));Assert.Equal(Project.DefaultName,s.Project.Name);Assert.False(s.History.CanUndo);
    }
    [Fact] public void Recovery_IsAtomicAndSeparatePerSession()
    {
        using var temp=new TempDirectory();var a=new AutoSaveStore(temp.Path);var b=new AutoSaveStore(temp.Path);a.Save(Photos(),"original.filmcreator");b.Save(new Project(),null);Assert.Equal(2,a.Candidates().Count());var r=AutoSaveStore.Read(a.PathForSession);Assert.Equal("original.filmcreator",r.OriginalPath);Assert.Equal(2,FilmCreatorProjectSerializer.Deserialize(r.ProjectJson).Main.Count);a.Clear();Assert.Single(b.Candidates());
    }
    [Fact] public void InvalidRenderSettings_AreRejected()
    {
        var p=Photos();p.GetMainClips()[0].Style.Volume=double.NaN;Assert.Throws<InvalidOperationException>(()=>Timeline.Validate(p));Assert.Throws<InvalidOperationException>(()=>new ExportProfile(641,360).Validate());
    }
    [Fact] public void AudioEmphasis_LowersOtherKindsOnly()
    {
        var p=Photos();p.Settings.Emphasis=AudioEmphasis.Narration;p.Settings.BackgroundGain=.2;Assert.Equal(1,MovieRenderer.Gain(p,AudioEmphasis.Narration));Assert.Equal(.2,MovieRenderer.Gain(p,AudioEmphasis.Video));Assert.Equal(.2,MovieRenderer.Gain(p,AudioEmphasis.Music));
    }
    [Fact] public void Wlmp_ImportsOrderedClipsAndOffsetAudio()
    {
        using var t=new TempDirectory();string file=t.File("sample.wlmp");File.WriteAllText(file,"""
        <Project name="legacy"><MediaItems><MediaItem id="4" filePath="photo.png" mediaItemType="2" duration="0" arWidth="640" arHeight="360"/><MediaItem id="8" filePath="tone.wav" mediaItemType="3" duration="10"/></MediaItems><Extents><ImageClip extentID="5" mediaItemID="4" duration="7"/><AudioClip extentID="7" mediaItemID="8" inTime="2" outTime="8" speed="2" gapBefore="3"/><ExtentSelector extentID="1"><ExtentRefs><ExtentRef id="5"/></ExtentRefs></ExtentSelector><ExtentSelector extentID="2"><ExtentRefs><ExtentRef id="7"/></ExtentRefs></ExtentSelector></Extents><BoundPlaceholders><BoundPlaceholder placeholderID="Main" extentID="1"/><BoundPlaceholder placeholderID="SoundTrack" extentID="2"/></BoundPlaceholders></Project>
        """);var r=WlmpImporter.Load(file);Assert.Single(r.Project.Main.ClipIds);var audio=r.Project.GetClip(r.Project.GetTrack(TrackKind.SoundTrack)!.ClipIds[0])!;Assert.Equal(3,audio.Style.StartTime);Assert.Equal(3,audio.GetProjectDuration(r.Project.GetMediaItem(audio.MediaItemId)));Assert.NotEmpty(r.Warnings);
    }
    [Fact] public void Split_PreservesEffectsAndPlacesFadesAtOuterEnds()
    {
        var p=new Project();var c=p.AddToMain(p.AddMediaItem("test.mp4",MediaType.Video,10,640,360));c.Style.Effect=VisualEffect.Sepia;c.Style.FadeIn=1;c.Style.FadeOut=2;c.Style.Transition=TransitionKind.Fade;
        var split=new FilmCreator.Core.Services.Editing.SplitClipCommand(p,c.Id,5);split.Do();Assert.Equal(0,c.Style.FadeOut);Assert.Equal(0,split.SecondClip!.Style.FadeIn);Assert.Equal(VisualEffect.Sepia,split.SecondClip.Style.Effect);Assert.Equal(TransitionKind.None,split.SecondClip.Style.Transition);split.Undo();Assert.Equal(2,c.Style.FadeOut);
    }
    [Fact] public void Wlmp_DtdIsRejected()
    {
        using var t=new TempDirectory();string file=t.File("bad.wlmp");File.WriteAllText(file,"<!DOCTYPE Project [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><Project>&x;</Project>");Assert.ThrowsAny<Exception>(()=>WlmpImporter.Load(file));
    }
}
