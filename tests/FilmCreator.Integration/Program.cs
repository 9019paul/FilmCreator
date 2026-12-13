using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FilmCreator.App.Services;
using FilmCreator.App.ViewModels;
using FilmCreator.App.Views;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Serialization;

internal static class Program
{
    static readonly List<string> checks=new();
    static void Check(bool condition,string name){if(!condition)throw new InvalidOperationException("FAIL: "+name);checks.Add(name);Console.WriteLine("PASS "+name);}
    [STAThread] public static int Main(string[] args)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async(_,_)=>{try{await Run(args);app.Shutdown(0);}catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}};
        return app.Run();
    }
    static void Png(string filename,Color color)
    {
        var v=new DrawingVisual();using(var d=v.RenderOpen())d.DrawRectangle(new SolidColorBrush(color),null,new Rect(0,0,640,360));var b=new RenderTargetBitmap(640,360,96,96,PixelFormats.Pbgra32);b.Render(v);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(b));using var stream=File.Create(filename);enc.Save(stream);
    }
    static async Task Run(string[] args)
    {
        string root=Path.GetFullPath(args[0]);string work=args.Length>1?Path.GetFullPath(args[1]):Path.Combine(root,"artifacts","integration");Directory.CreateDirectory(work);
        Environment.SetEnvironmentVariable("FILMCREATOR_DATA_DIR",Path.Combine(work,"app-data"));
        var runner=new FfmpegRunner(Path.Combine(root,"tools","ffmpeg.exe"));var renderer=new MovieRenderer(runner);
        // Instantiate and lay out WPF controls without showing or automating a window.
        var session=new ProjectSession(new FilmCreatorProjectSerializer());var preview=new PreviewViewModel(new WpfMediaPlaybackEngine());var vm=new MainViewModel(session,new MediaImportService(new WindowsMediaInfoProvider()),new SilentDialogs(),new ThumbnailService(),preview);
        var window=new MainWindow(vm);window.Measure(new Size(1200,740));window.Arrange(new Rect(0,0,1200,740));Check(vm.ExportCommand is not null&&vm.PropertiesCommand is not null&&window.FindName("StoryboardList") is not null,"WPF XAML and studio commands construct without showing a window");
        var content=(FrameworkElement)window.Content;content.Measure(new Size(1200,740));content.Arrange(new Rect(0,0,1200,740));content.UpdateLayout();var layout=new RenderTargetBitmap(1200,740,96,96,PixelFormats.Pbgra32);var background=new DrawingVisual();using(var context=background.RenderOpen())context.DrawRectangle(Brushes.White,null,new Rect(0,0,1200,740));layout.Render(background);layout.Render(content);var layoutEncoder=new PngBitmapEncoder();layoutEncoder.Frames.Add(BitmapFrame.Create(layout));using(var layoutStream=File.Create(Path.Combine(work,"app-layout.png")))layoutEncoder.Save(layoutStream);window.Close();
        string red=Path.Combine(work,"red.png"),blue=Path.Combine(work,"blue.png");Png(red,Colors.Red);Png(blue,Colors.Blue);
        await vm.AddFilesAsync([red,blue]);vm.SelectionIds.Clear();vm.SelectionIds.AddRange(session.Project.Main.ClipIds);vm.CopyCommand.Execute(null);vm.PasteCommand.Execute(null);Check(session.Project.Main.Count==4,"Multiple clip copy and paste commands");vm.UndoCommand.Execute(null);Check(session.Project.Main.Count==2,"Paste undo restores original storyboard");vm.SelectionIds.Clear();vm.SelectionIds.AddRange(session.Project.Main.ClipIds);vm.DeleteCommand.Execute(null);Check(session.Project.Main.Count==0,"Multiple clip delete command");vm.UndoCommand.Execute(null);Check(session.Project.Main.Count==2,"Delete undo restores both clips");
        string tone=Path.Combine(work,"tone.wav"),video=Path.Combine(work,"video.mp4");
        await runner.RunAsync(["-hide_banner","-loglevel","error","-y","-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=4",tone]);
        await runner.RunAsync(["-hide_banner","-loglevel","error","-y","-f","lavfi","-i","testsrc2=size=640x360:rate=30:duration=4","-f","lavfi","-i","sine=frequency=880:sample_rate=48000:duration=4","-c:v","libx264","-pix_fmt","yuv420p","-c:a","aac",video]);
        // The default Movie Maker surface and the expandable editor share a project.
        Check(window.FindName("TrackDisplay") is PrecisionTimeline && window.FindName("PrecisionPanel") is System.Windows.Controls.Expander { IsExpanded:false },
            "Precision timeline is present and collapsed by default");
        var layered=new Project("합성 검증");
        var first=layered.AddToMain(layered.AddMediaItem(blue,MediaType.Image,0,640,360)); first.Duration=1;
        var main=layered.AddToMain(layered.AddMediaItem(video,MediaType.Video,4,640,360,30));main.OutTime=1;
        main.Style.Layer=new PictureLayer(red,.25,.25,.25);
        var voice=layered.CreateClip(layered.AddMediaItem(tone,MediaType.Audio,4,0,0),.1,.15,1);
        voice.Style.AnchorClipId=main.Id; voice.Style.PitchSemitones=3;
        layered.AppendClipReference(layered.GetOrAddTrack(TrackKind.Narration),voice.Id);
        var saved=new FilmCreatorProjectSerializer();
        string projectFile=Path.Combine(work,"precision.filmcreator");saved.Save(layered,projectFile);
        var reopened=saved.Load(projectFile).Project;
        Check(reopened.GetClip(main.Id)!.Style.Layer==main.Style.Layer && reopened.GetClip(voice.Id)!.Style.PitchSemitones==3,"Position, layer and dialogue pitch survive save/reopen");
        reopened.Main.Move(1,0);
        Check(Timeline.AudioStart(reopened,reopened.GetClip(voice.Id)!)==0,"Dialogue follows its storyboard card");
        var profileSmall=new ExportProfile(320,180,30,1200,128);
        string rangeFile=Path.Combine(work,"region.mp4"),fullFile=Path.Combine(work,"layered.mp4");
        await renderer.RenderAsync(layered,profileSmall,[],rangeFile,start:1.2,duration:.3);
        await renderer.RenderAsync(layered,profileSmall,[],fullFile);
        async Task<byte[]> ReadPixels(string path,string at){
            string raw=Path.Combine(work,"precision-frame.rgb");
            await runner.RunAsync(["-loglevel","error","-y","-ss",at,"-i",path,"-frames:v","1","-pix_fmt","rgb24","-f","rawvideo",raw]);
            return File.ReadAllBytes(raw);
        }
        var partialPixels=await ReadPixels(rangeFile,"0.1");var fullPixels=await ReadPixels(fullFile,"1.3");
        int sample=(60*320+100)*3;
        Check(partialPixels[sample]>210 && partialPixels[sample+1]<45 && fullPixels[sample]>210 && fullPixels[sample+1]<45,"Selected region and full MP4 show the same placed foreground");
        Check((await runner.RunAsync(["-hide_banner","-i",rangeFile],allowFailure:true)).Contains("00:00:00.30"),"Region preview is 0.30 seconds");
        string actor=Path.Combine(work,"green-actor.png");
        await runner.RunAsync(["-loglevel","error","-y","-f","lavfi","-i","color=c=0x00ff00:s=80x80,drawbox=x=20:y=20:w=40:h=40:color=red:t=fill","-frames:v","1",actor]);
        main.Style.Layer=new PictureLayer(actor,0,0,.25,"#00FF00",0,.5,0,.5);
        string keyedFile=Path.Combine(work,"moving-key.mp4");
        await renderer.RenderAsync(layered,profileSmall,[],keyedFile,start:1.6,duration:.2);
        var keyedPixels=await ReadPixels(keyedFile,"0.05");
        main.Style.Layer=null;
        string baseline=Path.Combine(work,"moving-base.mp4");
        await renderer.RenderAsync(layered,profileSmall,[],baseline,start:1.6,duration:.2);
        var basePixels=await ReadPixels(baseline,"0.05");
        int subject=(40*320+200)*3,screen=(7*320+168)*3;
        Check(keyedPixels[subject]>185 && keyedPixels[subject+1]<70 && Enumerable.Range(0,3).All(ch=>Math.Abs(keyedPixels[screen+ch]-basePixels[screen+ch])<36),
            "FilmCraft worker outputs a moved subject with transparent green over moving footage");
        var shortClip=layered.AddToMain(layered.GetMediaItem(main.MediaItemId)!); shortClip.OutTime=1d/30;
        Timeline.Validate(layered);Check(true,"One-frame video and 50 ms dialogue validate");
        var audioInfo=await new WindowsMediaInfoProvider().ProbeAsync(tone,MediaType.Audio);var videoInfo=await new WindowsMediaInfoProvider().ProbeAsync(video,MediaType.Video);
        Check(Math.Abs(audioInfo.Duration-4)<.05,"Windows audio metadata provider reads WAV duration");
        Check(Math.Abs(videoInfo.Duration-4)<.05 && videoInfo.FrameRate>0,"Windows video metadata provider reads duration and frame rate");
        var project=new Project("검증");var r=project.AddToMain(project.AddMediaItem(red,MediaType.Image,0,640,360));r.Duration=2;
        var b=project.AddToMain(project.AddMediaItem(blue,MediaType.Image,0,640,360));b.Duration=2;b.Style.Transition=TransitionKind.Fade;b.Style.TransitionSeconds=.5;
        var a=project.CreateClip(project.AddMediaItem(tone,MediaType.Audio,4,0,0));a.OutTime=1.5;a.Style.StartTime=1;a.Style.FadeIn=.1;a.Style.FadeOut=.2;project.AppendClipReference(project.GetOrAddTrack(TrackKind.SoundTrack),a.Id);
        var caption=new TextOverlay{Text="한글 자막 검증",Start=.3,Duration=1,X=.1,Y=.7,FontSize=40};project.Titles.Add(caption);
        var profile=new ExportProfile(640,360,30,1800,128);var text=project.Titles.Select(t=>TextRasterizer.Render(t,profile,work)).ToList();
        string output=Path.Combine(work,"transition-text-audio.mp4");await renderer.RenderAsync(project,profile,text,output);
        string probe=await runner.RunAsync(["-hide_banner","-i",output],allowFailure:true);Check(probe.Contains("640x360")&&probe.Contains("Audio:"),"MP4 contains H.264 video and AAC sound at requested size");
        Check(probe.Contains("00:00:03.50"),"2s + 2s with 0.5s overlap produces 3.50s movie");
        string mixed=Path.Combine(work,"mixed.rgb");await runner.RunAsync(["-hide_banner","-loglevel","error","-y","-ss","1.75","-i",output,"-frames:v","1","-pix_fmt","rgb24","-f","rawvideo",mixed]);var rgb=File.ReadAllBytes(mixed);int middle=(180*640+320)*3;Check(rgb[middle]>50&&rgb[middle+2]>50&&rgb[middle+1]<40,"Crossfade middle frame contains both red and blue");
        string textImage=Path.Combine(work,"caption.png");await runner.RunAsync(["-hide_banner","-loglevel","error","-y","-ss","0.7","-i",output,"-frames:v","1",textImage]);
        var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;image.UriSource=new Uri(textImage);image.EndInit();var pixels=new byte[image.PixelHeight*image.PixelWidth*4];var rgba=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);rgba.CopyPixels(pixels,image.PixelWidth*4,0);int whites=0;for(int y=250;y<340;y++)for(int x=50;x<590;x++){int pos=(y*640+x)*4;if(pixels[pos]>150&&pixels[pos+1]>150&&pixels[pos+2]>150)whites++;}Check(whites>100,"Rendered Korean caption appears in encoded frame");
        string pcm=Path.Combine(work,"audio.pcm");await runner.RunAsync(["-hide_banner","-loglevel","error","-y","-i",output,"-vn","-ar","8000","-ac","1","-f","s16le",pcm]);var samples=File.ReadAllBytes(pcm);double Rms(double start,double duration){int from=(int)(start*8000),to=Math.Min(samples.Length/2,(int)((start+duration)*8000));double sum=0;for(int i=from;i<to;i++){short v=BitConverter.ToInt16(samples,i*2);sum+=(double)v*v;}return Math.Sqrt(sum/Math.Max(1,to-from));}Check(Rms(.2,.3)<20&&Rms(1.3,.3)>100,"Music delay is silent before 1s and audible after start");
        var moving=new Project();var vclip=moving.AddToMain(moving.AddMediaItem(video,MediaType.Video,4,640,360,30));vclip.InTime=1;vclip.OutTime=3;vclip.Speed=2;vclip.Style.Rotation=90;vclip.Style.Effect=VisualEffect.Grayscale;vclip.Style.Volume=.4;
        var last=moving.AddToMain(moving.AddMediaItem(red,MediaType.Image,0,640,360));last.Duration=1;last.Style.PanZoom=true;last.Style.Transition=TransitionKind.WipeLeft;last.Style.TransitionSeconds=.2;last.Style.Brightness=.1;
        var scroll=new TextOverlay{Text="크레딧\n제작 확인",Start=.1,Duration=1.5,Motion=TextMotion.Scroll};moving.Titles.Add(scroll);string rotated=Path.Combine(work,"trim-speed-effects.mp4");await renderer.RenderAsync(moving,profile,[TextRasterizer.Render(scroll,profile,work)],rotated);
        Check((await runner.RunAsync(["-hide_banner","-i",rotated],allowFailure:true)).Contains("00:00:01.80"),"Trim + 2x speed, rotation, grayscale, pan/zoom, wipe and scrolling credits encode");
        string fadeMovie=Path.Combine(work,"fade-slide.mp4");last.Style.Transition=TransitionKind.SlideLeft;last.Style.Effect=VisualEffect.Sepia;scroll.Motion=TextMotion.Fade;await renderer.RenderAsync(moving,profile,[TextRasterizer.Render(scroll,profile,work)],fadeMovie);Check(File.Exists(fadeMovie),"Slide transition, sepia and text fade encode");
        last.Style.Effect=VisualEffect.Blur;last.Style.Transition=TransitionKind.None;await renderer.RenderAsync(moving,new ExportProfile(640,480,24,1200,96),[],Path.Combine(work,"standard-blur.mp4"));Check(true,"4:3, blur and no-transition concatenation encode");
        string protectedOutput=Path.Combine(work,"cancel.mp4");File.WriteAllText(protectedOutput,"KEEP");using(var cts=new CancellationTokenSource()){var progress=new CallbackProgress(n=>cts.Cancel());try{await renderer.RenderAsync(project,profile,text,protectedOutput,progress,cts.Token);throw new Exception("Cancellation was not observed");}catch(OperationCanceledException){Check(File.ReadAllText(protectedOutput)=="KEEP","Cancellation preserves existing output file");}}
        Check(!Directory.EnumerateDirectories(work,".filmcreator-render-*").Any(),"Render temporary folders cleaned after success and cancellation");
        await CheckUltraKey(runner, renderer, work);
        // Import real historical samples when available; no original program is launched.
        string legacy=@"C:\Tools\FilmCreator-WLMP-Tests\projects";int imports=0;
        var expectedLengths = new Dictionary<string,double> { ["01-image"]=7,["02-two-images"]=14,["03-duration"]=18,["04-title-caption"]=21,["04a-title-only"]=21,["05-music"]=14,["05a-music-offset"]=14,["06-crossfade"]=12.5,["07-video"]=10,["08-trim"]=6,["08a-trim-roundtrip"]=6,["09-split"]=10,["09a-undo-split"]=10,["09b-redo-split"]=10,["10-speed"]=5,["10a-speed-roundtrip"]=5,["10b-trim-speed"]=3 };
        if(Directory.Exists(legacy))foreach(string file in Directory.GetFiles(legacy,"*.wlmp")){var loaded=WlmpImporter.Load(file);double expected=expectedLengths[Path.GetFileNameWithoutExtension(file)];Check(loaded.Project.Main.Count>0 && Math.Abs(loaded.Project.GetMainDuration()-expected)<0.04,"WLMP import and duration: "+Path.GetFileName(file));imports++;}
        File.WriteAllText(Path.Combine(work,"results.json"),JsonSerializer.Serialize(new{passed=checks.Count,checks,legacySamples=imports,computerUse=false,microphoneHardwareTested=false},new JsonSerializerOptions{WriteIndented=true}));
    }

    static async Task CheckUltraKey(FfmpegRunner runner, MovieRenderer renderer, string work)
    {
        string source = Path.Combine(work, "초록 배경 원본.mp4");
        string background = Path.Combine(work, "교체 배경.png");
        Png(background, Colors.Blue);
        var profile = new ExportProfile(320, 180, 30);
        await runner.RunAsync([
            "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi",
            "-i", "color=c=0x00CC33:s=320x240:r=30:d=2,drawbox=x=120:y=80:w=80:h=80:c=red:t=fill",
            "-f", "lavfi", "-i", "sine=frequency=880:sample_rate=48000:duration=2",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", source
        ]);

        var project = new Project();
        var clip = project.AddToMain(project.AddMediaItem(source, MediaType.Video, 2, 320, 240, 30));
        clip.InTime = 0.3;
        clip.OutTime = 1.7;
        clip.Speed = 1.5;
        clip.Style.UltraKey = new(background, UltraKeySettings.DefaultKeyColor);
        project = FilmCreatorProjectSerializer.Deserialize(FilmCreatorProjectSerializer.Serialize(project));
        Check(project.GetMainClips()[0].Style.UltraKey == clip.Style.UltraKey, "Ultra Key settings survive project save/load");
        Check(Timeline.UsesUltraKeyBackground(project, background), "Ultra Key background is protected from overwrite");

        string output = Path.Combine(work, "ultra-key-video.mp4");
        await renderer.RenderAsync(project, profile, [], output);
        string probe = await runner.RunAsync(["-hide_banner", "-i", output], allowFailure: true);
        Check(probe.Contains("00:00:00.94") || probe.Contains("00:00:00.93"), "Ultra Key preserves trimmed and retimed clip length");
        string audio = Path.Combine(work, "ultra-key-audio.pcm");
        await runner.RunAsync(["-hide_banner", "-loglevel", "error", "-y", "-i", output, "-vn", "-ar", "8000", "-ac", "1", "-f", "s16le", audio]);
        Check(File.ReadAllBytes(audio).Where((_, i) => i % 2 == 1).Any(sample => sample is > 4 and < 252),
            "Ultra Key preserves audible source audio");
        await CheckFrame(output, "0.4");

        string photo = Path.Combine(work, "ultra-key-input.png");
        await runner.RunAsync(["-hide_banner", "-loglevel", "error", "-y", "-i", source, "-frames:v", "1", photo]);
        var photoProject = new Project();
        var still = photoProject.AddToMain(photoProject.AddMediaItem(photo, MediaType.Image, 0, 320, 240));
        still.Style.UltraKey = clip.Style.UltraKey;
        still.Duration = 0.13;
        string stillOutput = Path.Combine(work, "ultra-key-photo.mp4");
        await renderer.RenderAsync(photoProject, profile, [], stillOutput);
        await CheckFrame(stillOutput, "0");

        string protectedOutput = Path.Combine(work, "ultra-key-cancel.mp4");
        File.WriteAllText(protectedOutput, "KEEP");
        still.Duration = 10;
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            await renderer.RenderAsync(photoProject, profile, [], protectedOutput,
                new CallbackProgress(_ => cancel.Cancel()), cancel.Token);
            throw new Exception("Ultra Key cancellation was not observed");
        }
        catch (OperationCanceledException)
        {
            Check(File.ReadAllText(protectedOutput) == "KEEP" &&
                !Directory.EnumerateDirectories(work, ".filmcreator-render-*").Any(),
                "Ultra Key cancellation preserves the old output and removes temporary files");
        }

        async Task CheckFrame(string path, string position)
        {
            string raw = Path.Combine(work, "ultra-key-frame.rgb");
            await runner.RunAsync(["-hide_banner", "-loglevel", "error", "-y", "-ss", position,
                "-i", path, "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", raw]);
            var pixels = File.ReadAllBytes(raw);
            int screen = (90 * 320 + 60) * 3;
            int subject = (90 * 320 + 160) * 3;
            Check(pixels[2] > 200 && pixels[screen + 2] > 200 && pixels[screen + 1] < 40 &&
                pixels[subject] > 200 && pixels[subject + 2] < 40,
                "FilmCraft Ultra Key replaces green and letterbox padding while preserving red in " + Path.GetFileName(path));
        }
    }

    sealed class CallbackProgress(Action<double> callback):IProgress<double>{public void Report(double value)=>callback(value);}
    sealed class SilentDialogs:IDialogService
    {
        public IReadOnlyList<string> ShowAddMediaDialog()=>[];public string? ShowOpenProjectDialog(string extension)=>null;public string? ShowSaveProjectDialog(string extension,string suggestedName,string? initialDirectory)=>null;public SaveChangesChoice AskSaveChanges(string projectName)=>SaveChangesChoice.Discard;public void ShowError(string message)=>throw new Exception(message);public void ShowWarning(string message){}
    }
}
