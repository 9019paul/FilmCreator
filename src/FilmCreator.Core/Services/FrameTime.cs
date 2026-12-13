namespace FilmCreator.Core.Services;

/// <summary>
/// 프레임 단위 시간 계산. 프레임 속도를 모르면(0) 시간을 그대로 둔다.
/// 주의: Movie Maker는 UI에 5.00초로 보인 분할 지점을 4.9666…(149/30)로 저장했다[MM-W016].
/// 그 정확한 규칙은 확인되지 않았으므로, FilmCreator는 "가장 가까운 프레임 경계"로 맞추는 독자 규칙을 쓴다.
/// </summary>
public static class FrameTime
{
    public static double Snap(double seconds, double frameRate)
    {
        if (!(frameRate > 0) || !double.IsFinite(seconds))
            return seconds;
        return Math.Round(seconds * frameRate, MidpointRounding.AwayFromZero) / frameRate;
    }

    public static double FrameDuration(double frameRate) => frameRate > 0 ? 1.0 / frameRate : 0;
}
