using System.Text.Json;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services.Serialization;
namespace FilmCreator.Core.Services;

public sealed record RecoveryDocument(string? OriginalPath, string ProjectJson, DateTime SavedUtc);
public sealed class AutoSaveStore(string directory)
{
    public string DirectoryPath => directory;
    public string PathForSession { get; } = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".recovery.json");
    public void Save(Project project, string? originalPath)
    {
        Directory.CreateDirectory(directory);
        string temporary = PathForSession + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new RecoveryDocument(originalPath, FilmCreatorProjectSerializer.Serialize(project), DateTime.UtcNow)));
        File.Move(temporary, PathForSession, true);
    }
    public IEnumerable<string> Candidates() => Directory.Exists(directory)
        ? Directory.GetFiles(directory,"*.recovery.json").OrderByDescending(File.GetLastWriteTimeUtc) : [];
    public static RecoveryDocument Read(string path) => JsonSerializer.Deserialize<RecoveryDocument>(File.ReadAllText(path)) ?? throw new InvalidDataException("복구 파일이 비어 있습니다.");
    public void Clear() { if(File.Exists(PathForSession)) File.Delete(PathForSession); }
}
