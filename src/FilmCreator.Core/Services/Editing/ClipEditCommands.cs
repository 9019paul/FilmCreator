using FilmCreator.Core.Models;
using FilmCreator.Core.Services.Preview;

namespace FilmCreator.Core.Services.Editing;

/// <summary>
/// 분할·다듬기가 가능한지 미리 검사한다. 문제가 있으면 사용자에게 보여 줄 문장을, 괜찮으면 null을 돌려준다.
/// </summary>
public static class ClipEditRules
{
    /// <summary>
    /// 편집 결과 clip이 가져야 하는 최소 길이(초). Movie Maker의 실제 최소 길이는 확인되지 않았으므로
    /// FilmCreator가 정한 값이다[MM-U011].
    /// </summary>
    public const double MinimumClipSeconds = 1d / 60;

    public static string? CheckSplit(Project project, int clipId, double sourceTime)
    {
        if (!TryGetVideo(project, clipId, out Clip? clip, out MediaItem? media, out string? error))
            return error;
        ClipPlaybackRange range = ClipPlaybackRange.ForVideo(clip!, media!);
        if (range.SourceEnd <= range.SourceStart)
            return "영상 길이를 알 수 없어 분할할 수 없습니다.";
        if (!double.IsFinite(sourceTime)
            || (sourceTime - range.SourceStart) / range.Speed + 1e-8 < MinimumClipSeconds
            || (range.SourceEnd - sourceTime) / range.Speed + 1e-8 < MinimumClipSeconds)
            return $"분할 지점이 처음이나 끝에 너무 가깝습니다. 양쪽 모두 {MinimumClipSeconds:0.0#}초 이상이어야 합니다.";
        return null;
    }

    /// <param name="outTime">새 OutTime. 0이면 "원본 끝까지".</param>
    public static string? CheckTrim(Project project, int clipId, double inTime, double outTime)
    {
        if (!TryGetVideo(project, clipId, out Clip? clip, out MediaItem? media, out string? error))
            return error;
        if (!double.IsFinite(inTime) || !double.IsFinite(outTime) || inTime < 0 || outTime < 0)
            return "시간 값이 올바르지 않습니다.";
        double end = outTime > 0 ? outTime : media!.Duration;
        if (media!.Duration > 0 && end > media.Duration + 1e-6)
            return "끝 지점이 원본 길이를 넘습니다.";
        if ((end - inTime) / clip!.Speed + 1e-8 < MinimumClipSeconds)
            return $"시작 지점은 끝 지점보다 {MinimumClipSeconds:0.0#}초 이상 앞이어야 합니다.";
        return null;
    }

    private static bool TryGetVideo(Project project, int clipId, out Clip? clip, out MediaItem? media, out string? error)
    {
        clip = project.GetClip(clipId);
        media = clip is null ? null : project.GetMediaItem(clip.MediaItemId);
        error = null;
        if (clip is null || media is null)
            error = "선택한 항목이 없습니다.";
        else if (media.MediaType != MediaType.Video)
            error = "영상만 분할하거나 다듬을 수 있습니다.";
        return error is null;
    }
}

/// <summary>
/// 분할: 원본을 복제하지 않고, 같은 MediaItem을 참조하는 두 Clip으로 원본 구간을 나눈다[MM-W007].
/// 앞 Clip은 OutTime=분할 지점, 새 뒤 Clip은 InTime=분할 지점·OutTime=원래 끝(명시값)이며 Main에서 바로 뒤에 놓인다.
/// 분할 지점의 프레임 맞춤은 호출하는 쪽에서 한다(<see cref="FrameTime.Snap"/>).
/// 다시 실행(Redo)하면 같은 Clip Id를 다시 쓴다(Movie Maker는 새 Id를 썼다[MM-W012] — 의미상 차이 없음).
/// </summary>
public sealed class SplitClipCommand : IEditCommand
{
    private readonly Project _project;
    private readonly int _clipId;
    private readonly double _sourceTime;
    private double _originalOutTime;
    private Clip? _secondClip;
    private ClipStyle? _originalStyle;

