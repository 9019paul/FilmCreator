using System.IO;
using System.Windows.Input;
using FilmCreator.App.Services;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;

namespace FilmCreator.App.ViewModels;

public sealed record PrecisionItem(int Lane, int ClipId, Guid TitleId, string Name, double Start, double Duration);

public sealed partial class MainViewModel
{
    public IReadOnlyList<SavedRange> SavedRanges=>_session.Project.SavedRanges.ToArray();
    public SavedRange? SelectedRange {get;set;}
    public ICommand SaveRangeCommand {get;private set;}=null!;
    public ICommand InsertRangeCommand {get;private set;}=null!;
    public ICommand RemoveRangeCommand {get;private set;}=null!;
    public ICommand LayerCommand { get; private set; } = null!;
    public ICommand SeparateCommand { get; private set; } = null!;
    public ICommand RegionCommand { get; private set; } = null!;
    public ICommand SourceCommand { get; private set; } = null!;
    public ICommand RegionSettingsCommand { get; private set; } = null!;

    public IReadOnlyList<PrecisionItem> PrecisionItems
    {
        get
        {
            var project = _session.Project;
            var rows = new List<PrecisionItem>();
            foreach (var entry in Timeline.Build(project))
            {
                var clip = entry.Clip;
                rows.Add(new(2,clip.Id,default,project.GetMediaItem(clip.MediaItemId)!.FileName,entry.Start,entry.Duration));
                if (clip.Style.Layer is {} layer)
                    rows.Add(new(1,clip.Id,default,Path.GetFileName(layer.FilePath),entry.Start,entry.Duration));
            }
            foreach (var title in project.Titles)
                rows.Add(new(0,0,title.Id,title.Text,Timeline.TextStart(project,title),title.Duration));
            foreach (var kind in new[]{TrackKind.Narration,TrackKind.SoundTrack})
                foreach (var id in project.GetTrack(kind)?.ClipIds ?? [])
                {
                    var clip = project.GetClip(id)!;
                    var media = project.GetMediaItem(clip.MediaItemId)!;
                    rows.Add(new(kind == TrackKind.Narration ? 3 : 4,id,default,media.FileName,Timeline.AudioStart(project,clip),clip.GetProjectDuration(media)));
                }
            return rows;
        }
    }

    void InitializePrecision()
    {
        SaveRangeCommand=new RelayCommand(()=>Guard(SaveSourceRange),()=>!IsBusy && SelectedItem is {IsVideo:true,IsMissing:false});
        InsertRangeCommand=new RelayCommand(()=>Guard(InsertSourceRange),()=>!IsBusy && SelectedRange!=null);
        RemoveRangeCommand=new RelayCommand(()=>Guard(()=>{
            if(SelectedRange is {} r)Change("보관 구간 삭제",p=>p.SavedRanges.RemoveAll(x=>x.Id==r.Id));
        }),()=>!IsBusy && SelectedRange!=null);
        LayerCommand = new RelayCommand(()=>Guard(EditLayer),()=>!IsBusy && SelectedItem != null);
        SeparateCommand = new RelayCommand(SeparateAudio,()=>!IsBusy && SelectedItem is { IsVideo:true, IsMissing:false } item && !item.Clip.Style.Muted);
        RegionCommand = new RelayCommand(()=>Guard(()=>PreviewRegion(false)),()=>!IsBusy && _session.Project.Main.Count>0);
        RegionSettingsCommand = new RelayCommand(()=>Guard(()=>PreviewRegion(true)),()=>!IsBusy && _session.Project.Main.Count>0);
        SourceCommand = new RelayCommand(()=> {
            double absolute = MoviePosition();
            var hit = Timeline.Build(_session.Project).LastOrDefault(e=>e.Start<=absolute && absolute<e.End);
            if (hit != null) SelectedItem = StoryboardItems.FirstOrDefault(i=>i.ClipId==hit.Clip.Id);
            SetPreviewMode(false);
            Preview.Load(SelectedItem?.Clip,SelectedItem?.MediaItem,Math.Max(0,absolute-(hit?.Start??0)),true);
        },()=>!IsBusy && _wholePreview);
    }

