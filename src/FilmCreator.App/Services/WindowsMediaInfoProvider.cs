using System.IO;
using System.Windows.Media.Imaging;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using Windows.Storage;

namespace FilmCreator.App.Services;

/// <summary>
/// Windows 기본 기능으로 원본 정보를 읽는다.
/// 사진: WPF 이미지 디코더로 해상도만 읽음(전체 이미지를 메모리에 올리지 않음).
/// 영상: Windows 속성 시스템(StorageFile.Properties)으로 길이·해상도를 읽음.
/// </summary>
public sealed class WindowsMediaInfoProvider : IMediaInfoProvider
{
    public async Task<MediaProbeResult> ProbeAsync(string filePath, MediaType mediaType, CancellationToken cancellationToken = default)
    {
        if (mediaType == MediaType.Image)
            return await Task.Run(() => ProbeImage(filePath), cancellationToken);

        try { return await ReadWindows(filePath,mediaType,cancellationToken); }
        catch (UnauthorizedAccessException) when (File.Exists(filePath))
        {
            // Windows metadata access can be unavailable even when the file itself is readable.
            var runner=new FfmpegRunner(Path.Combine(AppContext.BaseDirectory,"tools","ffmpeg.exe"));
            var info=await runner.RunAsync(["-hide_banner","-i",filePath],cancellationToken,allowFailure:true);
            var time=System.Text.RegularExpressions.Regex.Match(info,@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
            if(!time.Success)throw new InvalidDataException("원본의 길이를 읽을 수 없습니다.");
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            double duration=int.Parse(time.Groups[1].Value)*3600+int.Parse(time.Groups[2].Value)*60+double.Parse(time.Groups[3].Value,culture);
            if(mediaType==MediaType.Audio && info.Contains("Audio:"))return new(duration,0,0);
            var stream=info.Split('\n').FirstOrDefault(line=>line.Contains("Video:"))??"";
            var size=System.Text.RegularExpressions.Regex.Match(stream,@"\b(\d{2,5})x(\d{2,5})\b");
            var rate=System.Text.RegularExpressions.Regex.Match(stream,@"([\d.]+) fps");
            if(!size.Success)throw new InvalidDataException("원본 화면 크기를 읽을 수 없습니다.");
            return new(duration,int.Parse(size.Groups[1].Value),int.Parse(size.Groups[2].Value),rate.Success?double.Parse(rate.Groups[1].Value,culture):0);
        }
    }

    private static async Task<MediaProbeResult> ReadWindows(string filePath,MediaType mediaType,CancellationToken cancellationToken)
    {
        StorageFile file = await StorageFile.GetFileFromPathAsync(filePath).AsTask(cancellationToken);
        if (mediaType == MediaType.Audio)
        {
            var audio = await file.Properties.GetMusicPropertiesAsync().AsTask(cancellationToken);
            if (audio.Duration.TotalSeconds <= 0) throw new InvalidOperationException("소리 파일의 길이를 확인할 수 없습니다.");
            return new MediaProbeResult(audio.Duration.TotalSeconds, 0, 0);
        }
        var properties = await file.Properties.GetVideoPropertiesAsync().AsTask(cancellationToken);
        double frameRate = await TryReadFrameRateAsync(file, cancellationToken);
        return new MediaProbeResult(properties.Duration.TotalSeconds, (int)properties.Width, (int)properties.Height, frameRate);
    }

    // Windows 속성 "System.Video.FrameRate"는 "1000초당 프레임 수"(예: 30000 = 30fps)로 들어 있다.
    private static async Task<double> TryReadFrameRateAsync(StorageFile file, CancellationToken cancellationToken)
    {
        const string key = "System.Video.FrameRate";
        try
        {
            var values = await file.Properties.RetrievePropertiesAsync(new[] { key }).AsTask(cancellationToken);
            if (values.TryGetValue(key, out object? value) && value is not null)
            {
                double framesPer1000Seconds = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
                if (framesPer1000Seconds > 0)
                    return framesPer1000Seconds / 1000.0;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 프레임 속도를 몰라도 가져오기는 계속한다(프레임 이동만 꺼진다).
        }
        return 0;
    }

    private static MediaProbeResult ProbeImage(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        var decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.None);
        BitmapFrame frame = decoder.Frames[0];
        return new MediaProbeResult(0, frame.PixelWidth, frame.PixelHeight);
    }
}
