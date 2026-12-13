using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services.Serialization;
namespace FilmCreator.Core.Services;

public static class WlmpImporter
{
    private static double N(XElement e,string name,double fallback=0) => double.TryParse((string?)e.Attribute(name),NumberStyles.Float,CultureInfo.InvariantCulture,out var v) && double.IsFinite(v) ? v : fallback;
    private static string S(XElement e,string name,string fallback="") => (string?)e.Attribute(name) ?? fallback;
    private static XElement? Property(XElement e,string name) => e.Element("BoundProperties")?.Elements().FirstOrDefault(p=>S(p,"Name")==name);
    private static double P(XElement e,string name,double fallback=0) => Property(e,name) is {} p ? N(p,"Value",fallback) : fallback;
    private static string[] Values(XElement e,string name) => Property(e,name)?.Elements().Select(p=>S(p,"Value")).ToArray() ?? [];
    public static ProjectLoadResult Load(string filename)
    {
        using var reader=XmlReader.Create(filename,new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=20_000_000 });
        var root=XDocument.Load(reader).Root ?? throw new InvalidDataException("WLMP 내용이 없습니다.");
        if(root.Name.LocalName!="Project") throw new InvalidDataException("WLMP 프로젝트가 아닙니다.");
        var project=new Project(S(root,"name","가져온 프로젝트"));
        var warnings=new List<string>();
        var mediaMap=new Dictionary<int,MediaItem>();
        foreach(var e in root.Element("MediaItems")?.Elements("MediaItem") ?? [])
        {
            int id=(int)N(e,"id"); var type=(MediaType)(int)N(e,"mediaItemType");
            if(type is not (MediaType.Video or MediaType.Image or MediaType.Audio)) {warnings.Add($"원본 {id}: 지원하지 않는 종류");continue;}
            string file=S(e,"filePath"); if(!Path.IsPathRooted(file)) file=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(filename))!,file));
            mediaMap[id]=project.AddMediaItem(file,type,N(e,"duration"),(int)N(e,"arWidth"),(int)N(e,"arHeight"));
        }
        var extents=(root.Element("Extents")?.Elements() ?? []).ToDictionary(e=>(int)N(e,"extentID"));
        foreach(var ph in root.Element("BoundPlaceholders")?.Elements("BoundPlaceholder") ?? [])
        {
            string slot=S(ph,"placeholderID"); if(!Enum.TryParse<TrackKind>(slot,out var kind)) continue;
            if(!extents.TryGetValue((int)N(ph,"extentID"),out var selector)) continue;
            double cursor=0;
            foreach(var reference in selector.Element("ExtentRefs")?.Elements("ExtentRef") ?? [])
            {
                if(!extents.TryGetValue((int)N(reference,"id"),out var e)) { warnings.Add("없는 장면 참조를 건너뛰었습니다."); continue; }
                double start=cursor+N(e,"gapBefore"); double duration=N(e,"duration",7);
                if(kind==TrackKind.Main && N(e,"gapBefore")!=0) warnings.Add("주 영상 트랙의 빈 시간은 변환하지 않았습니다.");
                if(kind==TrackKind.Text)
                {
                    var effect=e.Element("Effects")?.Element("TextEffect");
                    if(effect is not null)
                    {
                        var text=new TextOverlay { Text=string.Join("\n",Values(effect,"string")),Start=start,Duration=duration,FontFamily=Values(effect,"family").FirstOrDefault() ?? "Malgun Gothic",FontSize=Math.Clamp(P(effect,"size",0.8)*60,8,200),Motion=S(effect,"effectTemplateID").Contains("Scroll")?TextMotion.Scroll:TextMotion.None };
                        var colors=Values(effect,"color");
                        if(colors.Length>=3) { var rgb=colors.Take(3).Select(x=>(byte)Math.Clamp(double.Parse(x,CultureInfo.InvariantCulture)*255,0,255)).ToArray(); text.Color=$"#{rgb[0]:X2}{rgb[1]:X2}{rgb[2]:X2}"; }
                        project.Titles.Add(text);
                        warnings.Add("WLMP 글꼴 크기·위치·애니메이션은 FilmCreator 방식으로 변환되었습니다.");
                    }
                    cursor=start+duration; continue;
                }
                MediaItem? media=null;
                if(e.Name.LocalName=="TitleClip" && kind==TrackKind.Main)
                    media=project.AddMediaItem("color:#000000",MediaType.Image,0,1280,720);
                else mediaMap.TryGetValue((int)N(e,"mediaItemID"),out media);
                if(media is null) {warnings.Add($"지원하지 않는 장면 {e.Name.LocalName}을 건너뛰었습니다.");continue;}
                var clip=project.CreateClip(media);
                clip.Duration=media.MediaType==MediaType.Image?duration:0;
                clip.InTime=N(e,"inTime"); clip.OutTime=N(e,"outTime"); clip.Speed=N(e,"speed",1);
                clip.Style.StartTime=start;
                clip.Style.Rotation=(int)P(e,"rotateStepNinety")*90;
                clip.Style.Volume=P(e,"Volume",1);
                clip.Style.Muted=S(Property(e,"Mute") ?? new XElement("x"),"Value")=="true";
                var transition=e.Element("Transitions")?.Elements().FirstOrDefault();
                if(transition is not null)
                {
                    if(S(transition,"effectTemplateID")=="CrossfadeTransitionTemplate") {clip.Style.Transition=TransitionKind.Fade;clip.Style.TransitionSeconds=N(transition,"duration",1.5);}
                    else warnings.Add("지원하지 않는 전환을 생략했습니다: "+S(transition,"effectTemplateID"));
                }
                if(e.Element("Effects")?.Elements().Any()==true) warnings.Add("일부 WLMP 영상·오디오 효과는 변환되지 않습니다.");
                project.AppendClipReference(project.GetOrAddTrack(kind),clip.Id);
                cursor=start+clip.GetProjectDuration(media);
            }
        }
        var aspect=Values(root,"AspectRatio").FirstOrDefault();
        project.Settings.StandardAspect=double.TryParse(aspect,NumberStyles.Float,CultureInfo.InvariantCulture,out var ratio) && ratio<1.5;
        string emphasis = (string?)root.Element("AudioDuckingProperties")?.Attribute("emphasisPlaceholderID") ?? "";
        project.Settings.Emphasis = emphasis switch { "Main" => AudioEmphasis.Video, "SoundTrack" => AudioEmphasis.Music, "Narration" => AudioEmphasis.Narration, _ => AudioEmphasis.None };
        if (project.Settings.Emphasis != AudioEmphasis.None) warnings.Add("소리 강조는 FilmCreator의 고정 감쇠 방식으로 변환했습니다. 원본과 같은 감쇠 곡선은 아닙니다.");
        // Old themes and proprietary shaders are never silently reported as reproduced.
        if(S(root,"themeId","0")!="0") warnings.Add("원본 자동 테마는 변환하지 않았습니다. 장면과 지원되는 속성만 가져왔습니다.");
        warnings.Add("WLMP 가져오기는 기본 장면·자르기·속도·음악·글자·겹침 전환을 지원합니다. 원본 효과 전체의 동일 재현은 지원하지 않습니다.");
        return new(project,warnings.Distinct().ToList());
    }
}
