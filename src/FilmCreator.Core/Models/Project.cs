namespace FilmCreator.Core.Models;

/// <summary>
/// FilmCreator 프로젝트 한 개의 전체 상태.
/// Movie Maker에서 관측한 구조(원본 표 / 편집 조각 표 / 시간 슬롯별 순서 참조)를 현대적인 형태로 옮긴 것이다
/// [MM-W002~W004]. 원본 XML 구조를 그대로 복사하지는 않는다.
/// <code>
/// Project
///  ├─ MediaItems : 원본 파일들 (Id 1,2,3…)
///  ├─ Clips      : 편집 인스턴스들 (별도 Id 1,2,3…, 각자 MediaItemId 참조)
///  └─ Tracks     : Main(스토리보드) = Clip Id의 순서 목록  (향후 SoundTrack/Narration/Text 추가)
/// </code>
/// </summary>
public sealed class Project
{
    public const string DefaultName = "제목 없음";

    private readonly List<MediaItem> _mediaItems = new();
    private readonly Dictionary<int, MediaItem> _mediaById = new();
    private readonly List<Clip> _clips = new();
    private readonly Dictionary<int, Clip> _clipById = new();
    private readonly List<Track> _tracks = new();
    private int _nextMediaItemId = 1;
    private int _nextClipId = 1;

    public Project(string? name = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? DefaultName : name;
        _tracks.Add(new Track(TrackKind.Main));
    }

    public string Name { get; set; }
    public MovieSettings Settings { get; set; } = new();
    public List<TextOverlay> Titles { get; } = new();

    public IReadOnlyList<MediaItem> MediaItems => _mediaItems;

    public IReadOnlyList<Clip> Clips => _clips;

    public IReadOnlyList<Track> Tracks => _tracks;

    /// <summary>주 스토리보드(사진·영상) 슬롯. 항상 존재한다.</summary>
    public Track Main => GetTrack(TrackKind.Main)!;

    public Track? GetTrack(TrackKind kind) => _tracks.FirstOrDefault(t => t.Kind == kind);

    public MediaItem? GetMediaItem(int id) => _mediaById.GetValueOrDefault(id);

    public Clip? GetClip(int id) => _clipById.GetValueOrDefault(id);

    /// <summary>새 원본을 등록하고 다음 MediaItem Id를 부여한다.</summary>
    public MediaItem AddMediaItem(string filePath, MediaType mediaType, double duration, int width, int height, double frameRate = 0)
    {
        var item = new MediaItem(_nextMediaItemId, filePath, mediaType, duration, width, height, frameRate);
        RestoreMediaItem(item);
        return item;
    }

