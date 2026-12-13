using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FilmCreator.Core.Services;

namespace FilmCreator.App.Services;

public sealed partial class StudioForm
{
    public void Waveform(string file, string ffmpeg, double from, double to)
    {
        var frame=new Grid{Height=72,Background=Brushes.MidnightBlue,ClipToBounds=true};
        var image=new Image{Stretch=Stretch.Fill};
        var selection=new Border{Background=new SolidColorBrush(Color.FromArgb(80,90,210,255)),HorizontalAlignment=HorizontalAlignment.Left,IsHitTestVisible=false};
        frame.Children.Add(image);frame.Children.Add(selection);panel.Children.Add(frame);
        var status=new TextBlock{Text="파형을 끌어 대사 구간 선택",TextWrapping=TextWrapping.Wrap};
        var listen=new Button{Content="선택 구간 반복 듣기",Padding=new Thickness(8,3,8,3)};
        var zoom=new Button{Content="선택 구간 확대",Margin=new Thickness(5,0,0,0)};
        var reset=new Button{Content="처음 범위",Margin=new Thickness(5,0,0,0)};
        var bar=new WrapPanel();bar.Children.Add(listen);bar.Children.Add(zoom);bar.Children.Add(reset);
        panel.Children.Add(bar);panel.Children.Add(status);
        var folder=Path.Combine(Path.GetTempPath(),"filmcreator-wave-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var runner=new FfmpegRunner(ffmpeg);
        var player=new MediaPlayer();
        var lifetime=new CancellationTokenSource();
        var token=lifetime.Token;
        bool playing=false;
        double left=from,right=to;
        static string N(double x)=>x.ToString("0.########",CultureInfo.InvariantCulture);
        var input=(TextBox)fields["in"];var output=(TextBox)fields["out"];
        int active=0;
        void Cleanup(){if(token.IsCancellationRequested && active==0){try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}}
        Closed+=(_,_)=>{lifetime.Cancel();playing=false;player.Close();Cleanup();};
        async Task Draw()
        {
            active++;zoom.IsEnabled=reset.IsEnabled=false;
            try{
                string png=Path.Combine(folder,"wave.png");
                await runner.RunAsync(["-hide_banner","-loglevel","error","-y","-ss",N(left),"-t",N(right-left),"-i",file,"-filter_complex","[0:a:0]aformat=channel_layouts=mono,showwavespic=s=1100x100:colors=0x86dbe5[v]","-map","[v]","-frames:v","1",png],token);
                if(token.IsCancellationRequested)return;
                using var stream=File.OpenRead(png);
                var bmp=new BitmapImage();bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.StreamSource=stream;bmp.EndInit();bmp.Freeze();image.Source=bmp;
                status.Text=$"{left:0.###} – {right:0.###}초  ·  파형을 끌어 구간 선택";
            }catch(OperationCanceledException){}catch(Exception ex){status.Text=ex.Message;}
            finally{zoom.IsEnabled=reset.IsEnabled=true;active--;Cleanup();}
        }
        double? anchor=null;
        void Drag(double x){
            if(anchor is not double a || frame.ActualWidth<=0)return;
            x=Math.Clamp(x,0,frame.ActualWidth);double lo=Math.Min(a,x),hi=Math.Max(a,x);
            selection.Margin=new Thickness(lo,0,0,0);selection.Width=hi-lo;
            if(hi-lo<1)return;
            input.Text=N(left+(right-left)*lo/frame.ActualWidth);output.Text=N(left+(right-left)*hi/frame.ActualWidth);
        }
        frame.MouseLeftButtonDown+=(_,e)=>{anchor=e.GetPosition(frame).X;frame.CaptureMouse();};
        frame.MouseMove+=(_,e)=>Drag(e.GetPosition(frame).X);
        frame.MouseLeftButtonUp+=(_,e)=>{Drag(e.GetPosition(frame).X);anchor=null;frame.ReleaseMouseCapture();};
        (double Start,double End) Range(){
            double a=Number("in",0,86400*30),b=Number("out",0,86400*30);if(b==0)b=to;
            if(b-a<0.001-1e-8)throw new InvalidOperationException("0.001초 이상 선택하세요.");return(a,b);
        }
        zoom.Click+=async(_,_)=>{try{(left,right)=Range();selection.Width=0;await Draw();}catch(Exception ex){status.Text=ex.Message;}};
        reset.Click+=async(_,_)=>{left=from;right=to;selection.Width=0;await Draw();};
        player.MediaEnded+=(_,_)=>{if(playing){player.Position=TimeSpan.Zero;player.Play();}};
        listen.Click+=async(_,_)=>{
            if(playing){playing=false;player.Close();listen.Content="선택 구간 반복 듣기";return;}
            listen.IsEnabled=false;active++;
            try{
                var (a,b)=Range();string wav=Path.Combine(folder,"listen.wav");
                double speed=Number("speed",0.125,8),pitch=Number("pitch",-24,24);
                string effect="rubberband=tempo="+N(speed)+":pitch="+N(Math.Pow(2,pitch/12));
                await runner.RunAsync(["-hide_banner","-loglevel","error","-y","-ss",N(a),"-t",N(b-a),"-i",file,"-map","0:a:0","-vn","-af",effect,"-ar","48000","-ac","1",wav],token);
                token.ThrowIfCancellationRequested();player.Open(new Uri(wav));playing=true;player.Play();listen.Content="듣기 정지";
            }catch(OperationCanceledException){}catch(Exception ex){status.Text=ex.Message;}
            finally{listen.IsEnabled=true;active--;Cleanup();}
        };
        Loaded+=async(_,_)=>await Draw();
    }
}
