using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using FilmCreator.App.Services;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Serialization;
using Microsoft.Win32;
namespace FilmCreator.App.ViewModels;

public sealed partial class MainViewModel
{
    readonly AutoSaveStore _autosave=new(Path.Combine(DataFolder,"Recovery"));
    static string DataFolder=>Environment.GetEnvironmentVariable("FILMCREATOR_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FilmCreator");
    DispatcherTimer? _autosaveTimer;
    CancellationTokenSource? _renderCancellation;
    List<(int MediaId,Clip Clip)> _clipboard=new();
    List<MediaItem> _clipboardMedia=new();
    List<(TrackKind Kind,Clip Clip)> _clipboardAudio=[];
    List<TextOverlay> _clipboardTitles=[];
    public List<int> SelectionIds { get; }=new();
    bool _wholePreview;
    double _previewOrigin;
    double _previewDuration;
    bool _rangePreview;
    public string PreviewModeText => _wholePreview && _rangePreview ? $"구간 합성 · 작품 {_previewOrigin:0.###}초부터 {_previewDuration:0.###}초" : _wholePreview ? "전체 작품 미리보기 · 자막·음악·효과 포함" : "선택 장면 원본 미리보기 · 자막·음악·효과는 전체 미리보기에서 확인";
    void SetPreviewMode(bool whole) { _wholePreview = whole; OnPropertyChanged(nameof(PreviewModeText)); }
    string? _previewFile;
    public ICommand DeleteCommand {get;private set;}=null!;
    public ICommand CopyCommand {get;private set;}=null!;
    public ICommand PasteCommand {get;private set;}=null!;
    public ICommand PropertiesCommand {get;private set;}=null!;
    public ICommand ProjectSettingsCommand {get;private set;}=null!;
    public ICommand CaptionCommand {get;private set;}=null!;
    public ICommand TitleCommand {get;private set;}=null!;
    public ICommand CreditsCommand {get;private set;}=null!;
    public ICommand TextListCommand {get;private set;}=null!;
    public ICommand MusicCommand {get;private set;}=null!;
    public ICommand NarrationCommand {get;private set;}=null!;
    public ICommand RecordCommand {get;private set;}=null!;
    public ICommand AudioListCommand {get;private set;}=null!;
    public ICommand ThemeCommand {get;private set;}=null!;
    public ICommand MoviePreviewCommand {get;private set;}=null!;
    public ICommand ExportCommand {get;private set;}=null!;
    public ICommand CancelRenderCommand {get;private set;}=null!;
    public ICommand SnapshotCommand {get;private set;}=null!;
    public ICommand RelinkCommand {get;private set;}=null!;
    public ICommand ImportWlmpCommand {get;private set;}=null!;
    public ICommand RecoveryCommand {get;private set;}=null!;

