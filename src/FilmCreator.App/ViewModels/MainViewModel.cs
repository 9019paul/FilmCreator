using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows.Input;
using FilmCreator.App.Services;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Editing;
using FilmCreator.Core.Services.Serialization;

namespace FilmCreator.App.ViewModels;

/// <summary>
/// 메인 창의 동작. 프로젝트 규칙은 Core(ProjectSession, MediaImportService)에 맡기고,
/// 여기서는 화면 상태(선택, 상태 표시줄, 버튼 활성화)와 사용자 확인만 다룬다.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly ProjectSession _session;
    private readonly MediaImportService _importService;
    private readonly IDialogService _dialogs;
    private readonly ThumbnailService _thumbnails;

    private StoryboardItemViewModel? _selectedItem;
    private string _statusText = "준비";
    private bool _isBusy;
    private bool _suppressPreviewSync;

    public MainViewModel(
        ProjectSession session,
        MediaImportService importService,
        IDialogService dialogs,
        ThumbnailService thumbnails,
        PreviewViewModel preview)
    {
        Preview = preview;
        _session = session;
        _importService = importService;
        _dialogs = dialogs;
        _thumbnails = thumbnails;

        NewCommand = new RelayCommand(NewProject, () => !IsBusy);
        OpenCommand = new RelayCommand(OpenProject, () => !IsBusy);
        SaveCommand = new RelayCommand(() => Save(), () => !IsBusy);
        SaveAsCommand = new RelayCommand(() => SaveAs(), () => !IsBusy);
        AddMediaCommand = new RelayCommand(AddMedia, () => !IsBusy);
        MoveEarlierCommand = new RelayCommand(MoveSelectedEarlier, () => !IsBusy && SelectedIndex > 0);
        MoveLaterCommand = new RelayCommand(
            MoveSelectedLater,
            () => !IsBusy && SelectedIndex >= 0 && SelectedIndex < StoryboardItems.Count - 1);
        UndoCommand = new RelayCommand(Undo, () => !IsBusy && _session.History.CanUndo);
        RedoCommand = new RelayCommand(Redo, () => !IsBusy && _session.History.CanRedo);
        SplitCommand = new RelayCommand(Split, CanEditSelectedVideo);
        SetStartPointCommand = new RelayCommand(() => SetTrimPoint(isStart: true), CanEditSelectedVideo);
        SetEndPointCommand = new RelayCommand(() => SetTrimPoint(isStart: false), CanEditSelectedVideo);

        _session.StateChanged += (_, _) => OnPropertyChanged(nameof(WindowTitle));
        _session.History.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(UndoToolTip));
            OnPropertyChanged(nameof(RedoToolTip));
            CommandManager.InvalidateRequerySuggested();
        };
        InitializeStudio();
        RefreshStoryboard();
    }

    public ObservableCollection<StoryboardItemViewModel> StoryboardItems { get; } = new();

    /// <summary>미리 보기 영역. 스토리보드에서 선택한 clip을 보여 준다.</summary>
    public PreviewViewModel Preview { get; }

    public ICommand NewCommand { get; }

    public ICommand UndoCommand { get; }

    public ICommand RedoCommand { get; }

    /// <summary>미리 보기의 현재 위치에서 선택한 영상을 둘로 나눈다.</summary>
    public ICommand SplitCommand { get; }

    /// <summary>미리 보기의 현재 위치를 선택한 영상의 시작 지점으로 정한다(다듬기).</summary>
    public ICommand SetStartPointCommand { get; }

    /// <summary>미리 보기의 현재 위치를 선택한 영상의 끝 지점으로 정한다(다듬기).</summary>
    public ICommand SetEndPointCommand { get; }

    public string UndoToolTip => _session.History.UndoName is { } name ? $"실행 취소: {name} (Ctrl+Z)" : "실행 취소 (Ctrl+Z)";

    public string RedoToolTip => _session.History.RedoName is { } name ? $"다시 실행: {name} (Ctrl+Y)" : "다시 실행 (Ctrl+Y)";

    public ICommand OpenCommand { get; }

    public ICommand SaveCommand { get; }

    public ICommand SaveAsCommand { get; }

    public ICommand AddMediaCommand { get; }

    public ICommand MoveEarlierCommand { get; }

    public ICommand MoveLaterCommand { get; }

    public StoryboardItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (!SetProperty(ref _selectedItem, value))
                return;
            CommandManager.InvalidateRequerySuggested();
            if (!_suppressPreviewSync)
            {
                SetPreviewMode(false);
                Preview.Load(value?.Clip, value?.MediaItem);
            }
        }
    }

    public string WindowTitle => $"{_session.DisplayName}{(_session.IsDirty ? " *" : string.Empty)} - FilmCreator 0.3";

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string SummaryText =>
        $"항목 {StoryboardItems.Count}개 · 전체 길이 {TimeFormat.Format(_session.Project.GetMainDuration())}";

    public bool IsStoryboardEmpty => StoryboardItems.Count == 0;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                CommandManager.InvalidateRequerySuggested();
        }
    }

    private int SelectedIndex => SelectedItem is null ? -1 : StoryboardItems.IndexOf(SelectedItem);

    /// <summary>저장 안 된 변경이 있으면 물어본다. 계속 진행해도 되면 true.</summary>
    public bool ConfirmDiscardChanges()
    {
        if (IsBusy) { _dialogs.ShowWarning("진행 중인 작업을 먼저 취소하거나 완료해 주세요."); return false; }
        if (!_session.IsDirty)
            return true;

        return _dialogs.AskSaveChanges(_session.DisplayName) switch
        {
            SaveChangesChoice.Save => Save(),
            SaveChangesChoice.Discard => true,
            _ => false,
        };
    }

    public void OpenFromPath(string path)
    {
        if (string.Equals(Path.GetExtension(path), ".wlmp", StringComparison.OrdinalIgnoreCase)) { ImportWlmp(path); return; }
        ProjectLoadResult result;
        try
        {
            result = _session.Open(path);
        }
        catch (ProjectLoadException ex)
        {
            _dialogs.ShowError($"프로젝트를 열 수 없습니다.\n\n{path}\n\n{ex.Message}");
            return;
        }

        RefreshStoryboard();
        SelectedItem = StoryboardItems.FirstOrDefault();
        StatusText = $"열었습니다: {_session.FilePath}";

        IReadOnlyList<MediaItem> missing = ProjectHealth.FindMissingMedia(_session.Project);
        if (result.Warnings.Count == 0 && missing.Count == 0)
            return;

        var message = new StringBuilder("프로젝트를 열었지만 확인이 필요한 항목이 있습니다.\n");
        if (missing.Count > 0)
        {
            message.Append($"\n원본 파일을 찾을 수 없는 미디어 {missing.Count}개 (스토리보드에 빨간 표시):\n");
            foreach (MediaItem item in missing.Take(10))
                message.Append($"• {item.FilePath}\n");
            if (missing.Count > 10)
                message.Append($"… 외 {missing.Count - 10}개\n");
        }
        if (result.Warnings.Count > 0)
        {
            message.Append($"\n건너뛴 항목 {result.Warnings.Count}개:\n");
            foreach (string warning in result.Warnings.Take(10))
                message.Append($"• {warning}\n");
        }
        _dialogs.ShowWarning(message.ToString());
    }

    /// <summary>현재 경로로 저장(처음이면 다른 이름으로 저장). 성공하면 true.</summary>
    public bool Save()
    {
        if (_session.FilePath is null)
            return SaveAs();

        try
        {
            _session.Save();
            _autosave.Clear();
            StatusText = $"저장했습니다: {_session.FilePath}";
            return true;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            _dialogs.ShowError($"프로젝트를 저장하지 못했습니다.\n\n{ex.Message}");
            return false;
        }
    }

    public bool SaveAs()
    {
        string? initialDirectory = _session.FilePath is null ? null : Path.GetDirectoryName(_session.FilePath);
        string? path = _dialogs.ShowSaveProjectDialog(_session.FileExtension, _session.DisplayName, initialDirectory);
        if (path is null)
            return false;

        try
        {
            string saved = _session.SaveAs(path);
            _autosave.Clear();
            StatusText = $"저장했습니다: {saved}";
            return true;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            _dialogs.ShowError($"프로젝트를 저장하지 못했습니다.\n\n{ex.Message}");
            return false;
        }
    }

    /// <summary>파일 목록을 스토리보드 끝에 추가한다(버튼과 끌어 놓기에서 공통 사용).</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> files)
    {
        if (IsBusy || files.Count == 0)
            return;

        IsBusy = true;
        StatusText = "미디어를 가져오는 중…";
        try
        {
            string before = FilmCreatorProjectSerializer.Serialize(_session.Project);
            ImportResult result = await _importService.ImportToMainAsync(_session.Project, files);
            if (result.AddedClips.Count > 0)
            {
                _session.Record("비디오 및 사진 추가", before);
                _session.MarkDirty();
                RefreshStoryboard();
                int lastId = result.AddedClips[^1].Id;
                SelectedItem = StoryboardItems.FirstOrDefault(i => i.ClipId == lastId);
            }

            StatusText = $"{result.AddedClips.Count}개 항목을 추가했습니다."
                + (result.Failures.Count > 0 ? $" ({result.Failures.Count}개 실패)" : string.Empty);

            if (result.Failures.Count > 0)
            {
                string details = string.Join("\n", result.Failures.Select(f => $"• {Path.GetFileName(f.FilePath)}: {f.Reason}"));
                _dialogs.ShowWarning($"일부 파일을 추가하지 못했습니다.\n\n{details}");
            }
        }
        catch (Exception ex)
        {
            StatusText = "미디어를 가져오지 못했습니다.";
            _dialogs.ShowError($"미디어를 가져오는 중 오류가 발생했습니다.\n\n{ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>스토리보드 항목을 옮긴다. <paramref name="toIndex"/>는 이동 후 최종 위치.</summary>
    public bool MoveItem(int fromIndex, int toIndex)
    {
        Track main = _session.Project.Main;
        if (IsBusy || fromIndex < 0 || fromIndex >= main.Count)
            return false;

        toIndex = Math.Clamp(toIndex, 0, main.Count - 1);
        if (fromIndex == toIndex)
            return false;
        _session.Edit("순서 변경", p => p.Main.Move(fromIndex, toIndex));

        int movedClipId = main.ClipIds[toIndex];
        _session.MarkDirty();
        RefreshStoryboard();
        SelectedItem = StoryboardItems.FirstOrDefault(i => i.ClipId == movedClipId);
        StatusText = $"순서를 바꿨습니다: {fromIndex + 1}번 → {toIndex + 1}번";
        return true;
    }

    private bool CanEditSelectedVideo() =>
        !IsBusy
        && SelectedItem is { IsVideo: true, IsMissing: false }
        && Preview.CanControlPlayback
        && ReferenceEquals(Preview.CurrentClip, SelectedItem.Clip);

    private void Split()
    {
        if (!CanEditSelectedVideo())
            return;
        Preview.Pause();
        Clip clip = SelectedItem!.Clip;
        double at = FrameTime.Snap(Preview.CurrentSourceTime, SelectedItem.MediaItem.FrameRate);
        SplitClipCommand? command = null;
        if (RunEdit(() => command = new SplitClipCommand(_session.Project, clip.Id, at), selectClipId: null))
        {
            SelectedItem = StoryboardItems.FirstOrDefault(i => i.ClipId == command!.SecondClip!.Id);
            StatusText = $"원본 {TimeFormat.Format(at)} 지점에서 분할했습니다.";
        }
    }

    private void SetTrimPoint(bool isStart)
    {
        if (!CanEditSelectedVideo())
            return;
        Preview.Pause();
        Clip clip = SelectedItem!.Clip;
        double at = FrameTime.Snap(Preview.CurrentSourceTime, SelectedItem.MediaItem.FrameRate);
        double newIn = isStart ? at : clip.InTime;
        double newOut = isStart ? clip.OutTime : at;
        string name = isStart ? "시작 지점 설정" : "끝 지점 설정";
        if (RunEdit(() => new TrimClipCommand(_session.Project, clip.Id, newIn, newOut, name), selectClipId: clip.Id))
            StatusText = $"{name}: 원본 {TimeFormat.Format(at)}";
    }

    private void Undo()
    {
        try
        {
            IEditCommand? command = _session.History.Undo();
            if (command is null)
                return;
            AfterHistoryChange();
            StatusText = $"실행 취소: {command.Name}";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            StatusText = $"실행 취소하지 못했습니다: {ex.Message}";
        }
    }

    private void Redo()
    {
        try
        {
            IEditCommand? command = _session.History.Redo();
            if (command is null)
                return;
            AfterHistoryChange();
            StatusText = $"다시 실행: {command.Name}";
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            StatusText = $"다시 실행하지 못했습니다: {ex.Message}";
        }
    }

    private void AfterHistoryChange()
    {
        _session.MarkDirty();
        RefreshStoryboard();
        if (SelectedItem is null && StoryboardItems.Count > 0)
            SelectedItem = StoryboardItems[0];
    }

    /// <summary>편집 동작을 만들고 실행해 기록한다. 규칙에 맞지 않으면 상태 표시줄에 이유를 보여 주고 false.</summary>
    private bool RunEdit(Func<IEditCommand> create, int? selectClipId)
    {
        IEditCommand command;
        try
        {
            command = create();
            _session.Edit(command.Name, _ => command.Do());
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            StatusText = ex.Message;
            return false;
        }

        _session.MarkDirty();
        RefreshStoryboard();
        if (selectClipId is int id)
            SelectedItem = StoryboardItems.FirstOrDefault(i => i.ClipId == id);
        return true;
    }

    private void NewProject()
    {
        if (!ConfirmDiscardChanges())
            return;

        _autosave.Clear();
        _session.New();
        RefreshStoryboard();
        StatusText = "새 프로젝트를 만들었습니다.";
    }

    private void OpenProject()
    {
        if (!ConfirmDiscardChanges())
            return;

        string? path = _dialogs.ShowOpenProjectDialog(_session.FileExtension);
        if (path is not null)
            OpenFromPath(path);
    }

    private async void AddMedia()
    {
        IReadOnlyList<string> files = _dialogs.ShowAddMediaDialog();
        await AddFilesAsync(files);
    }

    private void MoveSelectedEarlier()
    {
        int index = SelectedIndex;
        if (index > 0)
            MoveItem(index, index - 1);
    }

    private void MoveSelectedLater()
    {
        int index = SelectedIndex;
        if (index >= 0 && index < StoryboardItems.Count - 1)
            MoveItem(index, index + 1);
    }

    /// <summary>프로젝트의 Main 순서대로 화면 목록을 다시 만든다. 선택은 Clip Id 기준으로 유지한다.</summary>
    private void RefreshStoryboard()
    {
        int? selectedClipId = SelectedItem?.ClipId;
        Project project = _session.Project;
        SetPreviewMode(false);

        // 목록을 다시 만드는 동안 선택이 잠깐 비는 것 때문에 미리 보기가 끊기지 않도록 막는다.
        _suppressPreviewSync = true;
        StoryboardItems.Clear();
        int position = 1;
        foreach (Clip clip in project.GetMainClips())
        {
            MediaItem media = project.GetMediaItem(clip.MediaItemId)!; // Project가 참조 무결성을 보장한다.
            var item = new StoryboardItemViewModel(position++, clip, media, SafeFileExists(media.FilePath));
            StoryboardItems.Add(item);
            _ = LoadThumbnailAsync(item);
        }

        SelectedItem = selectedClipId is int id ? StoryboardItems.FirstOrDefault(i => i.ClipId == id) : null;
        _suppressPreviewSync = false;
        Preview.Load(SelectedItem?.Clip, SelectedItem?.MediaItem);
        OnPropertyChanged(nameof(IsStoryboardEmpty));
        OnPropertyChanged(nameof(SavedRanges));
        OnPropertyChanged(nameof(PrecisionItems));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(WindowTitle));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task LoadThumbnailAsync(StoryboardItemViewModel item)
    {
        if (!item.IsMissing)
            item.Thumbnail = await _thumbnails.GetAsync(item.MediaItem);
    }

    private static bool SafeFileExists(string path)
    {
        try
        {
            return File.Exists(path);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
}
