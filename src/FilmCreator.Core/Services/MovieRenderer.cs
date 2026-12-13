using System.Diagnostics;
using System.Globalization;
using System.Text;
using FilmCreator.Core.Models;
namespace FilmCreator.Core.Services;

public sealed record ExportProfile(int Width=1280,int Height=720,int Fps=30,int VideoKbps=6000,int AudioKbps=192)
{
    public void Validate() { if(Width<160||Width>3840||Height<120||Height>2160||Width%2!=0||Height%2!=0||Fps<1||Fps>60||VideoKbps<100||VideoKbps>100000||AudioKbps<32||AudioKbps>512) throw new InvalidOperationException("해상도는 짝수(최대 3840×2160), 프레임 1~60, 영상 100~100000kbps, 소리 32~512kbps 범위로 입력하세요."); }
}
public sealed record RenderedText(TextOverlay Overlay,string ImagePath);

public sealed class FfmpegRunner(string executable)
{
    public string Executable => executable;
    public async Task<string> RunAsync(IEnumerable<string> arguments,CancellationToken token=default,Action<double>? seconds=null,bool allowFailure=false)
    {
        var start=new ProcessStartInfo(executable) {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in arguments) start.ArgumentList.Add(arg);
        using var process=new Process {StartInfo=start};
        process.Start();
        using var registration=token.Register(()=> {try {if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){} });
        var error=process.StandardError.ReadToEndAsync();
        var output=Task.Run(async()=> { while(await process.StandardOutput.ReadLineAsync() is {} line) { if(line.StartsWith("out_time_us=") && double.TryParse(line[12..],CultureInfo.InvariantCulture,out var n))seconds?.Invoke(n/1_000_000); } });
        await process.WaitForExitAsync(CancellationToken.None);
        await output;
        var detail=await error; token.ThrowIfCancellationRequested();
        if(process.ExitCode!=0 && !allowFailure) throw new InvalidOperationException("영상 처리 실패: "+detail[^Math.Min(3500,detail.Length)..]);
        return detail;
    }
    public async Task<bool> HasAudioAsync(string filename,CancellationToken token) =>
        (await RunAsync(["-hide_banner","-i",filename],token,allowFailure:true)).Contains("Audio:",StringComparison.Ordinal);
}

public sealed class MovieRenderer(FfmpegRunner runner)
{
    static string N(double v)=>v.ToString("0.########",CultureInfo.InvariantCulture);
    static void Add(List<string> args,params string[] values)=>args.AddRange(values);
    static string Tempo(double speed)
    {
        var list=new List<string>(); while(speed>2) {list.Add("atempo=2");speed/=2;} while(speed<0.5){list.Add("atempo=0.5");speed/=0.5;}list.Add("atempo="+N(speed)); return string.Join(",",list);
    }
    static string Audio(Clip c,double duration,double gain=1)
    {
        var s=c.Style; var b=new StringBuilder("aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts=stereo,"+Tempo(c.Speed));
        if (s.PitchSemitones != 0)
            b.Append(",rubberband=pitch=" + N(Math.Pow(2, s.PitchSemitones / 12)));
        b.Append(",volume="+N(s.Muted?0:s.Volume*gain));
        if(s.FadeIn>0)b.Append(",afade=t=in:st=0:d="+N(s.FadeIn));
        if(s.FadeOut>0)b.Append(",afade=t=out:st="+N(Math.Max(0,duration-s.FadeOut))+":d="+N(s.FadeOut));
        b.Append(",aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,apad,atrim=duration="+N(duration));return b.ToString();
    }
    public static double Gain(Project p,AudioEmphasis track) => p.Settings.Emphasis==AudioEmphasis.None||p.Settings.Emphasis==track?1:p.Settings.BackgroundGain;

