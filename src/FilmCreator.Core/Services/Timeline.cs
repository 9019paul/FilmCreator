using FilmCreator.Core.Models;
namespace FilmCreator.Core.Services;

public sealed record TimelineEntry(Clip Clip, double Start, double Duration, double Overlap)
{
    public double End => Start + Duration;
}

public static class Timeline
{
    // Each boundary can consume at most half of either clip. This avoids triple overlaps.
    public static IReadOnlyList<TimelineEntry> Build(Project project)
    {
        var result = new List<TimelineEntry>();
        foreach (var clip in project.GetMainClips())
        {
            double duration = clip.GetProjectDuration(project.GetMediaItem(clip.MediaItemId));
            var previous = result.LastOrDefault();
            double overlap = previous is null || clip.Style.Transition == TransitionKind.None ? 0
                : Math.Max(0, Math.Min(clip.Style.TransitionSeconds, Math.Min(duration, previous.Duration) / 2));
            result.Add(new(clip, (previous?.End ?? 0) - overlap, duration, overlap));
        }
        return result;
    }

    public static double AnchorStart(Project project, int? id) =>
        id is null ? 0 : Build(project).FirstOrDefault(e=>e.Clip.Id==id)?.Start ?? 0;

    public static double AudioStart(Project project,Clip clip) => AnchorStart(project,clip.Style.AnchorClipId)+clip.Style.StartTime;
    public static double TextStart(Project project,TextOverlay title) => AnchorStart(project,title.AnchorClipId)+title.Start;

    public static void Validate(Project project)
    {
        if (project.Main.Count == 0) throw new InvalidOperationException("영상이나 사진을 먼저 추가하세요.");
        foreach (var clip in project.Clips)
        {
            var media = project.GetMediaItem(clip.MediaItemId)!;
            if (!media.FilePath.StartsWith("color:", StringComparison.Ordinal) && !File.Exists(media.FilePath)) throw new InvalidOperationException($"원본을 찾을 수 없습니다: {media.FilePath}");
            double end = clip.OutTime > 0 ? clip.OutTime : media.Duration;
            if (media.MediaType != MediaType.Image && (end > media.Duration + 0.01 || end <= clip.InTime))
                throw new InvalidOperationException("원본 구간을 확인하세요.");
            double length = clip.GetProjectDuration(media);
            if (!double.IsFinite(length) || length + 1e-8 < (project.Main.Contains(clip.Id) ? 1d/60 : 0.001) || clip.Speed < 0.125 || clip.Speed > 8)
                throw new InvalidOperationException("영상은 1/60초 이상, 소리는 0.001초 이상, 속도는 0.125~8배여야 합니다.");
            var s = clip.Style;
            if (!Valid(s.PitchSemitones,-24,24))
                throw new InvalidOperationException("음높이는 -24~24반음 범위여야 합니다.");
            if (s.Layer is {} layer && (!project.Main.Contains(clip.Id) || !File.Exists(layer.FilePath)
                || !Valid(layer.X,-1,1) || !Valid(layer.Y,-1,1) || !Valid(layer.Width,0.01,2)
                || (layer.EndX is double x && !Valid(x,-1,1)) || (layer.EndY is double y && !Valid(y,-1,1))
                || !Valid(layer.MoveSeconds,0.001,86400) || !Valid(layer.MotionOffset,0,86400)
                || !Valid(layer.SourceIn,0,86400) || (layer.KeyColor is not null && !UltraKeySettings.IsKeyColor(layer.KeyColor))))
                throw new InvalidOperationException("겹친 영상의 파일과 위치를 확인하세요.");
            if (s.UltraKey is { } key &&
                (!project.Main.Contains(clip.Id) || media.MediaType is not (MediaType.Image or MediaType.Video)
                 || !UltraKeySettings.IsKeyColor(key.KeyColor) || !UltraKeySettings.IsBackgroundImage(key.BackgroundPath)))
                throw new InvalidOperationException("Ultra Key 설정을 확인하세요. 장면 속성에서 배경 이미지와 키 색상을 다시 지정할 수 있습니다.");
            if (s.UltraKey is { } settings && !File.Exists(settings.BackgroundPath))
                throw new InvalidOperationException($"Ultra Key 배경을 찾을 수 없습니다. 장면 속성에서 다시 선택하세요.\n{settings.BackgroundPath}");
            if (!Valid(s.Volume,0,2) || !Valid(s.FadeIn,0,length) || !Valid(s.FadeOut,0,length)
                || s.FadeIn+s.FadeOut > length || !Valid(s.StartTime,0,86400)
                || !Valid(s.Brightness,-1,1) || !Valid(s.TransitionSeconds,0,30) || s.Rotation % 90 != 0
                || !Enum.IsDefined(s.Effect) || !Enum.IsDefined(s.Transition))
                throw new InvalidOperationException("음량·시간·효과 설정을 확인하세요.");
        }
        if (!Valid(project.Settings.BackgroundGain,0,1) || !Enum.IsDefined(project.Settings.Emphasis)) throw new InvalidOperationException("소리 강조 설정을 확인하세요.");
        foreach (var t in project.Titles)
            if (!Valid(t.Start,0,86400) || !Valid(t.Duration,0.1,86400) || !Valid(t.FontSize,8,200)
                || !Valid(t.X,0,1) || !Valid(t.Y,0,1) || !Valid(t.Width,0.05,1) || !Enum.IsDefined(t.Motion))
                throw new InvalidOperationException("자막의 시간·크기·위치를 확인하세요.");
    }

    public static bool UsesUltraKeyBackground(Project project, string path)
    {
        string fullPath = Path.GetFullPath(path);
        return project.GetMainClips().Any(clip => clip.Style.Layer is {} layer &&
            string.Equals(Path.GetFullPath(layer.FilePath),fullPath,StringComparison.OrdinalIgnoreCase)) ||
            project.GetMainClips().Any(clip => clip.Style.UltraKey is { } key &&
            File.Exists(key.BackgroundPath) &&
            string.Equals(Path.GetFullPath(key.BackgroundPath), fullPath, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Valid(double value,double min,double max) => double.IsFinite(value) && value>=min && value<=max;
}
