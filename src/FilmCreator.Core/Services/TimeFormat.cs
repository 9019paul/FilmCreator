namespace FilmCreator.Core.Services;

/// <summary>초 값을 Movie Maker와 비슷한 "분:초.백분의일초" 형태(예: 00:07.00)로 바꾼다.</summary>
public static class TimeFormat
{
    public static string Format(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
            seconds = 0;

        long centis = (long)Math.Round(seconds * 100, MidpointRounding.AwayFromZero);
        long hours = centis / 360_000;
        long minutes = centis / 6_000 % 60;
        long secs = centis / 100 % 60;
        long hundredths = centis % 100;

        return hours > 0
            ? $"{hours}:{minutes:00}:{secs:00}.{hundredths:00}"
            : $"{minutes:00}:{secs:00}.{hundredths:00}";
    }
}