    public async Task RenderAsync(Project project,ExportProfile profile,IReadOnlyList<RenderedText> texts,string destination,IProgress<double>? progress=null,CancellationToken token=default, double start=0, double? duration=null)
    {
        Timeline.Validate(project); profile.Validate();
        var timeline = Timeline.Build(project);
        double end = Math.Min(timeline[^1].End, start + (duration ?? timeline[^1].End));
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || start >= end)
            throw new InvalidOperationException("미리볼 시간 범위를 확인하세요.");
        var entries = timeline.Where(e => e.End > start && e.Start < end).ToList();
        // For a seek inside a simple scene, decode the requested media interval directly.
        // Effects that depend on elapsed scene time still run from their original boundary.
        if(entries.Count==1 && start>entries[0].Start && !entries[0].Clip.Style.PanZoom
            && entries[0].Clip.Style.FadeIn==0 && entries[0].Clip.Style.FadeOut==0 && entries[0].Clip.Style.PitchSemitones==0)
        {
            var old=entries[0]; double skipped=start-old.Start;
            var c=old.Clip;
            var slice=new Clip(c.Id,c.MediaItemId,c.Duration,c.InTime+skipped*c.Speed,c.OutTime,c.Speed){Style=c.Style.Copy()};
            if(slice.Style.Layer is {} layer)slice.Style.Layer=layer with {SourceIn=layer.SourceIn+skipped,MotionOffset=layer.MotionOffset+skipped};
            entries[0]=new TimelineEntry(slice,start,end-start,0);
        }
        double origin = entries[0].Start;
        double total = end - start;
        texts = texts.Select(item => {
            var title=item.Overlay.Copy();
            title.Start=Timeline.TextStart(project,title);
            return new RenderedText(title,item.ImagePath);
        }).ToList();
        texts = texts.Where(t => t.Overlay.Start < end && t.Overlay.Start + t.Overlay.Duration > start).ToList();
        if ((profile.Width > 1920 || profile.Height > 1080) && entries.Any(e => e.Clip.Style.UltraKey is not null))
            throw new InvalidOperationException("Ultra Key가 있는 작품은 최대 1920×1080으로 내보낼 수 있습니다.");
        string output=Path.GetFullPath(destination);
        if(project.MediaItems.Any(m=>!m.FilePath.StartsWith("color:",StringComparison.Ordinal) && string.Equals(Path.GetFullPath(m.FilePath),output,StringComparison.OrdinalIgnoreCase)) || Timeline.UsesUltraKeyBackground(project,output)) throw new InvalidOperationException("원본 파일 위에 내보낼 수 없습니다.");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        string work=Path.Combine(Path.GetDirectoryName(output)!,".filmcreator-render-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
        string pending=Path.Combine(work,"output.mp4");
        try
        {
            var segments=new List<string>();
            for(int i=0;i<entries.Count;i++)
            {
                token.ThrowIfCancellationRequested(); var e=entries[i];var c=e.Clip;var media=project.GetMediaItem(c.MediaItemId)!;
                string segment=Path.Combine(work,$"part{i}.mp4"); segments.Add(segment);
                var a=new List<string>{"-hide_banner","-loglevel","error","-y","-threads","2","-filter_threads","1"};
                bool color=media.FilePath.StartsWith("color:",StringComparison.Ordinal);
                bool still=media.MediaType==MediaType.Image;
                if(color)Add(a,"-f","lavfi","-i",$"color=c={media.FilePath[6..]}:s={profile.Width}x{profile.Height}:r={profile.Fps}");
                else if(still)Add(a,"-loop","1","-framerate",profile.Fps.ToString(),"-i",media.FilePath);
                else Add(a,"-ss",N(c.InTime),"-t",N(e.Duration*c.Speed),"-i",media.FilePath);
                var key = c.Style.UltraKey;
                List<string>? decode = key is null ? null : [..a];
                bool audio=!still && await runner.HasAudioAsync(media.FilePath,token);
                if(!audio)Add(a,"-f","lavfi","-i","anullsrc=r=48000:cl=stereo");
                var v=new List<string>();
                if(!still)v.Add("setpts=(PTS-STARTPTS)/"+N(c.Speed));
                int rotation=((c.Style.Rotation%360)+360)%360;
                if(rotation==90)v.Add("transpose=clock");if(rotation==270)v.Add("transpose=cclock");if(rotation==180)v.Add("hflip,vflip");
                if (decode is not null) v.Add("format=rgba");
                v.Add($"scale={profile.Width}:{profile.Height}:force_original_aspect_ratio=decrease");
                v.Add($"pad={profile.Width}:{profile.Height}:(ow-iw)/2:(oh-ih)/2:color={(decode is null ? "black" : "black@0")}");
                v.Add("setsar=1");v.Add("fps="+profile.Fps+(decode is null ? "" : ":round=up"));v.Add("settb=AVTB");
                string videoMap = "0:v:0";
                if (decode is not null)
                {
                    Add(decode, "-map", "0:v:0", "-an", "-sn", "-vf", string.Join(",", v), "-t", N(Math.Min(e.Duration,end-e.Start)),
                        "-c:v", "rawvideo", "-threads", "1", "-pix_fmt", "rgba", "-f", "rawvideo", "pipe:1");
                    Add(a, "-f", "rawvideo", "-pixel_format", "rgba", "-video_size", $"{profile.Width}x{profile.Height}",
                        "-framerate", profile.Fps.ToString(), "-threads", "1", "-i", "pipe:0");
                    videoMap = audio ? "1:v:0" : "2:v:0";
                    v.Clear();
                    Add(a, "-threads", "2");
                }
                switch(c.Style.Effect){case VisualEffect.Grayscale:v.Add("hue=s=0");break;case VisualEffect.Sepia:v.Add("colorchannelmixer=.393:.769:.189:0:.349:.686:.168:0:.272:.534:.131");break;case VisualEffect.Blur:v.Add("boxblur=3:1");break;}
                if(c.Style.Brightness!=0)v.Add("eq=brightness="+N(c.Style.Brightness));
                if(c.Style.PanZoom)v.Add($"zoompan=z='1+0.12*on/{Math.Max(1,(int)(e.Duration*profile.Fps))}':x='iw/2-iw/zoom/2':y='ih/2-ih/zoom/2':d=1:s={profile.Width}x{profile.Height}:fps={profile.Fps}");
                v.Add("format=yuv420p");
                if (c.Style.Layer is {} layer)
                {
                    int input = (audio ? 1 : 2) + (decode is null ? 0 : 1);
                    bool image = MediaFileTypes.Detect(layer.FilePath) == MediaType.Image;
                    var foreground = new List<string>();
                    if (image) Add(foreground,"-loop","1","-framerate",profile.Fps.ToString());
                    else Add(foreground,"-ss",N(layer.SourceIn));
                    Add(foreground,"-i",layer.FilePath);
                    int width = Math.Max(2, (int)Math.Round(profile.Width * layer.Width / 2) * 2);
                    string Position(double first,double? last,int dimension)
                    {
                        if (last is null || first==last) return N(first*dimension);
                        string time=$"(t+{N(layer.MotionOffset)})";
                        string fraction=layer.Step?$"gte({time},{N(layer.MoveSeconds)})":$"min(1,{time}/{N(layer.MoveSeconds)})";
                        return $"'{N(first*dimension)}+({N((last.Value-first)*dimension)})*{fraction}'";
                    }
                    string x=Position(layer.X,layer.EndX,profile.Width), y=Position(layer.Y,layer.EndY,profile.Height);
                    string geometry=$"scale={width}:-2,setsar=1";
                    if (layer.KeyColor != null)
                    {
                        if(profile.Width>1920 || profile.Height>1080)throw new InvalidOperationException("FilmCraft 배경 제거는 1920×1080까지 지원합니다.");
                        // Place the foreground on a transparent canvas. The FilmCraft worker removes
                        // the selected colour and returns alpha for compositing over moving footage.
                        string keyed=Path.Combine(work,$"foreground{i}.mov");
                        double seconds=Math.Min(e.Duration,end-e.Start);
                        var read=new List<string>{"-hide_banner","-loglevel","error","-threads","1"};
                        read.AddRange(foreground);
                        Add(read,"-f","lavfi","-i",$"color=c=black@0:s={profile.Width}x{profile.Height}:r={profile.Fps},format=rgba",
                            "-filter_complex_threads","1","-filter_complex",
                            $"[0:v]format=rgba,{geometry}[fg];[1:v][fg]overlay=x={x}:y={y}:format=rgb:eof_action=pass:repeatlast=0,format=rgba[keyinput]",
                            "-map","[keyinput]","-t",N(seconds),"-an","-threads","1","-c:v","rawvideo","-pix_fmt","rgba","-f","rawvideo","pipe:1");
                        await new UltraKeyRunner(runner).RenderTransparentLayerAsync(layer,profile,read,Path.Combine(work,"layer.rgba"),keyed,seconds,token);
                        Add(a,"-i",keyed);
                        x="0"; y="0"; geometry="setsar=1";
                    }
                    else a.AddRange(foreground);
                    string graphLayer = $"[{videoMap}]{string.Join(",",v)}[base];" +
                        $"[{input}:v]setpts=PTS-STARTPTS,format=rgba,{geometry}[fg];" +
                        $"[base][fg]overlay=x={x}:y={y}:eof_action=pass:repeatlast=0[layered]";
                    Add(a,"-filter_complex_threads","1","-filter_complex",graphLayer);
                    videoMap = "[layered]";
                }
                else Add(a,"-vf",string.Join(",",v));
                Add(a,"-map",videoMap,"-map",audio?"0:a:0":"1:a:0","-af",Audio(c,e.Duration,Gain(project,AudioEmphasis.Video)),"-t",N(Math.Min(e.Duration,end-e.Start)),"-c:v","libx264","-preset","veryfast","-crf","18","-c:a","aac","-ar","48000","-ac","2","-progress","pipe:1",segment);
                int index = i;
                void Report(double t) => progress?.Report(0.7 * (index + Math.Min(1, t / e.Duration)) / entries.Count);
                if (key is null)
                    await runner.RunAsync(a, token, Report);
                else
                    await new UltraKeyRunner(runner).RenderAsync(key, profile, Path.Combine(work, "background.rgba"), decode!, a, Report, token);
            }
            var args=new List<string>{"-hide_banner","-loglevel","error","-y","-threads","2","-filter_complex_threads","1"};
            foreach(var segment in segments)Add(args,"-i",segment);
            var extra=new List<(Clip Clip,TrackKind Kind)>();
            foreach(var kind in new[]{TrackKind.SoundTrack,TrackKind.Narration}) foreach(int id in project.GetTrack(kind)?.ClipIds ?? []){
                var clip = project.GetClip(id)!;
                double at=Timeline.AudioStart(project,clip);
                if (at < end && at + clip.GetProjectDuration(project.GetMediaItem(clip.MediaItemId)) > start)
                    extra.Add((clip,kind));
            }
            foreach(var (c,_) in extra) { var m=project.GetMediaItem(c.MediaItemId)!;Add(args,"-ss",N(c.InTime),"-t",N(c.GetProjectDuration(m)*c.Speed),"-i",m.FilePath); }
            foreach(var text in texts)Add(args,"-loop","1","-framerate",profile.Fps.ToString(),"-i",text.ImagePath);
            var graph=new StringBuilder();
            for(int i=0;i<entries.Count;i++) graph.Append($"[{i}:v]setpts=PTS-STARTPTS,fps={profile.Fps},settb=AVTB[v{i}];[{i}:a]asetpts=PTS-STARTPTS[a{i}];");
            string video="v0",sound="a0";
            for(int i=1;i<entries.Count;i++)
            {
                var e=entries[i];string nv="joinv"+i,na="joina"+i;
                if(e.Overlap>0)
                {
                    string transition=e.Clip.Style.Transition switch{TransitionKind.WipeLeft=>"wipeleft",TransitionKind.SlideLeft=>"slideleft",_=>"fade"};
                    graph.Append($"[{video}][v{i}]xfade=transition={transition}:duration={N(e.Overlap)}:offset={N(e.Start-origin)}[{nv}];");
                    graph.Append($"[{sound}][a{i}]acrossfade=d={N(e.Overlap)}:c1=tri:c2=tri[{na}];");
                }
                else {graph.Append($"[{video}][v{i}]concat=n=2:v=1:a=0[{nv}];[{sound}][a{i}]concat=n=2:v=0:a=1[{na}];");}
                graph.Append($"[{nv}]fps={profile.Fps},settb=AVTB[rate{i}];");
                video="rate"+i;sound=na;
            }
            var mixes=new List<string>{sound};
            for(int i=0;i<extra.Count;i++)
            {
                var (c,kind)=extra[i];double length=c.GetProjectDuration(project.GetMediaItem(c.MediaItemId)); string label="extra"+i; double at=Timeline.AudioStart(project,c);
                graph.Append($"[{entries.Count+i}:a]asetpts=PTS-STARTPTS,{Audio(c,length,Gain(project,kind==TrackKind.Narration?AudioEmphasis.Narration:AudioEmphasis.Music))},atrim=start={N(Math.Max(0,origin-at))},asetpts=PTS-STARTPTS,adelay={N(Math.Max(0,at-origin)*1000)}:all=1[{label}];");mixes.Add(label);
            }
            graph.Append(string.Concat(mixes.Select(m=>$"[{m}]"))+$"amix=inputs={mixes.Count}:duration=first:normalize=0,alimiter=limit=0.95:latency=1[finalaudio];");
            for(int i=0;i<texts.Count;i++)
            {
                var t=texts[i].Overlay;int input=entries.Count+extra.Count+i; string overlay="text"+i, next="textvideo"+i;
                graph.Append($"[{input}:v]format=rgba");
                if(t.Motion==TextMotion.Fade)graph.Append($",fade=t=in:st=0:d={N(Math.Min(0.5,t.Duration/2))}:alpha=1,fade=t=out:st={N(Math.Max(0,t.Duration-0.5))}:d={N(Math.Min(0.5,t.Duration/2))}:alpha=1");
                graph.Append($",setpts=PTS-STARTPTS+{N(t.Start-origin)}/TB[{overlay}];");
                string y=t.Motion==TextMotion.Scroll?$"H-(t-{N(t.Start-origin)})*(H+h)/{N(t.Duration)}":N(t.Y*profile.Height);
                graph.Append($"[{video}][{overlay}]overlay=x={N(t.X*profile.Width)}:y='{y}':enable='between(t,{N(t.Start-origin)},{N(t.Start+t.Duration-origin)})':eof_action=pass[{next}];");video=next;
            }
            graph.Append($"[{video}]format=yuv420p[finalvideo]");
            string script=Path.Combine(work,"filters.txt"); await File.WriteAllTextAsync(script,graph.ToString(),token);
            Add(args,"-filter_complex_script",script,"-map","[finalvideo]","-map","[finalaudio]","-ss",N(start-origin),"-t",N(total),"-r",profile.Fps.ToString(),"-c:v","libx264","-preset","veryfast","-b:v",profile.VideoKbps+"k","-c:a","aac","-b:a",profile.AudioKbps+"k","-movflags","+faststart","-progress","pipe:1",pending);
            await runner.RunAsync(args,token,t=>progress?.Report(0.7+0.3*Math.Min(1,t/total)));
            token.ThrowIfCancellationRequested();File.Move(pending,output,true); progress?.Report(1);
        }
        finally { try {Directory.Delete(work,true);}catch(IOException){}catch(UnauthorizedAccessException){} }
    }
}
