namespace FilmCreator.Core.Models;

/// <summary>
/// 시간 슬롯 종류. 이름은 Movie Maker DefaultProjectTemplate의 Main/SoundTrack/Narration/Text 슬롯을 따른다
/// [MM-T004, MM-W002]. 임의 개수의 트랙을 가진 일반 NLE가 아니라 고정된 슬롯 구조다.
/// v0.1-A에서는 Main만 사용한다. 나머지는 향후 음악·나레이션·텍스트 단계에서 채운다.
/// </summary>
public enum TrackKind
{
    Main,
    SoundTrack,
    Narration,
    Text,
}

/// <summary>
/// 한 시간 슬롯의 순서 있는 Clip 참조 목록(Movie Maker의 selector + ExtentRefs에 해당).
/// 목록 순서가 곧 스토리보드 순서다 [MM-W004]. Clip 자체는 <see cref="Project.Clips"/>에 있고 여기에는 Id만 둔다.
/// </summary>
public sealed class Track
{
    private readonly List<int> _clipIds = new();

    public Track(TrackKind kind) => Kind = kind;

    public TrackKind Kind { get; }

    public IReadOnlyList<int> ClipIds => _clipIds;

    public int Count => _clipIds.Count;

    public int IndexOf(int clipId) => _clipIds.IndexOf(clipId);

    public bool Contains(int clipId) => _clipIds.Contains(clipId);

    /// <summary>
    /// <paramref name="fromIndex"/> 위치의 항목을 꺼내 최종적으로 <paramref name="toIndex"/> 위치에 오도록 옮긴다.
    /// 위치가 같으면 아무것도 하지 않고 false를 돌려준다.
    /// </summary>
    public bool Move(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _clipIds.Count)
            throw new ArgumentOutOfRangeException(nameof(fromIndex), fromIndex, "이동할 항목 위치가 범위를 벗어났습니다.");
        if (toIndex < 0 || toIndex >= _clipIds.Count)
            throw new ArgumentOutOfRangeException(nameof(toIndex), toIndex, "이동할 대상 위치가 범위를 벗어났습니다.");
        if (fromIndex == toIndex)
            return false;

        int clipId = _clipIds[fromIndex];
        _clipIds.RemoveAt(fromIndex);
        _clipIds.Insert(toIndex, clipId);
        return true;
    }

    /// <summary>Project를 거쳐서만 뺀다.</summary>
    internal bool Remove(int clipId) => _clipIds.Remove(clipId);

    /// <summary>Project를 거쳐서만 삽입한다(존재하지 않는 Clip 참조를 막기 위해).</summary>
    internal void Insert(int index, int clipId)
    {
        if (index < 0 || index > _clipIds.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "삽입 위치가 범위를 벗어났습니다.");
        if (_clipIds.Contains(clipId))
            throw new InvalidOperationException($"Clip {clipId}은(는) 이미 이 트랙에 있습니다.");
        _clipIds.Insert(index, clipId);
    }
}
