using System.Windows.Media;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;

namespace FilmCreator.App.ViewModels;

/// <summary>스토리보드 칸 하나(= Main 트랙의 Clip 하나)를 화면에 보여 주기 위한 정보.</summary>
public sealed class StoryboardItemViewModel : ObservableObject
{
    private ImageSource? _thumbnail;

    public StoryboardItemViewModel(int position, Clip clip, MediaItem mediaItem, bool fileExists)
    {
        Position = position;
        Clip = clip;
        MediaItem = mediaItem;
        IsMissing = !fileExists;
    }

    /// <summary>화면에 표시하는 1부터 시작하는 순번. Clip Id와 무관하다.</summary>
    public int Position { get; }

    public Clip Clip { get; }

    public MediaItem MediaItem { get; }

    public int ClipId => Clip.Id;

    public string FileName => MediaItem.FileName;

    public string FilePath => MediaItem.FilePath;

    public bool IsMissing { get; }

    public bool HasLayer=>Clip.Style.Layer!=null;
    public bool IsVideo => MediaItem.MediaType == MediaType.Video;

    public string MediaTypeText => IsVideo ? "비디오" : "사진";

    public string ResolutionText =>
        MediaItem.Width > 0 && MediaItem.Height > 0 ? $"{MediaItem.Width} × {MediaItem.Height}" : "해상도 알 수 없음";

    public string DurationText => TimeFormat.Format(Clip.GetProjectDuration(MediaItem));

    public string DetailText =>
        $"{MediaTypeText} · {ResolutionText} · {DurationText}" + (IsMissing ? " · 원본 파일을 찾을 수 없음" : string.Empty);

    public string ToolTipText => $"{FileName}\n{DetailText}\n{FilePath}";

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }
}
