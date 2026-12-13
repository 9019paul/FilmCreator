using System.IO;
using System.Windows;
using FilmCreator.Core.Services;
using Microsoft.Win32;

namespace FilmCreator.App.Services;

public enum SaveChangesChoice
{
    Save,
    Discard,
    Cancel,
}

/// <summary>ViewModel이 창·대화상자를 직접 만들지 않도록 분리한 인터페이스.</summary>
public interface IDialogService
{
    IReadOnlyList<string> ShowAddMediaDialog();

    string? ShowOpenProjectDialog(string extension);

    string? ShowSaveProjectDialog(string extension, string suggestedName, string? initialDirectory);

    SaveChangesChoice AskSaveChanges(string projectName);

    void ShowError(string message);

    void ShowWarning(string message);
}

public sealed class DialogService : IDialogService
{
    private const string Caption = "FilmCreator";

    private static Window? Owner => Application.Current?.MainWindow;

    public IReadOnlyList<string> ShowAddMediaDialog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "비디오 및 사진 추가",
            Filter = MediaFileTypes.OpenDialogFilter,
            Multiselect = true,
            CheckFileExists = true,
        };
        return Show(dialog) ? dialog.FileNames : Array.Empty<string>();
    }

    public string? ShowOpenProjectDialog(string extension)
    {
        var dialog = new OpenFileDialog
        {
            Title = "프로젝트 열기",
            Filter = ProjectFilter(extension),
            CheckFileExists = true,
        };
        return Show(dialog) ? dialog.FileName : null;
    }

    public string? ShowSaveProjectDialog(string extension, string suggestedName, string? initialDirectory)
    {
        var dialog = new SaveFileDialog
        {
            Title = "다른 이름으로 프로젝트 저장",
            Filter = ProjectFilter(extension),
            DefaultExt = extension,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = suggestedName,
        };
        if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
            dialog.InitialDirectory = initialDirectory;
        return Show(dialog) ? dialog.FileName : null;
    }

    public SaveChangesChoice AskSaveChanges(string projectName)
    {
        MessageBoxResult result = ShowMessage(
            $"'{projectName}'의 변경 내용을 저장하시겠습니까?",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        return result switch
        {
            MessageBoxResult.Yes => SaveChangesChoice.Save,
            MessageBoxResult.No => SaveChangesChoice.Discard,
            _ => SaveChangesChoice.Cancel,
        };
    }

    public void ShowError(string message) => ShowMessage(message, MessageBoxButton.OK, MessageBoxImage.Error);

    public void ShowWarning(string message) => ShowMessage(message, MessageBoxButton.OK, MessageBoxImage.Warning);

    private static string ProjectFilter(string extension) =>
        $"FilmCreator 프로젝트 (*{extension})|*{extension}|모든 파일|*.*";

    private static bool Show(CommonDialog dialog)
    {
        Window? owner = Owner;
        return (owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) == true;
    }

    private static MessageBoxResult ShowMessage(string message, MessageBoxButton buttons, MessageBoxImage image)
    {
        Window? owner = Owner;
        return owner is null
            ? MessageBox.Show(message, Caption, buttons, image)
            : MessageBox.Show(owner, message, Caption, buttons, image);
    }
}
