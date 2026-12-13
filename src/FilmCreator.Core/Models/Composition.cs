using System.Text.Json.Serialization;

namespace FilmCreator.Core.Models;

public enum VisualEffect { None, Grayscale, Sepia, Blur }
public enum TransitionKind { None, Fade, WipeLeft, SlideLeft }
public enum TextMotion { None, Fade, Scroll }
public enum AudioEmphasis { None, Video, Music, Narration }

public sealed record UltraKeySettings(string BackgroundPath, string KeyColor)
{
    public const string DefaultKeyColor = "#00CC33";
    public const string BackgroundFilter = "배경 이미지 (PNG, JPEG, BMP)|*.png;*.jpg;*.jpeg;*.bmp";

    public static bool IsKeyColor(string? color) =>
        color is { Length: 7 } && color[0] == '#' && color.Skip(1).All(char.IsAsciiHexDigit);

    public static bool IsBackgroundImage(string? path) =>
        Path.GetExtension(path)?.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp";
}

public sealed record PictureLayer(string FilePath, double X, double Y, double Width,
    string? KeyColor = null, double SourceIn = 0, double? EndX = null, double? EndY = null,
    double MoveSeconds = 1, double MotionOffset = 0, bool Step = false);
public sealed record SavedRange(Guid Id, string Name, int MediaId, double In, double Out, bool AudioOnly)
{
    public override string ToString() => $"{Name}   ·   {(AudioOnly ? "소리" : "장면")}   {In:0.###}–{Out:0.###}초";
}

public sealed class ClipStyle
{
    public int? AnchorClipId {get;set;}
    public PictureLayer? Layer { get; set; }
    public double PitchSemitones { get; set; }
    public int Rotation { get; set; }
    public double Volume { get; set; } = 1;
    public bool Muted { get; set; }
    public double FadeIn { get; set; }
    public double FadeOut { get; set; }
    public double StartTime { get; set; }
    public VisualEffect Effect { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UltraKeySettings? UltraKey { get; set; }
    public double Brightness { get; set; }
    public bool PanZoom { get; set; }
    public TransitionKind Transition { get; set; }
    public double TransitionSeconds { get; set; } = 1.5;
    public ClipStyle Copy() => (ClipStyle)MemberwiseClone();
}

public sealed class TextOverlay
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int? AnchorClipId {get;set;}
    public string Text { get; set; } = "새 자막";
    public double Start { get; set; }
    public double Duration { get; set; } = 4;
    public double X { get; set; } = 0.1;
    public double Y { get; set; } = 0.75;
    public double Width { get; set; } = 0.8;
    public string FontFamily { get; set; } = "Malgun Gothic";
    public double FontSize { get; set; } = 48;
    public string Color { get; set; } = "#FFFFFF";
    public bool Bold { get; set; }
    public TextMotion Motion { get; set; }
    public TextOverlay Copy() => (TextOverlay)MemberwiseClone();
    public override string ToString() => $"{Start:0.##}초 · {Text.Replace('\n', ' ')}";
}

public sealed class MovieSettings
{
    public bool StandardAspect { get; set; }
    public AudioEmphasis Emphasis { get; set; }
    public double BackgroundGain { get; set; } = 0.25;
}