    async void SaveSourceRange()
    {
        if(SelectedItem is not {} item)return;
        var f=new StudioForm("소재 보관함에 구간 저장");
        f.Text("name","이름",Path.GetFileNameWithoutExtension(item.FileName));
        f.Text("in","원본 시작 (초)",item.Clip.InTime);
        f.Text("out","원본 끝 (초)",item.Clip.OutTime>0?item.Clip.OutTime:item.MediaItem.Duration);
        f.Check("audio","대사 · 효과음으로 보관",false);
        SavedRange? range=null;
        f.ValidateInput=()=>{
            double a=f.Number("in",0,item.MediaItem.Duration),b=f.Number("out",0,item.MediaItem.Duration);
            string name=f.Get("name").Trim();bool audio=f.Bool("audio");
            if(name.Length==0 || b-a+1e-8<(audio?.001:1d/60))throw new InvalidOperationException("이름과 구간 길이를 확인하세요.");
            range=new(Guid.NewGuid(),name,item.MediaItem.Id,a,b,audio);return true;
        };
        if(f.ShowDialog()!=true || range==null)return;
        try{
            IsBusy=true;
            if(range.AudioOnly && !await new FfmpegRunner(FindFfmpeg()).HasAudioAsync(item.FilePath,CancellationToken.None))
                throw new InvalidOperationException("원본 영상에 소리가 없습니다.");
            Change("소재 구간 보관",p=>p.SavedRanges.Add(range));
        }catch(Exception ex){_dialogs.ShowError(ex.Message);}finally{IsBusy=false;}
    }

    void InsertSourceRange()
    {
        if(SelectedRange is not {} r)return;
        double at=MoviePosition();
        Change("보관 구간 넣기",p=>{
            var m=p.GetMediaItem(r.MediaId)!;
            if(r.AudioOnly){
                var clip=p.CreateClip(m,r.In,r.Out,1);clip.Style.StartTime=at;
                p.AppendClipReference(p.GetOrAddTrack(TrackKind.Narration),clip.Id);
            }else{
                int index=SelectedItem is {} item?p.Main.IndexOf(item.ClipId)+1:p.Main.Count;
                var clip=p.AddToMain(m,index);clip.InTime=r.In;clip.OutTime=r.Out;
            }
        });
    }

    void PreviewRegion(bool choose)
    {
        double total=_session.Project.GetMainDuration();
        double start=Math.Clamp(MoviePosition(),0,Math.Max(0,total-1d/30));
        double duration=Math.Min(3,total-start);
        if (choose)
        {
            var form=new StudioForm("합성 구간 미리보기");
            form.Text("start","작품 시작 시각 (초)",start);
            form.Text("end","작품 끝 시각 (초)",start+duration);
            form.ValidateInput=()=> {
                start=form.Number("start",0,total);
                duration=form.Number("end",0,total)-start;
                if(duration<=0)throw new InvalidOperationException("끝 시각은 시작보다 뒤여야 합니다.");
                return true;
            };
            if(form.ShowDialog()!=true)return;
        }
        RenderMovie(true,false,start,duration);
    }

    public void OpenPrecisionItem(PrecisionItem item, bool edit)
    {
        if(IsBusy)return;
        Guard(()=> {
            if(item.Lane is 1 or 2)
            {
                SelectedItem=StoryboardItems.FirstOrDefault(s=>s.ClipId==item.ClipId);
                if(edit){if(item.Lane==1)EditLayer();else EditSelected();}
            }
            else if(edit && item.Lane==0){if(_session.Project.Titles.FirstOrDefault(t=>t.Id==item.TitleId) is {} title)EditText(title);}
            else if(edit)EditClip(item.ClipId,true);
        });
    }

    public void SeekTimeline(double time)
    {
        var entry=Timeline.Build(_session.Project).LastOrDefault(e=>e.Start<=time && time<e.End);
        if(entry==null || IsBusy)return;
        SelectedItem=StoryboardItems.First(i=>i.ClipId==entry.Clip.Id);
        SetPreviewMode(false);
        Preview.Load(SelectedItem.Clip,SelectedItem.MediaItem,time-entry.Start,true);
    }

    public bool StandardAspect=>_session.Project.Settings.StandardAspect;
    public double SelectedTime=>Timeline.Build(_session.Project).FirstOrDefault(e=>e.Clip.Id==SelectedItem?.ClipId)?.Start??0;