    /// <summary>같은 파일(전체 경로, 대소문자 무시)을 이미 등록했으면 그 MediaItem을 돌려준다.</summary>
    public MediaItem? FindMediaItemByPath(string filePath)
    {
        string target = NormalizePath(filePath);
        return _mediaItems.FirstOrDefault(m =>
            string.Equals(NormalizePath(m.FilePath), target, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// MediaItem을 참조하는 새 Clip을 기본값으로 만들어 Clip 표에 넣는다(어느 트랙에도 아직 배치하지 않음).
    /// 사진: Duration=7. 영상: InTime=0, OutTime=0(원본 끝까지), Speed=1.
    /// </summary>
    public Clip CreateClip(MediaItem mediaItem)
    {
        ArgumentNullException.ThrowIfNull(mediaItem);
        if (!ReferenceEquals(GetMediaItem(mediaItem.Id), mediaItem))
            throw new InvalidOperationException("이 프로젝트에 등록되지 않은 MediaItem입니다.");

        double duration = mediaItem.MediaType == MediaType.Image ? Clip.DefaultImageDuration : 0;
        var clip = new Clip(_nextClipId, mediaItem.Id, duration, inTime: 0, outTime: 0, speed: 1.0);
        RestoreClip(clip);
        return clip;
    }

    /// <summary>새 Clip을 만들어 스토리보드(Main)의 <paramref name="index"/> 위치(생략 시 맨 끝)에 넣는다.</summary>
    public Clip AddToMain(MediaItem mediaItem, int? index = null)
    {
        int insertAt = index ?? Main.Count;
        if (insertAt < 0 || insertAt > Main.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "삽입 위치가 범위를 벗어났습니다.");

        var clip = CreateClip(mediaItem);
        Main.Insert(insertAt, clip.Id);
        return clip;
    }

    /// <summary>
    /// 원본 구간을 지정해 새 Clip을 만들어 Clip 표에 넣는다(트랙에는 아직 배치하지 않음).
    /// 분할(Split)에서 같은 MediaItem을 참조하는 두 번째 Clip을 만들 때 쓴다[MM-W007].
    /// </summary>
    public Clip CreateClip(MediaItem mediaItem, double inTime, double outTime, double speed)
    {
        Clip clip = CreateClip(mediaItem);
        clip.InTime = inTime;
        clip.OutTime = outTime;
        clip.Speed = speed;
        return clip;
    }

    /// <summary>Clip 표에 있지만 어느 트랙에도 없는 Clip을 Main의 <paramref name="index"/> 위치에 놓는다.</summary>
    public void PlaceOnMain(int clipId, int index)
    {
        if (GetClip(clipId) is null)
            throw new InvalidOperationException($"없는 Clip {clipId}입니다.");
        if (IsClipPlacedOnAnyTrack(clipId))
            throw new InvalidOperationException($"Clip {clipId}은(는) 이미 배치되어 있습니다.");
        Main.Insert(index, clipId);
    }

    /// <summary>
    /// Clip을 모든 트랙과 Clip 표에서 뺀다(원본 MediaItem은 그대로). 빼기 전 Main에서의 위치를 돌려준다(없었으면 -1).
    /// 실행 취소에서 쓰며, 같은 Clip 객체를 <see cref="InsertClip"/>으로 되돌려 놓을 수 있다.
    /// </summary>
    public int RemoveClip(int clipId)
    {
        if (!_clipById.TryGetValue(clipId, out Clip? clip))
            return -1;
        int mainIndex = Main.IndexOf(clipId);
        if (mainIndex>=0)
        {
            foreach(var dependent in _clips.Where(c=>c.Style.AnchorClipId==clipId).ToArray())RemoveClip(dependent.Id);
            Titles.RemoveAll(t=>t.AnchorClipId==clipId);
        }
        foreach (Track track in _tracks)
            track.Remove(clipId);
        _clips.Remove(clip);
        _clipById.Remove(clipId);
        return mainIndex;
    }

    /// <summary><see cref="RemoveClip"/>으로 뺐던 Clip 객체를 Clip 표와 Main의 <paramref name="index"/> 위치에 되돌린다.</summary>
    public void InsertClip(Clip clip, int index)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (index < 0 || index > Main.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "삽입 위치가 범위를 벗어났습니다.");
        RestoreClip(clip);
        Main.Insert(index, clip.Id);
    }

    /// <summary>어떤 Clip도 쓰지 않는 원본을 목록에서 뺀다. 사용 중이면 false.</summary>
    public bool RemoveMediaItem(int mediaItemId)
    {
        if (SavedRanges.Any(r=>r.MediaId==mediaItemId) || CountClipsUsing(mediaItemId) > 0 || !_mediaById.TryGetValue(mediaItemId, out MediaItem? item))
            return false;
        _mediaItems.Remove(item);
        _mediaById.Remove(mediaItemId);
        return true;
    }

    /// <summary><see cref="RemoveMediaItem"/>으로 뺐던 원본을 되돌린다.</summary>
    public void AddExistingMediaItem(MediaItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        RestoreMediaItem(item);
    }

    /// <summary>스토리보드 순서대로 정렬된 Clip 목록.</summary>
    public IReadOnlyList<Clip> GetMainClips() => Main.ClipIds.Select(id => _clipById[id]).ToList();

    /// <summary>스토리보드 전체 길이(초). 전환 겹침을 반영한다.</summary>
    public double GetMainDuration() => FilmCreator.Core.Services.Timeline.Build(this).LastOrDefault()?.End ?? 0;

    public List<SavedRange> SavedRanges {get;} = [];
    public int CountClipsUsing(int mediaItemId) => _clips.Count(c => c.MediaItemId == mediaItemId);

    // ---- 아래는 저장 파일에서 상태를 복원할 때만 쓰는 내부 API ----

    internal void RestoreMediaItem(MediaItem item)
    {
        if (_mediaById.ContainsKey(item.Id))
            throw new InvalidOperationException($"MediaItem Id {item.Id}가 중복되었습니다.");
        _mediaItems.Add(item);
        _mediaById.Add(item.Id, item);
        _nextMediaItemId = Math.Max(_nextMediaItemId, item.Id + 1);
    }

    internal void RestoreClip(Clip clip)
    {
        if (_clipById.ContainsKey(clip.Id))
            throw new InvalidOperationException($"Clip Id {clip.Id}가 중복되었습니다.");
        if (!_mediaById.ContainsKey(clip.MediaItemId))
            throw new InvalidOperationException($"Clip {clip.Id}이(가) 없는 MediaItem {clip.MediaItemId}을(를) 참조합니다.");
        _clips.Add(clip);
        _clipById.Add(clip.Id, clip);
        _nextClipId = Math.Max(_nextClipId, clip.Id + 1);
    }

    public Track GetOrAddTrack(TrackKind kind)
    {
        var track = GetTrack(kind);
        if (track is null)
        {
            track = new Track(kind);
            _tracks.Add(track);
        }
        return track;
    }

    internal bool IsClipPlacedOnAnyTrack(int clipId) => _tracks.Any(t => t.Contains(clipId));

    public void AppendClipReference(Track track, int clipId)
    {
        if (!_clipById.ContainsKey(clipId))
            throw new InvalidOperationException($"없는 Clip {clipId}을(를) 트랙에 넣을 수 없습니다.");
        track.Insert(track.Count, clipId);
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
