using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FilmCreator.App.ViewModels;

namespace FilmCreator.App.Views;

/// <summary>
/// 메인 창. 여기에는 화면 전용 동작(마우스 끌어 놓기, 창 닫기 확인 연결)만 둔다.
/// 저장·불러오기·순서 규칙은 ViewModel과 Core에 있다.
/// </summary>
public partial class MainWindow : Window
{
    private const string StoryboardDragFormat = "FilmCreator.StoryboardItem";

    private readonly MainViewModel _viewModel;
    private Point _dragStartPoint;
    private StoryboardItemViewModel? _dragCandidate;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    /// <summary>
    /// Movie Maker와 같은 재생 단축키: Space = 재생/일시 정지, J = 이전 프레임, L = 다음 프레임
    /// (06-preview-pipeline: RT_STRING 1425/1435/1441/1444). 글자 입력 칸에 포커스가 있으면 가로채지 않는다.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is TextBox)
            return;

        ICommand? command = e.Key switch
        {
            Key.Space => _viewModel.Preview.PlayPauseCommand,
            Key.J => _viewModel.Preview.PreviousFrameCommand,
            Key.L => _viewModel.Preview.NextFrameCommand,
            _ => null,
        };
        if (command is null)
            return;
        if (command.CanExecute(null))
            command.Execute(null);
        e.Handled = true;
    }

    private Point? _pictureStart;
    private void BeginPictureMove(object sender,MouseButtonEventArgs e)
    {
        if (!PrecisionPanel.IsExpanded || MoveLayer.IsChecked!=true || _viewModel.IsBusy ||
            _viewModel.SelectedItem?.Clip.Style.Layer is null)return;
        _pictureStart=e.GetPosition(PictureMonitor);
        PictureMonitor.CaptureMouse(); e.Handled=true;
    }
    private void EndPictureMove(object sender,MouseButtonEventArgs e)
    {
        if (_pictureStart is not Point start)return;
        _pictureStart=null; PictureMonitor.ReleaseMouseCapture();
        Vector delta=e.GetPosition(PictureMonitor)-start;
        if(delta.Length<2)return;
        double aspect=_viewModel.StandardAspect?4d/3:16d/9;
        double width=Math.Min(PictureMonitor.ActualWidth,PictureMonitor.ActualHeight*aspect);
        if(width>0)_viewModel.MovePicture(delta.X/width,delta.Y/(width/aspect));
        e.Handled=true;
    }
    private void TimeZoomChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(TrackDisplay!=null && _viewModel!=null)
            Dispatcher.BeginInvoke(new Action(()=>TrackDisplay.Center(_viewModel.SelectedTime)));
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_viewModel.ConfirmDiscardChanges())
        {
            e.Cancel = true;
            return;
        }
        _viewModel.Preview.Unload(); // 재생 중인 영상·소리 정리
        _viewModel.FinishSession();
    }

    // seek 막대 손잡이를 끄는 동안에는 재생 위치 갱신이 손잡이를 되돌리지 않게 한다.
    private void SeekSlider_DragStarted(object sender, DragStartedEventArgs e) => _viewModel.Preview.BeginScrub();

    private void SeekSlider_DragCompleted(object sender, DragCompletedEventArgs e) => _viewModel.Preview.EndScrub();

    private void Storyboard_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
        _dragCandidate = FindListBoxItem(e.OriginalSource as DependencyObject)?.DataContext as StoryboardItemViewModel;
    }

    private void Storyboard_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null || _viewModel.IsBusy)
            return;

        Point position = e.GetPosition(null);
        if (Math.Abs(position.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        StoryboardItemViewModel item = _dragCandidate;
        _dragCandidate = null;
        DragDrop.DoDragDrop(StoryboardList, new DataObject(StoryboardDragFormat, item), DragDropEffects.Move);
    }

    private void Storyboard_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(StoryboardDragFormat))
            e.Effects = DragDropEffects.Move;
        else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            e.Effects = DragDropEffects.Copy;
        else
            e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private async void Storyboard_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;

        if (e.Data.GetData(StoryboardDragFormat) is StoryboardItemViewModel dragged)
        {
            int fromIndex = _viewModel.StoryboardItems.IndexOf(dragged);
            if (fromIndex < 0)
                return;
            int insertIndex = GetInsertIndex(e);
            int toIndex = insertIndex > fromIndex ? insertIndex - 1 : insertIndex;
            _viewModel.MoveItem(fromIndex, toIndex);
        }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            await _viewModel.AddFilesAsync(files);
        }
    }

    /// <summary>놓은 위치가 어느 항목의 왼쪽/오른쪽 절반인지로 "이 앞에 끼워 넣을 위치"를 계산한다.</summary>
    private int GetInsertIndex(DragEventArgs e)
    {
        ListBoxItem? container = FindListBoxItem(e.OriginalSource as DependencyObject);
        if (container is null)
            return _viewModel.StoryboardItems.Count;

        int index = StoryboardList.ItemContainerGenerator.IndexFromContainer(container);
        if (index < 0)
            return _viewModel.StoryboardItems.Count;

        Point point = e.GetPosition(container);
        return point.X > container.ActualWidth / 2 ? index + 1 : index;
    }

    private void Storyboard_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel is null) return;
        _viewModel.SelectionIds.Clear();
        _viewModel.SelectionIds.AddRange(StoryboardList.SelectedItems.OfType<StoryboardItemViewModel>().Select(i => i.ClipId));
    }
    private void Storyboard_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.PropertiesCommand.CanExecute(null)) _viewModel.PropertiesCommand.Execute(null);
    }

    private static ListBoxItem? FindListBoxItem(DependencyObject? element)
    {
        while (element is not null and not ListBoxItem)
        {
            element = element is Visual or Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }
        return element as ListBoxItem;
    }
}
