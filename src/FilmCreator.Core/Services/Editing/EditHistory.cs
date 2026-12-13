namespace FilmCreator.Core.Services.Editing;

/// <summary>되돌릴 수 있는 편집 동작 하나.</summary>
public interface IEditCommand
{
    /// <summary>사용자에게 보일 이름(예: "분할").</summary>
    string Name { get; }

    /// <summary>처음 실행과 다시 실행(Redo)에 모두 쓴다.</summary>
    void Do();

    void Undo();
}

/// <summary>
/// 실행 취소/다시 실행 기록. 새 동작을 하면 다시 실행 목록은 비운다.
/// Movie Maker의 실제 history 구조는 확인되지 않았다[MM-R013, MM-U013] — 이것은 FilmCreator의 단순한 스택 구현이다.
/// </summary>
public sealed class EditHistory
{
    private readonly Stack<IEditCommand> _undo = new();
    private readonly Stack<IEditCommand> _redo = new();

    public event EventHandler? Changed;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public string? UndoName => _undo.Count > 0 ? _undo.Peek().Name : null;

    public string? RedoName => _redo.Count > 0 ? _redo.Peek().Name : null;

    /// <summary>동작을 실행하고 기록한다. 실행이 예외로 실패하면 기록하지 않는다.</summary>
    public void Execute(IEditCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        command.Do();
        Push(command);
    }

    /// <summary>이미 반영된 동작(예: 가져오기)을 기록만 한다.</summary>
    public void Push(IEditCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _undo.Push(command);
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IEditCommand? Undo()
    {
        if (_undo.Count == 0)
            return null;
        IEditCommand command = _undo.Pop();
        command.Undo();
        _redo.Push(command);
        Changed?.Invoke(this, EventArgs.Empty);
        return command;
    }

    public IEditCommand? Redo()
    {
        if (_redo.Count == 0)
            return null;
        IEditCommand command = _redo.Pop();
        command.Do();
        _undo.Push(command);
        Changed?.Invoke(this, EventArgs.Empty);
        return command;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