    void InitializeStudio()
    {
        RelayCommand Command(Action action)=>new(()=>Guard(action),()=>!IsBusy);
        DeleteCommand=Command(DeleteSelection);CopyCommand=Command(CopySelection);PasteCommand=Command(PasteSelection);
        PropertiesCommand=Command(EditSelected);ProjectSettingsCommand=Command(EditProjectSettings);
        CaptionCommand=Command(()=>AddText(false,false));TitleCommand=Command(()=>AddText(true,false));CreditsCommand=Command(()=>AddText(true,true));
        TextListCommand=Command(()=>StudioList.Show("자막 목록",()=>_session.Project.Titles.ToArray(),EditText,t=>Change("자막 삭제",p=>p.Titles.RemoveAll(x=>x.Id==t.Id)),()=>AddText(false,false)));
        MusicCommand=Command(()=>ChooseAudio(TrackKind.SoundTrack));NarrationCommand=Command(()=>ChooseAudio(TrackKind.Narration));
        RecordCommand=Command(RecordNarration);AudioListCommand=Command(ManageAudio);ThemeCommand=Command(ApplyTheme);
        MoviePreviewCommand=Command(()=>RenderMovie(true,false));ExportCommand=Command(()=>RenderMovie(false,false));
        SnapshotCommand=Command(()=>RenderMovie(false,true));CancelRenderCommand=new RelayCommand(()=>_renderCancellation?.Cancel(),()=>IsBusy&&_renderCancellation is not null);
        RelinkCommand=Command(Relink);ImportWlmpCommand=Command(()=>{if(!ConfirmDiscardChanges())return;var d=new OpenFileDialog{Filter="무비메이커 프로젝트|*.wlmp"};if(d.ShowDialog()==true)ImportWlmp(d.FileName);});
        InitializePrecision();
        RecoveryCommand=Command(Recover);
        _autosaveTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(30)};
        _autosaveTimer.Tick+=(_,_)=> {try {if(!IsBusy&&_session.IsDirty)_autosave.Save(_session.Project,_session.FilePath);}catch(Exception ex){StatusText="자동 저장 실패: "+ex.Message;} };_autosaveTimer.Start();
    }
    void Guard(Action action){try{action();}catch(Exception ex){_dialogs.ShowError(ex.Message);}}
    void Change(string name,Action<Project> action)
    {
        Preview.Pause();_session.Edit(name,action);RefreshStoryboard();StatusText=name;OnPropertyChanged(nameof(WindowTitle));
        try{if(_session.IsDirty)_autosave.Save(_session.Project,_session.FilePath);}catch(Exception ex){StatusText=name+" · 자동 저장 실패: "+ex.Message;}
    }
    int[] SelectedIds()=> SelectionIds.Count>0?SelectionIds.Where(id=>_session.Project.Main.Contains(id)).ToArray():SelectedItem is {} s?[s.ClipId]:[];
    double MoviePosition()=>_wholePreview?_previewOrigin+Preview.Position: (Timeline.Build(_session.Project).FirstOrDefault(e=>e.Clip.Id==SelectedItem?.ClipId)?.Start??0)+Preview.Position;
    void DeleteSelection(){var ids=SelectedIds();if(ids.Length==0)return;Change("장면 삭제",p=>{foreach(int id in ids)p.RemoveClip(id);});SelectionIds.Clear();}
    void CopySelection()
    {
        var p=_session.Project;var ids=SelectedIds();_clipboard=ids.Select(id=>(p.GetClip(id)!.MediaItemId,Clone(p.GetClip(id)!))).ToList();_clipboardAudio=(from kind in new[]{TrackKind.Narration,TrackKind.SoundTrack}
            from audioId in p.GetTrack(kind)?.ClipIds??[] let clip=p.GetClip(audioId)!
            where clip.Style.AnchorClipId is {} owner && ids.Contains(owner) select (kind,Clone(clip))).ToList();
        _clipboardTitles=p.Titles.Where(t=>t.AnchorClipId is {} owner && ids.Contains(owner)).Select(t=>t.Copy()).ToList();
        _clipboardMedia=_clipboard.Select(x=>x.Clip.MediaItemId).Concat(_clipboardAudio.Select(x=>x.Clip.MediaItemId))
            .Distinct().Select(mediaId=>p.GetMediaItem(mediaId)!).ToList();StatusText=$"장면 {_clipboard.Count}개 복사";
    }
    static Clip Clone(Clip c)=>new(c.Id,c.MediaItemId,c.Duration,c.InTime,c.OutTime,c.Speed){Style=c.Style.Copy()};
    void PasteSelection()
    {
        if(_clipboard.Count==0)return;int at=SelectedItem is {} s?_session.Project.Main.IndexOf(s.ClipId)+1:_session.Project.Main.Count;
        Change("장면 붙여넣기",p=>{foreach(var (mediaId,c) in _clipboard){var source=_clipboardMedia.First(m=>m.Id==mediaId);var m=p.FindMediaItemByPath(source.FilePath)??p.AddMediaItem(source.FilePath,source.MediaType,source.Duration,source.Width,source.Height,source.FrameRate);var added=p.AddToMain(m,at++);added.InTime=c.InTime;added.OutTime=c.OutTime;added.Speed=c.Speed;added.Duration=c.Duration;added.Style=c.Style.Copy();
            foreach(var audio in _clipboardAudio.Where(x=>x.Clip.Style.AnchorClipId==c.Id)){
                var sourceAudio=_clipboardMedia.First(x=>x.Id==audio.Clip.MediaItemId);
                var audioMedia=p.FindMediaItemByPath(sourceAudio.FilePath)??p.AddMediaItem(sourceAudio.FilePath,sourceAudio.MediaType,sourceAudio.Duration,sourceAudio.Width,sourceAudio.Height,sourceAudio.FrameRate);
                var copy=p.CreateClip(audioMedia,audio.Clip.InTime,audio.Clip.OutTime,audio.Clip.Speed);
                copy.Style=audio.Clip.Style.Copy();copy.Style.AnchorClipId=added.Id;
                p.AppendClipReference(p.GetOrAddTrack(audio.Kind),copy.Id);
            }
            foreach(var title in _clipboardTitles.Where(t=>t.AnchorClipId==c.Id)){
                var copy=title.Copy();copy.Id=Guid.NewGuid();copy.AnchorClipId=added.Id;p.Titles.Add(copy);
            }
        }});
    }
    void EditSelected(){if(SelectedItem is {} s)EditClip(s.ClipId,false);}
    void EditClip(int id,bool audio)
    {
        var p=_session.Project;var c=p.GetClip(id)!;var media=p.GetMediaItem(c.MediaItemId)!;var style=c.Style.Copy();
        bool canKey = !audio && media.MediaType is (MediaType.Image or MediaType.Video);
        double duration=c.Duration,inTime=c.InTime,outTime=c.OutTime,speed=c.Speed;
        var f=new StudioForm(audio?"소리 편집":"장면 편집");
        if(media.MediaType==MediaType.Image)f.Text("duration","사진 표시 시간 (초)",duration);
        else {f.Text("in","원본 시작 (초)",inTime);f.Text("out","원본 끝 (초, 0은 원본 끝까지)",outTime);f.Text("speed","재생 속도 (0.125~8배)",speed);}
        if(audio)f.Waveform(media.FilePath,FindFfmpeg(),inTime,outTime>0?outTime:media.Duration);
        if(audio){
            f.Text("start","작품에서 시작할 시각 (초)",Timeline.AudioStart(p,c));
            if(style.AnchorClipId!=null || SelectedItem!=null)
                f.Check("anchor","장면 순서를 바꾸면 이 소리도 함께 이동",style.AnchorClipId!=null);
        }
        else {f.Text("rotation","회전 (0/90/180/270도)",((style.Rotation%360)+360)%360);f.Choice("effect","화면 효과: None 없음 / Grayscale 흑백 / Sepia 세피아 / Blur 흐림",style.Effect);f.Text("brightness","밝기 (-1~1, 기본 0)",style.Brightness);f.Check("pan","화면을 천천히 확대",style.PanZoom);f.Choice("transition","앞 장면과 전환: None 없음 / Fade 겹침 / WipeLeft 닦기 / SlideLeft 밀기",style.Transition);f.Text("transitionTime","전환 시간 (초, 짧은 장면에서는 자동 제한)",style.TransitionSeconds);}
        f.Text("pitch","음높이 (반음, -24~24)",style.PitchSemitones);f.Text("volume","음량 (0~2, 기본 1)",style.Volume);f.Check("muted","음소거",style.Muted);f.Text("fadeIn","소리 페이드 인 (초)",style.FadeIn);f.Text("fadeOut","소리 페이드 아웃 (초)",style.FadeOut);
        if (canKey)
        {
            f.Check("ultraKey", "FilmCraft Ultra Key로 배경 교체", style.UltraKey is not null);
            f.Text("keyColor", "제거할 색상 (#RRGGBB)", style.UltraKey?.KeyColor ?? UltraKeySettings.DefaultKeyColor);
            f.PickFile("keyBackground", "교체할 배경 이미지", style.UltraKey?.BackgroundPath, UltraKeySettings.BackgroundFilter);
            f.Note("배경 교체는 전체 작품 미리보기와 내보내기에 반영됩니다. 배경 이미지는 화면을 채우도록 가운데를 기준으로 잘립니다.");
        }
        f.ValidateInput=()=>
        {
            if(media.MediaType==MediaType.Image)duration=f.Number("duration",1d/60,86400);else{inTime=f.Number("in",0,media.Duration);outTime=f.Number("out",0,media.Duration);speed=f.Number("speed",0.125,8);if((outTime>0?outTime:media.Duration)<=inTime)throw new InvalidOperationException("끝은 시작보다 뒤여야 합니다.");}
            if(audio){
                var anchor=c.Style.AnchorClipId??SelectedItem?.ClipId;
                style.AnchorClipId=anchor!=null && f.Bool("anchor") ? anchor : null;
                style.StartTime=f.Number("start",0,86400)-Timeline.AnchorStart(p,style.AnchorClipId);
                if(style.StartTime<0)throw new InvalidOperationException("장면에 연결한 소리는 장면 시작 이후에 배치하세요.");
            }
            else {style.Rotation=f.Integer("rotation",0,270);if(style.Rotation%90!=0)throw new InvalidOperationException("회전은 90도 단위로 입력하세요.");style.Effect=f.EnumValue<VisualEffect>("effect");style.Brightness=f.Number("brightness",-1,1);style.PanZoom=f.Bool("pan");style.Transition=f.EnumValue<TransitionKind>("transition");style.TransitionSeconds=f.Number("transitionTime",0,30);}
            style.PitchSemitones=f.Number("pitch",-24,24);style.Volume=f.Number("volume",0,2);style.Muted=f.Bool("muted");style.FadeIn=f.Number("fadeIn",0,86400);style.FadeOut=f.Number("fadeOut",0,86400);
            if (canKey)
            {
                style.UltraKey = null;
                if (f.Bool("ultraKey"))
                {
                    string color = f.Get("keyColor").Trim();
                    string background = f.Get("keyBackground");
                    if (!UltraKeySettings.IsKeyColor(color))
                        throw new InvalidOperationException("제거할 색상을 #00CC33과 같은 형식으로 입력하세요.");
                    if (!UltraKeySettings.IsBackgroundImage(background) || !File.Exists(background))
                        throw new InvalidOperationException("교체할 배경 이미지를 선택하세요.");
                    style.UltraKey = new(background, color.ToUpperInvariant());
                }
            }
            double length=media.MediaType==MediaType.Image?duration:((outTime>0?outTime:media.Duration)-inTime)/speed;if(length+1e-8<(audio?0.001:1d/60)||style.FadeIn+style.FadeOut>length)throw new InvalidOperationException("영상은 1/60초, 소리는 0.001초 이상이며 소리 페이드 합계는 장면 길이 이하여야 합니다.");return true;
        };
        if(f.ShowDialog()==true)Change(audio?"소리 속성 변경":"장면 속성 변경",project=>{var clip=project.GetClip(id)!;clip.Style=style;clip.Duration=duration;clip.InTime=inTime;clip.OutTime=outTime;clip.Speed=speed;});
    }
    void EditProjectSettings()
    {
        var s=_session.Project.Settings;var f=new StudioForm("작품 설정");f.Check("aspect","표준 화면 4:3 (해제하면 16:9)",s.StandardAspect);f.Choice("emphasis","강조할 소리: None 없음 / Video 영상 / Music 음악 / Narration 내레이션",s.Emphasis);f.Text("gain","나머지 소리의 음량 비율 (0~1)",s.BackgroundGain);
        double gain=0;f.ValidateInput=()=>{gain=f.Number("gain",0,1);return true;};f.Note("강조를 선택하면 다른 종류의 소리는 작품 전체에서 설정한 비율로 낮아집니다.");
        if(f.ShowDialog()==true)Change("작품 설정 변경",p=>p.Settings=new(){StandardAspect=f.Bool("aspect"),Emphasis=f.EnumValue<AudioEmphasis>("emphasis"),BackgroundGain=gain});
    }
    TextOverlay? TextForm(TextOverlay source)
    {
        var t=source.Copy(); t.Start=Timeline.TextStart(_session.Project,source); var anchor=source.AnchorClipId??SelectedItem?.ClipId;var f=new StudioForm("글자 편집");f.Text("text","내용",t.Text,true);if(anchor!=null)f.Check("anchor","선택 장면과 함께 이동",source.AnchorClipId!=null);f.Text("start","시작 시각 (초)",t.Start);f.Text("duration","표시 시간 (초)",t.Duration);f.Text("font","글꼴",t.FontFamily);f.Text("size","글자 크기 (720p 기준)",t.FontSize);f.Text("color","색상 (#FFFFFF 등)",t.Color);f.Check("bold","굵게",t.Bold);f.Text("x","가로 위치 (0~1)",t.X);f.Text("y","세로 위치 (0~1)",t.Y);f.Text("width","글자 영역 너비 (0.05~1)",t.Width);f.Choice("motion","움직임: None 정지 / Fade 서서히 / Scroll 위로 흐르기",t.Motion);
        f.ValidateInput=()=>{t.Text=f.Get("text");if(string.IsNullOrWhiteSpace(t.Text))throw new InvalidOperationException("글을 입력하세요.");t.AnchorClipId=anchor!=null && f.Bool("anchor") ? anchor : null;t.Start=f.Number("start",0,86400)-Timeline.AnchorStart(_session.Project,t.AnchorClipId);if(t.Start<0)throw new InvalidOperationException("연결한 장면 시작 이후에 자막을 배치하세요.");t.Duration=f.Number("duration",1d/60,86400);t.FontSize=f.Number("size",8,200);t.X=f.Number("x",0,1);t.Y=f.Number("y",0,1);t.Width=f.Number("width",0.05,1);t.FontFamily=f.Get("font");t.Color=f.Get("color");_=new System.Windows.Media.BrushConverter().ConvertFromString(t.Color)??throw new InvalidOperationException("올바른 색을 입력하세요.");t.Bold=f.Bool("bold");t.Motion=f.EnumValue<TextMotion>("motion");return true;};return f.ShowDialog()==true?t:null;
    }
    void AddText(bool card,bool credits)
    {
        double start=credits?_session.Project.GetMainDuration():MoviePosition();int index=credits?_session.Project.Main.Count:SelectedItem is {} s?_session.Project.Main.IndexOf(s.ClipId):0;
        if(card&&!credits)start=Timeline.Build(_session.Project).ElementAtOrDefault(index)?.Start??0;
        var t=TextForm(new(){Text=credits?"제작\n이름":"새 "+(card?"제목":"자막"),Start=start,Duration=credits?7:4,Y=card?0.4:0.75,Motion=credits?TextMotion.Scroll:TextMotion.None});if(t is null)return;
        string? black=card?TextRasterizer.BlackFrame(DataFolder):null;
        Change(card?"제목 장면 추가":"자막 추가",p=>{if(card){var media=p.FindMediaItemByPath(black!)??p.AddMediaItem(black!,MediaType.Image,0,1280,720);var clip=p.AddToMain(media,index);clip.Duration=t.Duration;foreach(var old in p.Titles.Where(x=>x.AnchorClipId==null && x.Start>=start))old.Start+=t.Duration;foreach(var kind in new[]{TrackKind.SoundTrack,TrackKind.Narration})foreach(var id in p.GetTrack(kind)?.ClipIds??[]) {var a=p.GetClip(id)!;if(a.Style.AnchorClipId==null && a.Style.StartTime>=start)a.Style.StartTime+=t.Duration;}}p.Titles.Add(t);});
    }
    void EditText(TextOverlay source){var t=TextForm(source);if(t is not null)Change("글자 변경",p=>{int i=p.Titles.FindIndex(x=>x.Id==t.Id);if(i>=0)p.Titles[i]=t;});}
    async void ChooseAudio(TrackKind kind)
    {
        var dialog=new OpenFileDialog {Title=kind==TrackKind.Narration?"내레이션 파일 추가":"배경음악 추가",Filter="소리 파일|*.wav;*.mp3;*.m4a;*.aac;*.wma;*.flac;*.ogg|모든 파일|*.*",Multiselect=true};
        if(dialog.ShowDialog()!=true)return;
        try {IsBusy=true;double start=MoviePosition();foreach(string filename in dialog.FileNames){var info=await new WindowsMediaInfoProvider().ProbeAsync(filename,MediaType.Audio);Change("소리 추가",p=>{var m=p.FindMediaItemByPath(filename)??p.AddMediaItem(filename,MediaType.Audio,info.Duration,0,0);var c=p.CreateClip(m);c.Style.StartTime=start;p.AppendClipReference(p.GetOrAddTrack(kind),c.Id);});start+=info.Duration;}}
        catch(Exception ex){_dialogs.ShowError(ex.Message);}finally{IsBusy=false;}
    }
    sealed record AudioRow(int Id,string Label){public override string ToString()=>Label;}
    void ManageAudio()=>StudioList.Show("음악·내레이션 목록",()=>new[]{TrackKind.SoundTrack,TrackKind.Narration}.SelectMany(k=>(_session.Project.GetTrack(k)?.ClipIds??[]).Select(id=>{var c=_session.Project.GetClip(id)!;return new AudioRow(id,$"{(k==TrackKind.Narration?"내레이션":"음악")} · {Timeline.AudioStart(_session.Project,c):0.##}초 · {_session.Project.GetMediaItem(c.MediaItemId)!.FileName}");})),row=>EditClip(row.Id,true),row=>Change("소리 삭제",p=>p.RemoveClip(row.Id)));
    void RecordNarration()
    {
        var runner=new FfmpegRunner(FindFfmpeg());string folder=Path.Combine(DataFolder,"Recordings");Directory.CreateDirectory(folder);string file=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..6]+".wav");
        var w=new RecordingWindow(runner,file);if(w.ShowDialog()==true)AddRecorded(file);
    }
    async void AddRecorded(string file)
    {
        try{IsBusy=true;var info=await new WindowsMediaInfoProvider().ProbeAsync(file,MediaType.Audio);double start=MoviePosition();Change("내레이션 녹음 추가",p=>{var m=p.AddMediaItem(file,MediaType.Audio,info.Duration,0,0);var c=p.CreateClip(m);c.Style.StartTime=start;p.AppendClipReference(p.GetOrAddTrack(TrackKind.Narration),c.Id);});}catch(Exception ex){_dialogs.ShowError(ex.Message);}finally{IsBusy=false;}
    }
    void ApplyTheme()
    {
        if (_session.Project.Main.Count == 0) { _dialogs.ShowWarning("영상이나 사진을 먼저 추가하세요."); return; }
        var f=new StudioForm("자동 테마");f.Text("name","작품 제목",_session.DisplayName);f.Check("warm","따뜻한 세피아 스타일 (해제하면 기본 스타일)",false);f.Note("사진은 5초, 앞 장면과 1초 겹침, 사진 확대 이동과 제목 자막을 적용합니다. 기존 장면 효과·사진 길이를 바꾸며 실행 취소할 수 있습니다.");if(f.ShowDialog()!=true)return;
        Change("자동 테마 적용",p=>{int n=0;foreach(var c in p.GetMainClips()){if(p.GetMediaItem(c.MediaItemId)!.MediaType==MediaType.Image)c.Duration=5;c.Style.Effect=f.Bool("warm")?VisualEffect.Sepia:VisualEffect.None;c.Style.PanZoom=p.GetMediaItem(c.MediaItemId)!.MediaType==MediaType.Image;c.Style.Transition=n++==0?TransitionKind.None:TransitionKind.Fade;c.Style.TransitionSeconds=1;}p.Titles.RemoveAll(t=>t.Id==ThemeTitleId);p.Titles.Add(new(){Id=ThemeTitleId,Text=f.Get("name"),Duration=Math.Min(4,p.GetMainDuration()),Y=0.4,Motion=TextMotion.Fade});});
    }
    static readonly Guid ThemeTitleId=Guid.Parse("482770ee-d924-4ffb-b2d1-80b2d7f30ace");
    async void Relink()
    {
        var missing=ProjectHealth.FindMissingMedia(_session.Project);if(missing.Count==0){_dialogs.ShowWarning("누락된 원본 파일이 없습니다.");return;}
        foreach(var old in missing)
        {
            var d=new OpenFileDialog{Title="원본 다시 찾기: "+old.FileName,FileName=old.FileName};if(d.ShowDialog()!=true)continue;
            try
            {
                IsBusy=true;var info=await new WindowsMediaInfoProvider().ProbeAsync(d.FileName,old.MediaType);
                if(old.MediaType!=MediaType.Image && Math.Abs(info.Duration-old.Duration)>.15) throw new InvalidOperationException("원본 길이가 다릅니다. 편집 구간을 유지하려면 같은 원본 파일을 선택하세요.");
                if(old.MediaType==MediaType.Image && (info.Width!=old.Width||info.Height!=old.Height)) throw new InvalidOperationException("사진 크기가 다릅니다. 같은 원본 사진을 선택하세요.");
                var replacement=d.FileName;Change("원본 위치 다시 연결",p=>p.GetMediaItem(old.Id)!.FilePath=replacement);
            }
            catch(Exception ex){_dialogs.ShowError(ex.Message);}
            finally{IsBusy=false;}
        }
    }
    async void ImportWlmp(string filename)
    {
        try
        {
            IsBusy=true;var result=WlmpImporter.Load(filename);
            foreach(var m in result.Project.MediaItems)
            {
                if(m.FilePath.StartsWith("color:"))m.FilePath=TextRasterizer.BlackFrame(DataFolder);
                else if(m.MediaType==MediaType.Video && File.Exists(m.FilePath))
                {
                    try {var info=await new WindowsMediaInfoProvider().ProbeAsync(m.FilePath,MediaType.Video);m.UpdateFrameRate(info.FrameRate);}
                    catch(Exception){ /* The imported source range remains available even if metadata cannot be read. */ }
                }
            }
            _session.Restore(result.Project);RefreshStoryboard();SelectedItem=StoryboardItems.FirstOrDefault();StatusText="WLMP를 가져왔습니다. FilmCreator 형식으로 저장하세요.";_dialogs.ShowWarning(string.Join("\n",result.Warnings));
        }
        catch(Exception ex){_dialogs.ShowError("WLMP를 가져오지 못했습니다.\n"+ex.Message);}
        finally{IsBusy=false;}
    }
    public void Recover()
    {
        var file=_autosave.Candidates().FirstOrDefault();if(file is null){_dialogs.ShowWarning("복구할 자동 저장이 없습니다.");return;}
        if(!ConfirmDiscardChanges())return;
        var d=new OpenFileDialog{Title="복구할 자동 저장 선택",InitialDirectory=_autosave.DirectoryPath,Filter="자동 저장|*.recovery.json",FileName=file};if(d.ShowDialog()!=true)return;
        var recovery=AutoSaveStore.Read(d.FileName);_session.Restore(FilmCreatorProjectSerializer.Deserialize(recovery.ProjectJson));RefreshStoryboard();StatusText="자동 저장을 복구했습니다. 다른 이름으로 저장하세요.";
    }
    public bool HasRecovery=>_autosave.Candidates().Any();
    public void FinishSession(){_autosaveTimer?.Stop();_autosave.Clear();if(_previewFile is not null)TryRemove(_previewFile);}
    static void TryRemove(string file){try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}}
    static string FindFfmpeg()
    {
        string local=Path.Combine(AppContext.BaseDirectory,"tools","ffmpeg.exe");
        if(File.Exists(local))return local;throw new FileNotFoundException("영상 처리 도구를 찾을 수 없습니다. tools/ffmpeg.exe를 확인하세요.");
    }
    ExportProfile? ChooseProfile()
    {
        var f=new StudioForm("동영상 저장 설정");f.Text("width","가로 해상도",_session.Project.Settings.StandardAspect?960:1280);f.Text("height","세로 해상도",720);f.Text("fps","초당 프레임",30);f.Text("video","영상 화질 (kbps)",6000);f.Text("audio","소리 화질 (kbps)",192);ExportProfile? profile=null;
        f.ValidateInput=()=>{profile=new(f.Integer("width",160,3840),f.Integer("height",120,2160),f.Integer("fps",1,60),f.Integer("video",100,100000),f.Integer("audio",32,512));profile.Validate();double desired=_session.Project.Settings.StandardAspect?4d/3:16d/9;if(Math.Abs((double)profile.Width/profile.Height-desired)>0.015)throw new InvalidOperationException("작품 화면 비율과 맞는 해상도를 입력하세요. 화면 비율은 작품 설정에서 바꿀 수 있습니다.");return true;};return f.ShowDialog()==true?profile:null;
    }
    async void RenderMovie(bool preview,bool snapshot, double? rangeStart=null,double? rangeDuration=null)
    {
        string? work=null;
        bool started=false, previewReady=false, previousWhole=_wholePreview; double previousPosition=Preview.Position;
        try
        {
            if(_session.Project.Main.Count==0){_dialogs.ShowWarning("영상이나 사진을 먼저 추가하세요.");return;}
            var profile=preview||snapshot?new ExportProfile(_session.Project.Settings.StandardAspect?640:640,_session.Project.Settings.StandardAspect?480:360,30,1800,128):ChooseProfile();if(profile is null)return;
            string? destination=null;double position=MoviePosition();
            if(!preview){var dialog=new SaveFileDialog{Title=snapshot?"현재 화면을 사진으로 저장":"동영상 내보내기",Filter=snapshot?"PNG 이미지|*.png":"MP4 동영상|*.mp4",DefaultExt=snapshot?".png":".mp4",FileName=_session.DisplayName};if(dialog.ShowDialog()!=true)return;destination=dialog.FileName;}
            var project=FilmCreatorProjectSerializer.Deserialize(FilmCreatorProjectSerializer.Serialize(_session.Project));
            if(destination is not null&&(project.MediaItems.Any(m=>string.Equals(m.FilePath,destination,StringComparison.OrdinalIgnoreCase))||Timeline.UsesUltraKeyBackground(project,destination)||string.Equals(_session.FilePath,destination,StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("원본이나 프로젝트 위에 저장할 수 없습니다.");
            Timeline.Validate(project);Preview.Unload();started=true;IsBusy=true;_renderCancellation=new();CommandManager.InvalidateRequerySuggested();
            work=Path.Combine(DataFolder,"RenderWork",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(work);
            double renderStart = snapshot ? Math.Clamp(Math.Floor(position * profile.Fps)/profile.Fps,0,Math.Max(0,project.GetMainDuration()-1d/profile.Fps)) : rangeStart ?? 0;
            double? renderDuration = snapshot ? 1d/profile.Fps : rangeDuration;
            var text=project.Titles.Where(t => Timeline.TextStart(project,t) < renderStart+(renderDuration??double.PositiveInfinity) && Timeline.TextStart(project,t)+t.Duration>renderStart).Select(t=>TextRasterizer.Render(t,profile,work)).ToList();
            string output=preview||snapshot?Path.Combine(work,"movie.mp4"):destination!;
            var runner=new FfmpegRunner(FindFfmpeg());var progress=new Progress<double>(n=>StatusText=$"{(preview?"전체 미리보기 준비":"영상 저장")} {n:P0} · 작업 메뉴에서 취소할 수 있습니다.");
            await new MovieRenderer(runner).RenderAsync(project,profile,text,output,progress,_renderCancellation.Token,renderStart,renderDuration);
            if(snapshot)
            {
                string frame=Path.Combine(work,"frame.png");await runner.RunAsync(["-hide_banner","-loglevel","error","-y","-ss","0","-i",output,"-frames:v","1",frame],_renderCancellation.Token);File.Move(frame,destination!,true);StatusText="사진을 저장했습니다: "+destination;
            }
            else if(preview)
            {
                string cache=Path.Combine(DataFolder,"Preview");Directory.CreateDirectory(cache);string next=Path.Combine(cache,Guid.NewGuid().ToString("N")+".mp4");File.Move(output,next);if(_previewFile is not null)TryRemove(_previewFile);_previewFile=next;
                _previewOrigin=renderStart; _previewDuration=Math.Min(renderDuration??project.GetMainDuration(),project.GetMainDuration()-renderStart);
                _rangePreview=rangeStart.HasValue;
                var media=new MediaItem(1,next,MediaType.Video,_previewDuration,profile.Width,profile.Height,profile.Fps);Preview.Load(new Clip(1,1),media);SetPreviewMode(true);previewReady=true;StatusText=_rangePreview?"선택 구간 준비 완료":"전체 미리보기 준비 완료";
            }
            else StatusText="동영상을 저장했습니다: "+destination;
        }
        catch(OperationCanceledException){StatusText="작업을 취소했습니다. 기존 저장 파일은 유지됩니다.";}
        catch(Exception ex){_dialogs.ShowError(ex.Message);StatusText="영상 처리에 실패했습니다.";}
        finally
        {
            IsBusy=false;_renderCancellation?.Dispose();_renderCancellation=null;
            if(started && (!preview || !previewReady))
            {
                if(previousWhole && _previewFile is not null && File.Exists(_previewFile))
                {
                    var media=new MediaItem(1,_previewFile,MediaType.Video,_previewDuration,640,_session.Project.Settings.StandardAspect?480:360,30);
                    Preview.Load(new Clip(1,1),media,previousPosition,true);SetPreviewMode(true);
                }
                else {Preview.Load(SelectedItem?.Clip,SelectedItem?.MediaItem,previousPosition,true);SetPreviewMode(false);}
            }
            if(work is not null){try{Directory.Delete(work,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
