using FilmCreator.Core.Models;
using FilmCreator.Core.Services.Editing;
using FilmCreator.Core.Services.Serialization;

namespace FilmCreator.Core.Services;

/// <summary>
/// 지금 열려 있는 프로젝트 문서: 프로젝트 내용 + 파일 경로 + 저장 안 된 변경 여부.
/// 새로 만들기 / 열기 / 저장 / 다른 이름으로 저장의 규칙을 UI와 분리해 여기 모아 둔다.
/// </summary>
public sealed class ProjectSession
{
    private readonly IProjectSerializer _serializer;

    public ProjectSession(IProjectSerializer serializer)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        Project = new Project();
        _savedState = FilmCreatorProjectSerializer.Serialize(Project);
    }

    public event EventHandler? StateChanged;

    public Project Project { get; private set; }

    /// <summary>저장된 적 없는 새 프로젝트면 null.</summary>
    public string? FilePath { get; private set; }

    private string _savedState;
    public bool IsDirty => FilmCreatorProjectSerializer.Serialize(Project) != _savedState;

    /// <summary>실행 취소/다시 실행 기록. 새로 만들기·열기 때 비운다.</summary>
    public EditHistory History { get; } = new();

    public string FileExtension => _serializer.FileExtension;

    public string DisplayName => FilePath is null ? Project.Name : Path.GetFileNameWithoutExtension(FilePath);

    public void New()
    {
        Project = new Project();
        FilePath = null;
        _savedState = FilmCreatorProjectSerializer.Serialize(Project);
        History.Clear();
        OnStateChanged();
    }

    /// <summary>파일을 연다. 실패하면 <see cref="ProjectLoadException"/>을 던지고 현재 프로젝트는 그대로 둔다.</summary>
    public ProjectLoadResult Open(string filePath)
    {
        ProjectLoadResult result = _serializer.Load(filePath);
        Project = result.Project;
        FilePath = Path.GetFullPath(filePath);
        _savedState = FilmCreatorProjectSerializer.Serialize(Project);
        History.Clear();
        OnStateChanged();
        return result;
    }

    public void Save()
    {
        if (FilePath is null)
            throw new InvalidOperationException("아직 저장 위치가 없습니다. SaveAs를 사용하세요.");
        SaveCore(FilePath);
    }

    /// <summary>새 경로로 저장하고, 이후 Save는 그 경로를 사용한다. 확장자가 없으면 .filmcreator를 붙인다.</summary>
    public string SaveAs(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);
        if (!string.Equals(Path.GetExtension(fullPath), _serializer.FileExtension, StringComparison.OrdinalIgnoreCase))
            fullPath += _serializer.FileExtension;

        SaveCore(fullPath);
        FilePath = fullPath;
        OnStateChanged();
        return fullPath;
    }

    /// <summary>편집 작업 후 호출한다.</summary>
    public void MarkDirty()
    {
        OnStateChanged();
    }

    public void Edit(string name, Action<Project> edit)
    {
        string before = FilmCreatorProjectSerializer.Serialize(Project);
        try { edit(Project); }
        catch { Project = FilmCreatorProjectSerializer.Deserialize(before); OnStateChanged(); throw; }
        Record(name, before);
    }

    public void Record(string name, string before)
    {
        string after = FilmCreatorProjectSerializer.Serialize(Project);
        if (before == after) return;
        History.Push(new StateCommand(name,
            () => { Project = FilmCreatorProjectSerializer.Deserialize(after); OnStateChanged(); },
            () => { Project = FilmCreatorProjectSerializer.Deserialize(before); OnStateChanged(); }));
        OnStateChanged();
    }

    public void Restore(Project project)
    {
        Project = project; FilePath = null; History.Clear(); OnStateChanged();
    }

    private sealed class StateCommand(string name, Action apply, Action undo) : IEditCommand
    {
        public string Name => name;
        public void Do() => apply();
        public void Undo() => undo();
    }

    private void SaveCore(string fullPath)
    {
        string previousName = Project.Name;
        Project.Name = Path.GetFileNameWithoutExtension(fullPath);
        try
        {
            _serializer.Save(Project, fullPath);
        }
        catch
        {
            Project.Name = previousName;
            throw;
        }

        _savedState = FilmCreatorProjectSerializer.Serialize(Project);
        OnStateChanged();
    }

    private void OnStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);
}
