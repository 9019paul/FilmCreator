namespace FilmCreator.Core.Models;

/// <summary>
/// 원본 파일의 종류.
/// 숫자 값은 Movie Maker WLMP 통제 실험에서 관측한 mediaItemType 값(영상=1, PNG 사진=2, WAV 오디오=3)과 맞춰 두었다
/// [MM-W003]. 향후 WLMP adapter가 그대로 대응시킬 수 있게 하기 위한 것이며, 원본의 전체 enum이라는 뜻은 아니다.
/// v0.1-A에서는 Video와 Image만 가져올 수 있다.
/// </summary>
public enum MediaType
{
    Unknown = 0,
    Video = 1,
    Image = 2,
    Audio = 3,
}