    public SplitClipCommand(Project project, int clipId, double sourceTime)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        string? problem = ClipEditRules.CheckSplit(project, clipId, sourceTime);
        if (problem is not null)
            throw new InvalidOperationException(problem);
        _clipId = clipId;
        _sourceTime = sourceTime;
    }

    public string Name => "분할";

    /// <summary>분할로 생긴 뒤쪽 Clip(실행 후).</summary>
    public Clip? SecondClip => _secondClip;

    public void Do()
    {
        Clip first = _project.GetClip(_clipId) ?? throw new InvalidOperationException("분할할 Clip이 없습니다.");
        MediaItem media = _project.GetMediaItem(first.MediaItemId)!;
        int index = _project.Main.IndexOf(_clipId);
        if (index < 0)
            throw new InvalidOperationException("스토리보드에 없는 Clip은 분할할 수 없습니다.");

        ClipPlaybackRange range = ClipPlaybackRange.ForVideo(first, media);
        _originalOutTime = first.OutTime;
        _originalStyle = first.Style.Copy();

        if (_secondClip is null)
        {
            _secondClip = _project.CreateClip(media, _sourceTime, range.SourceEnd, first.Speed);
            _secondClip.Style = first.Style.Copy();
            if (first.Style.Layer is {} layer)
                _secondClip.Style.Layer = layer with { SourceIn = layer.SourceIn + (_sourceTime - first.InTime) / first.Speed, MotionOffset=layer.MotionOffset+(_sourceTime-first.InTime)/first.Speed };
            _secondClip.Style.Transition = TransitionKind.None;
            _project.PlaceOnMain(_secondClip.Id, index + 1);
        }
        else
        {
            _project.InsertClip(_secondClip, index + 1);
        }

        first.OutTime = _sourceTime;
        first.Style.FadeOut = 0;
        first.Style.FadeIn = Math.Min(first.Style.FadeIn, first.GetProjectDuration(media));
        _secondClip.Style.FadeIn = 0;
        _secondClip.Style.FadeOut = Math.Min(_secondClip.Style.FadeOut, _secondClip.GetProjectDuration(media));
    }

    public void Undo()
    {
        if (_secondClip is null)
            return;
        _project.RemoveClip(_secondClip.Id);
        Clip? first = _project.GetClip(_clipId);
        if (first is not null)
        {
            first.OutTime = _originalOutTime;
            if (_originalStyle is not null) first.Style = _originalStyle.Copy();
        }
    }
}

/// <summary>
/// 다듬기: 원본 파일은 건드리지 않고 Clip의 InTime/OutTime만 바꾼다[MM-W006].
/// </summary>
public sealed class TrimClipCommand : IEditCommand
{
    private readonly Project _project;
    private readonly int _clipId;
    private readonly double _newIn;
    private readonly double _newOut;
    private double _oldIn;
    private double _oldOut;
    private ClipStyle? _oldStyle;

    public TrimClipCommand(Project project, int clipId, double newInTime, double newOutTime, string name = "다듬기")
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        string? problem = ClipEditRules.CheckTrim(project, clipId, newInTime, newOutTime);
        if (problem is not null)
            throw new InvalidOperationException(problem);
        Clip clip = project.GetClip(clipId)!;
        _clipId = clipId;
        _oldIn = clip.InTime;
        _oldOut = clip.OutTime;
        _newIn = newInTime;
        _newOut = newOutTime;
        Name = name;
    }

    public string Name { get; }

    public void Do()
    {
        Clip clip = _project.GetClip(_clipId) ?? throw new InvalidOperationException("다듬을 Clip이 없습니다.");
        _oldIn = clip.InTime;
        _oldOut = clip.OutTime;
        _oldStyle = clip.Style.Copy();
        clip.InTime = _newIn;
        clip.OutTime = _newOut;
        double duration = clip.GetProjectDuration(_project.GetMediaItem(clip.MediaItemId));
        double fades = clip.Style.FadeIn + clip.Style.FadeOut;
        if (fades > duration) { clip.Style.FadeIn *= duration / fades; clip.Style.FadeOut *= duration / fades; }
    }

    public void Undo()
    {
        Clip? clip = _project.GetClip(_clipId);
        if (clip is null)
            return;
        clip.InTime = _oldIn;
        clip.OutTime = _oldOut;
        if (_oldStyle is not null) clip.Style = _oldStyle.Copy();
    }
}

/// <summary>스토리보드 순서 변경.</summary>
public sealed class MoveClipCommand : IEditCommand
{
    private readonly Project _project;
    private readonly int _fromIndex;
    private readonly int _toIndex;

    public MoveClipCommand(Project project, int fromIndex, int toIndex)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _fromIndex = fromIndex;
        _toIndex = toIndex;
    }

    public string Name => "순서 변경";

    public void Do() => _project.Main.Move(_fromIndex, _toIndex);

    public void Undo() => _project.Main.Move(_toIndex, _fromIndex);
}

/// <summary>
/// 비디오·사진 추가. 가져오기는 이미 반영된 뒤에 <see cref="EditHistory.Push"/>로 기록한다.
/// 실행 취소하면 추가된 Clip과(이번에 처음 등록된) 원본 항목을 뺀다.
/// </summary>
public sealed class AddClipsCommand : IEditCommand
{
    private readonly Project _project;
    private readonly List<(Clip Clip, int Index)> _placed;
    private readonly List<MediaItem> _addedMedia;

    public AddClipsCommand(Project project, IEnumerable<Clip> addedClips, IEnumerable<MediaItem> addedMediaItems)
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _placed = addedClips
            .Select(c => (c, project.Main.IndexOf(c.Id)))
            .Where(p => p.Item2 >= 0)
            .OrderBy(p => p.Item2)
            .ToList();
        _addedMedia = addedMediaItems.ToList();
    }

    public string Name => "비디오 및 사진 추가";

    public void Do()
    {
        foreach (MediaItem media in _addedMedia)
        {
            if (_project.GetMediaItem(media.Id) is null)
                _project.AddExistingMediaItem(media);
        }
        foreach ((Clip clip, int index) in _placed)
            _project.InsertClip(clip, Math.Min(index, _project.Main.Count));
    }

    public void Undo()
    {
        foreach ((Clip clip, _) in Enumerable.Reverse(_placed))
            _project.RemoveClip(clip.Id);
        foreach (MediaItem media in _addedMedia)
            _project.RemoveMediaItem(media.Id);
    }
}
