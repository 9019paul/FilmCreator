using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FilmCreator.Core.Models;
using FilmCreator.Core.Services;
namespace FilmCreator.App.Services;

public static class TextRasterizer
{
    public static RenderedText Render(TextOverlay overlay,ExportProfile profile,string directory)
    {
        var brush=(Brush)new BrushConverter().ConvertFromString(overlay.Color)!;
        var text=new FormattedText(overlay.Text,CultureInfo.GetCultureInfo("ko-KR"),FlowDirection.LeftToRight,
            new Typeface(new FontFamily(overlay.FontFamily),FontStyles.Normal,overlay.Bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),
            overlay.FontSize*profile.Height/720,brush,1) {MaxTextWidth=Math.Max(10,overlay.Width*profile.Width),TextAlignment=TextAlignment.Center};
        int width=(int)Math.Ceiling(text.MaxTextWidth)+8,height=Math.Max(2,(int)Math.Ceiling(text.Height)+8);
        if(height>8192)throw new InvalidOperationException("글자가 너무 깁니다. 자막을 나눠 주세요.");
        var visual=new DrawingVisual();using(var dc=visual.RenderOpen())
        {
            var geometry=text.BuildGeometry(new Point(4,4));dc.DrawGeometry(null,new Pen(Brushes.Black,Math.Max(1,profile.Height/360d)),geometry);
            dc.DrawText(text,new Point(4,4));
        }
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);
        Directory.CreateDirectory(directory);string file=Path.Combine(directory,overlay.Id+".png");var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(file))encoder.Save(stream);
        return new(overlay,file);
    }
    public static string BlackFrame(string directory)
    {
        Directory.CreateDirectory(directory);string file=Path.Combine(directory,"title-background.png");
        if(!File.Exists(file)){var visual=new DrawingVisual();using(var dc=visual.RenderOpen())dc.DrawRectangle(Brushes.Black,null,new Rect(0,0,1280,720));var bitmap=new RenderTargetBitmap(1280,720,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(file);encoder.Save(stream);}return file;
    }
}