    public void MovePicture(double dx,double dy)
    {
        if(IsBusy || SelectedItem is not {} item || item.Clip.Style.Layer is not {} layer)return;
        double time = MoviePosition();
        Change("겹친 소재 위치 이동",p=>p.GetClip(item.ClipId)!.Style.Layer=layer with {
            X=Math.Clamp(layer.X+dx,-1,1),Y=Math.Clamp(layer.Y+dy,-1,1)});
        double end=_session.Project.GetMainDuration();
        double start=Math.Clamp(time,0,Math.Max(0,end-1d/30));
        RenderMovie(true,false,start,Math.Min(1,end-start));
    }

    void EditLayer()
    {
        if(SelectedItem is not {} selected)return;
        var layer=selected.Clip.Style.Layer;
        var form=new StudioForm("장면 위에 영상 · 사진 얹기");
        form.PickFile("file","앞에 보일 영상 또는 사진",layer?.FilePath,MediaFileTypes.OpenDialogFilter);
        form.Text("x","왼쪽 위치 (% · 화면 왼쪽은 0)",(layer?.X??0.25)*100);
        form.Text("y","위쪽 위치 (% · 화면 위는 0)",(layer?.Y??0.25)*100);
        form.Text("width","너비 (% · 화면 전체는 100)",(layer?.Width??0.5)*100);
        form.Text("offset","겹친 영상의 원본 시작 (초)",layer?.SourceIn??0);
        form.Check("move","시간에 따라 위치 변경",layer?.EndX!=null);
        form.Text("endX","도착 가로 위치 (%)",(layer?.EndX??layer?.X??0.25)*100);
        form.Text("endY","도착 세로 위치 (%)",(layer?.EndY??layer?.Y??0.25)*100);
        form.Text("seconds","도착 시각 (겹친 소재 시작 기준 초)",layer?.MoveSeconds??1);
        form.Check("step","도착 시각에 순간 이동",layer?.Step??false);
        form.Text("key","지울 색 (#00FF00 등 · 비우면 원본 색 유지)",layer?.KeyColor??"");
        if(layer!=null)form.Check("remove","이 장면에서 겹친 소재 제거",false);
        PictureLayer? value=null;
        form.ValidateInput=()=>{
            if(layer!=null && form.Bool("remove")){value=null;return true;}
            string path=form.Get("file"),key=form.Get("key").Trim();
            if(!File.Exists(path)||MediaFileTypes.Detect(path) is not (MediaType.Image or MediaType.Video))
                throw new InvalidOperationException("영상 또는 사진 파일을 선택하세요.");
            if(key.Length>0 && !UltraKeySettings.IsKeyColor(key))throw new InvalidOperationException("색상은 #00FF00 형식으로 입력하세요.");
            value=new(path,form.Number("x",-100,100)/100,form.Number("y",-100,100)/100,form.Number("width",1,200)/100,
                key.Length==0?null:key,form.Number("offset",0,86400),
                form.Bool("move")?form.Number("endX",-100,100)/100:null,form.Bool("move")?form.Number("endY",-100,100)/100:null,
                form.Number("seconds",0.001,86400),layer?.MotionOffset??0,form.Bool("step"));
            return true;
        };
        if(form.ShowDialog()==true)Change("겹친 소재 변경",p=>p.GetClip(selected.ClipId)!.Style.Layer=value);
    }

    async void SeparateAudio()
    {
        if(SelectedItem is not {} selected)return;
        try {
            IsBusy=true;
            if(!await new FfmpegRunner(FindFfmpeg()).HasAudioAsync(selected.FilePath,CancellationToken.None))
                throw new InvalidOperationException("이 영상에는 분리할 소리가 없습니다.");

            Change("대사 분리",p=>{
                var original=p.GetClip(selected.ClipId)!;
                var audio=p.CreateClip(selected.MediaItem,original.InTime,original.OutTime,original.Speed);
                audio.Style=new ClipStyle { AnchorClipId=selected.ClipId,StartTime=0,Volume=original.Style.Volume,FadeIn=original.Style.FadeIn,
                    FadeOut=original.Style.FadeOut,PitchSemitones=original.Style.PitchSemitones };
                original.Style.Muted=true;
                p.AppendClipReference(p.GetOrAddTrack(TrackKind.Narration),audio.Id);
            });
        }
        catch(Exception ex){_dialogs.ShowError(ex.Message);}
        finally{IsBusy=false;}
    }
}
