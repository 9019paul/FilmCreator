using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services.Serialization;

/// <summary>
/// 프로젝트 파일 읽기/쓰기. UI는 이 인터페이스만 안다.
/// 지금은 .filmcreator(JSON) 구현 하나뿐이지만, 같은 인터페이스로 WLMP import/export adapter를 추가할 수 있다.
/// </summary>
public interface IProjectSerializer
{
    /// <summary>점을 포함한 확장자. 예: ".filmcreator"</summary>
    string FileExtension { get; }

    /// <summary>프로젝트를 파일에 쓴다. 실패하면 IOException 계열 예외를 던지고 기존 파일은 그대로 둔다.</summary>
    void Save(Project project, string filePath);

    /// <summary>파일을 읽는다. 읽을 수 없으면 <see cref="ProjectLoadException"/>을 던진다.</summary>
    ProjectLoadResult Load(string filePath);
}

/// <summary>불러온 프로젝트와, 일부 항목을 건너뛰었을 때의 경고 목록.</summary>
public sealed record ProjectLoadResult(Project Project, IReadOnlyList<string> Warnings);

public sealed class ProjectLoadException : Exception
{
    public ProjectLoadException(string message)
        : base(message)
    {
    }

    public ProjectLoadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
