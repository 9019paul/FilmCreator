using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services;

/// <summary>확장자로 사진/영상을 구분한다. 실제 재생 가능 여부는 Windows 코덱에 따라 다르다.</summary>
public static class MediaFileTypes
{
    private static readonly HashSet<string> ImageExtensionSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".wdp", ".jxr",
    };

    private static readonly HashSet<string> VideoExtensionSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".wmv", ".asf", ".avi", ".mkv", ".3gp", ".3g2", ".mpg", ".mpeg", ".m2ts", ".mts", ".ts",
    };

    public static IReadOnlyCollection<string> ImageExtensions => ImageExtensionSet;

    public static IReadOnlyCollection<string> VideoExtensions => VideoExtensionSet;

    public static MediaType Detect(string filePath)
    {
        string ext = Path.GetExtension(filePath);
        if (ImageExtensionSet.Contains(ext)) return MediaType.Image;
        if (VideoExtensionSet.Contains(ext)) return MediaType.Video;
        return MediaType.Unknown;
    }

    /// <summary>파일 열기 대화상자용 필터 문자열.</summary>
    public static string OpenDialogFilter
    {
        get
        {
            string images = Pattern(ImageExtensionSet);
            string videos = Pattern(VideoExtensionSet);
            return $"비디오 및 사진|{videos};{images}|비디오|{videos}|사진|{images}|모든 파일|*.*";
        }
    }

    private static string Pattern(IEnumerable<string> extensions) =>
        string.Join(";", extensions.Select(e => "*" + e));
}
