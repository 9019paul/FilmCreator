using System.IO;
using System.Windows;
using System.Windows.Threading;
using FilmCreator.App.Services;
using FilmCreator.App.ViewModels;
using FilmCreator.App.Views;
using FilmCreator.Core.Services;
using FilmCreator.Core.Services.Serialization;

namespace FilmCreator.App;

/// <summary>
/// 시작점. 필요한 서비스를 한곳에서 만들어 ViewModel과 창에 연결한다(별도 DI 컨테이너 없음).
/// 명령행 첫 인수로 .filmcreator 경로가 오면 바로 연다.
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var session = new ProjectSession(new FilmCreatorProjectSerializer());
        var importService = new MediaImportService(new WindowsMediaInfoProvider());
        var preview = new PreviewViewModel(new WpfMediaPlaybackEngine());
        var viewModel = new MainViewModel(session, importService, new DialogService(), new ThumbnailService(), preview);

        var window = new MainWindow(viewModel);
        MainWindow = window;
        window.Show();

        string? startupPath = e.Args.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(startupPath) && File.Exists(startupPath))
            viewModel.OpenFromPath(startupPath);
        else if (viewModel.HasRecovery)
            Dispatcher.BeginInvoke(() => MessageBox.Show(window, "복구할 자동 저장이 있습니다. 프로젝트 관리 → 자동 저장 복구에서 선택할 수 있습니다.", "FilmCreator", MessageBoxButton.OK, MessageBoxImage.Information));
    }

    // 예상하지 못한 오류가 나도 앱 전체가 꺼지지 않게 사용자에게 알리고 계속 실행한다.
    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            MainWindow,
            $"예상하지 못한 오류가 발생했습니다.\n\n{e.Exception.Message}",
            "FilmCreator",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
