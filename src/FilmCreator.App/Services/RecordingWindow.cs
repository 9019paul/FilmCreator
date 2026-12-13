using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using FilmCreator.Core.Services;
namespace FilmCreator.App.Services;

public sealed class RecordingWindow : Window
{
    readonly FfmpegRunner runner;
    readonly string destination;
    readonly ComboBox devices=new(){MinWidth=320,Margin=new Thickness(0,6,0,12)};
    readonly TextBlock status=new(){Text="마이크 장치를 찾는 중…",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12)};
    readonly Button start=new(){Content="녹음 시작",Padding=new Thickness(12,8,12,8),Margin=new Thickness(4)};
    readonly Button stop=new(){Content="녹음 정지",Padding=new Thickness(12,8,12,8),Margin=new Thickness(4),IsEnabled=false};
    readonly Button use=new(){Content="작품에 추가",Padding=new Thickness(12,8,12,8),Margin=new Thickness(4),IsEnabled=false};
    Process? process;Task<string>? errors;bool stopping;bool stopped;
    public RecordingWindow(FfmpegRunner runner,string destination)
    {
        this.runner=runner;this.destination=destination;Title="내레이션 녹음";Width=550;SizeToContent=SizeToContent.Height;Owner=Application.Current.MainWindow;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new StackPanel{Margin=new Thickness(20)};panel.Children.Add(new TextBlock{Text="마이크를 선택하고 녹음 시작을 누르세요. 정지한 뒤 작품에 추가할 수 있습니다.",TextWrapping=TextWrapping.Wrap});panel.Children.Add(devices);panel.Children.Add(status);
        var bar=new StackPanel{Orientation=Orientation.Horizontal};bar.Children.Add(start);bar.Children.Add(stop);bar.Children.Add(use);panel.Children.Add(bar);Content=panel;
        Loaded+=async(_,_)=>{try{string listing=await runner.RunAsync(["-hide_banner","-list_devices","true","-f","dshow","-i","dummy"],allowFailure:true);var names=Regex.Matches(listing, @"""([^""]+)"" \(audio\)").Select(m=>m.Groups[1].Value).Distinct().ToArray();devices.ItemsSource=names;devices.SelectedIndex=names.Length>0?0:-1;start.IsEnabled=names.Length>0;status.Text=names.Length>0?"녹음할 준비가 되었습니다.":"사용 가능한 마이크가 없습니다. Windows의 마이크 연결과 앱 접근 권한을 확인하세요.";}catch(Exception ex){status.Text=ex.Message;start.IsEnabled=false;}};
        start.Click+=(_,_)=>Begin();stop.Click+=async(_,_)=>await StopAsync();use.Click+=(_,_)=>{DialogResult=true;};
        Closing+=async(_,e)=>{if(process is {HasExited:false}){e.Cancel=true;if(!stopping){await StopAsync();Close();}return;}if(DialogResult!=true&&File.Exists(destination))File.Delete(destination);process?.Dispose();};
    }
    void Begin()
    {
        try
        {
            if(devices.SelectedItem is not string device)return;
            var info=new ProcessStartInfo(runner.Executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true};foreach(string arg in new[]{"-hide_banner","-y","-f","dshow","-i","audio="+device,"-ac","2","-ar","48000","-c:a","pcm_s16le",destination})info.ArgumentList.Add(arg);
            process=Process.Start(info)??throw new InvalidOperationException("녹음을 시작하지 못했습니다.");errors=process.StandardError.ReadToEndAsync();start.IsEnabled=false;stop.IsEnabled=true;devices.IsEnabled=false;status.Text="녹음 중입니다. 정지 버튼을 누르면 WAV 파일로 보관합니다.";
            _=WatchAsync();
        }
        catch(Exception ex){status.Text=ex.Message;}
    }
    async Task WatchAsync(){if(process is null)return;await process.WaitForExitAsync();if(!stopping&&!stopped){status.Text="녹음 장치가 종료되었습니다. "+(errors is null?"":await errors);stop.IsEnabled=false;start.IsEnabled=true;devices.IsEnabled=true;}}
    async Task StopAsync()
    {
        if(process is null||stopping)return;stopping=true;stop.IsEnabled=false;
        try {if(!process.HasExited){await process.StandardInput.WriteLineAsync("q");await process.StandardInput.FlushAsync();if(await Task.WhenAny(process.WaitForExitAsync(),Task.Delay(5000)) is {} && !process.HasExited)process.Kill(true);await process.WaitForExitAsync();}var detail=errors is null?"":await errors;use.IsEnabled=process.ExitCode==0&&File.Exists(destination)&&new FileInfo(destination).Length>44;status.Text=use.IsEnabled?"녹음을 저장했습니다. 작품에 추가하거나 창을 닫아 취소하세요.":"녹음하지 못했습니다. "+detail;stopped=true;}
        catch(Exception ex){status.Text=ex.Message;}finally{stopping=false;}
    }
}
