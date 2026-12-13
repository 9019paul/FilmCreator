using System.Diagnostics;
using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services;

internal sealed class UltraKeyRunner(FfmpegRunner ffmpeg)
{
    public async Task RenderAsync(
        UltraKeySettings settings, ExportProfile profile, string backgroundFrame,
        IReadOnlyList<string> decode, IReadOnlyList<string> encode,
        Action<double> progress, CancellationToken token)
    {
        string worker = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ffmpeg.Executable))!, "filmcreator-ultra-key.exe");
        if (!File.Exists(worker))
            throw new FileNotFoundException("FilmCraft Ultra Key 실행 파일을 찾을 수 없습니다. tools 폴더를 확인하세요.", worker);

        string size = $"{profile.Width}:{profile.Height}";
        await ffmpeg.RunAsync([
            "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-threads", "1", "-filter_threads", "1",
            "-i", settings.BackgroundPath, "-map", "0:v:0", "-frames:v", "1",
            "-vf", $"format=rgb24,scale={size}:force_original_aspect_ratio=increase,crop={size},setsar=1,format=rgba",
            "-c:v", "rawvideo", "-threads", "1", "-f", "rawvideo", backgroundFrame
        ], token);

        await ProcessFrames(settings.KeyColor,profile,backgroundFrame,decode,encode,progress,token);
    }

    public async Task RenderTransparentLayerAsync(PictureLayer layer,ExportProfile profile,
        IReadOnlyList<string> decode,string rgba,string target,double duration,CancellationToken token)
    {
        using(var transparent=File.Create(rgba))
            transparent.SetLength((long)profile.Width*profile.Height*4);
        string number=duration.ToString("0.########",System.Globalization.CultureInfo.InvariantCulture);
        string[] encode=["-hide_banner","-loglevel","error","-y","-f","rawvideo","-pixel_format","rgba",
            "-video_size",$"{profile.Width}x{profile.Height}","-framerate",profile.Fps.ToString(),"-i","pipe:0",
            "-t",number,"-an","-threads","1","-c:v","qtrle","-pix_fmt","argb",target];
        await ProcessFrames(layer.KeyColor!,profile,rgba,decode,encode,_=>{},token);
    }

    private async Task ProcessFrames(string keyColor, ExportProfile profile,string backgroundFrame,
        IReadOnlyList<string> decode,IReadOnlyList<string> encode,Action<double> progress,CancellationToken token)
    {
        string worker = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ffmpeg.Executable))!, "filmcreator-ultra-key.exe");
        using var decoder = Create(ffmpeg.Executable, decode, input: false);
        using var keyer = Create(worker, [
            profile.Width.ToString(), profile.Height.ToString(), keyColor[1..], backgroundFrame
        ], input: true);
        keyer.StartInfo.Environment["RAYON_NUM_THREADS"] = "1";
        using var encoder = Create(ffmpeg.Executable, encode, input: true);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var kill = stop.Token.Register(() =>
        {
            Kill(decoder);
            Kill(keyer);
            Kill(encoder);
        });

        Exception? failure = null;
        async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref failure, ex, null);
                stop.Cancel();
            }
        }

        try
        {
            token.ThrowIfCancellationRequested();
            decoder.Start();
            keyer.Start();
            encoder.Start();
            stop.Token.ThrowIfCancellationRequested();
            await Task.WhenAll(
                Guard(() => CheckExit(decoder, "원본 읽기")),
                Guard(() => CheckExit(keyer, "FilmCraft Ultra Key")),
                Guard(() => CheckExit(encoder, "영상 저장")),
                Guard(() => Transfer(decoder, keyer, stop.Token)),
                Guard(() => Transfer(keyer, encoder, stop.Token)),
                Guard(() => ReadProgress(encoder, progress)));
            token.ThrowIfCancellationRequested();
            if (failure is not null)
                throw new InvalidOperationException("Ultra Key 처리에 실패했습니다. " + failure.Message, failure);
        }
        finally
        {
            stop.Cancel();
            // A process may have started just after cancellation fired.
            Kill(decoder);
            Kill(keyer);
            Kill(encoder);
        }
    }

    private static Process Create(string executable, IEnumerable<string> args, bool input)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = input,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        return new Process { StartInfo = start };
    }

    private static async Task Transfer(Process source, Process destination, CancellationToken token)
    {
        using var stream = destination.StandardInput.BaseStream;
        await source.StandardOutput.BaseStream.CopyToAsync(stream, token);
    }

    private static async Task CheckExit(Process process, string stage)
    {
        string error = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{stage} ({process.ExitCode}): {error[^Math.Min(error.Length, 1200)..]}");
    }

    private static async Task ReadProgress(Process encoder, Action<double> progress)
    {
        while (await encoder.StandardOutput.ReadLineAsync() is { } line)
            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), out long micros))
                progress(micros / 1_000_000d);
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
