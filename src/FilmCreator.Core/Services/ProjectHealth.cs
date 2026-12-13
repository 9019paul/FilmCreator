using FilmCreator.Core.Models;

namespace FilmCreator.Core.Services;

/// <summary>프로젝트를 연 뒤 원본 파일이 실제로 있는지 점검한다. 없는 파일이 있어도 프로젝트는 그대로 열린다.</summary>
public static class ProjectHealth
{
    public static IReadOnlyList<MediaItem> FindMissingMedia(Project project, Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        fileExists ??= File.Exists;
        return project.MediaItems.Where(m => !SafeExists(fileExists, m.FilePath)).ToList();
    }

    private static bool SafeExists(Func<string, bool> fileExists, string path)
    {
        try
        {
            return fileExists(path);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
