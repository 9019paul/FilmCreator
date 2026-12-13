using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FilmCreator.Core.Models;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace FilmCreator.App.Services;

/// <summary>
/// 스토리보드·미리보기 자리에 보여 줄 대표 이미지를 만든다.
/// 실패하거나 파일이 없으면 null을 돌려줄 뿐 예외를 밖으로 내보내지 않는다.
/// UI 스레드에서만 호출한다고 가정한다(캐시 사전 보호용).
/// </summary>
public sealed class ThumbnailService
{
    private const int DecodeWidth = 320;
    private readonly Dictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public async Task<ImageSource?> GetAsync(MediaItem item)
    {
        if (_cache.TryGetValue(item.FilePath, out ImageSource? cached))
            return cached;

        if (!File.Exists(item.FilePath))
            return null; // 캐시하지 않음: 나중에 파일이 돌아오면 다시 시도할 수 있게.

        ImageSource? result;
        try
        {
            result = item.MediaType == MediaType.Image
                ? await Task.Run(() => LoadImage(item.FilePath))
                : await LoadVideoThumbnailAsync(item.FilePath);
        }
        catch (Exception)
        {
            result = null;
        }

        _cache[item.FilePath] = result;
        return result;
    }

    /// <summary>미리 보기 화면용으로 더 큰 사진을 읽는다. 실패하면 null.</summary>
    public static async Task<ImageSource?> LoadPreviewImageAsync(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            return await Task.Run(() => LoadImage(path, PreviewDecodeWidth));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private const int PreviewDecodeWidth = 1600;

    private static ImageSource LoadImage(string path) => LoadImage(path, DecodeWidth);

    private static ImageSource LoadImage(string path, int decodeWidth)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad; // 파일 잠금 방지
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.DecodePixelWidth = decodeWidth;
        bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private static async Task<ImageSource?> LoadVideoThumbnailAsync(string path)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(path);
        using StorageItemThumbnail? thumbnail =
            await file.GetThumbnailAsync(ThumbnailMode.SingleItem, DecodeWidth, ThumbnailOptions.ResizeThumbnail);
        if (thumbnail is null)
            return null;

        var buffer = new MemoryStream();
        using (Stream source = thumbnail.AsStreamForRead())
        {
            await source.CopyToAsync(buffer);
        }
        buffer.Position = 0;

        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = buffer;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
