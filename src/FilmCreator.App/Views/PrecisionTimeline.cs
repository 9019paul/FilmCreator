using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using FilmCreator.App.ViewModels;

namespace FilmCreator.App.Views;

public sealed class PrecisionTimeline : FrameworkElement
{
    static readonly string[] Names=["자막","겹친 소재","주 장면","대사","음악"];
    static readonly Brush[] Colors=[Brushes.DarkGoldenrod,Brushes.DarkCyan,Brushes.SteelBlue,Brushes.MediumVioletRed,Brushes.SlateBlue];
    const int Labels=68, Row=21;
    public static readonly DependencyProperty ItemsProperty=DependencyProperty.Register(nameof(Items),typeof(IReadOnlyList<PrecisionItem>),typeof(PrecisionTimeline),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
    public IReadOnlyList<PrecisionItem>? Items{get=>(IReadOnlyList<PrecisionItem>?)GetValue(ItemsProperty);set=>SetValue(ItemsProperty,value);}
    public static readonly DependencyProperty ZoomProperty=DependencyProperty.Register(nameof(Zoom),typeof(double),typeof(PrecisionTimeline),new FrameworkPropertyMetadata(1d,FrameworkPropertyMetadataOptions.AffectsRender));
    public double Zoom{get=>(double)GetValue(ZoomProperty);set=>SetValue(ZoomProperty,value);}
    double origin;
    double Total=>Math.Max(1,Items?.Select(i=>i.Start+i.Duration).DefaultIfEmpty(1).Max()??1);
    double Span=>Total/Math.Max(1,Zoom);
    double Scale=>Math.Max(1,ActualWidth-Labels)/Span;
    public void Center(double time){origin=Math.Clamp(time-Span/2,0,Math.Max(0,Total-Span));InvalidateVisual();}
    protected override void OnMouseWheel(MouseWheelEventArgs e){
        Center(origin+Span/2-Math.Sign(e.Delta)*Span*0.25);e.Handled=true;
    }
    protected override void OnRender(DrawingContext g){
        origin=Math.Clamp(origin,0,Math.Max(0,Total-Span));
        g.DrawRectangle(Brushes.White,null,new Rect(RenderSize));
        var axis=new Pen(Brushes.LightGray,1);
        void Text(string s,double x,double y,Brush brush,double width){
            if(width<4)return;
            var t=new FormattedText(s,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface("Malgun Gothic"),11,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip){MaxTextWidth=width,MaxLineCount=1,Trimming=TextTrimming.CharacterEllipsis};
            g.DrawText(t,new Point(x,y));
        }
        for(int i=0;i<5;i++){
            double y=(i+1)*Row;
            g.DrawLine(axis,new Point(0,y),new Point(ActualWidth,y));
            Text(Names[i],5,y+2,Brushes.DimGray,Labels-8);
        }
        for(int i=0;i<6;i++){
            double t=origin+i*Span/6;
            double x=Labels+(t-origin)*Scale;
            g.DrawLine(axis,new Point(x,0),new Point(x,6*Row));
            Text($"{t:0.##}초",x+2,1,Brushes.DimGray,Math.Max(5,(ActualWidth-Labels)/6-4));
        }
        foreach(var item in Items??[]){
            double x=Math.Max(Labels,Labels+(item.Start-origin)*Scale);
            double end=Math.Min(ActualWidth,Labels+(item.Start+item.Duration-origin)*Scale);
            if(end<=x)continue;
            double y=(item.Lane+1)*Row+1;
            g.DrawRoundedRectangle(Colors[item.Lane],null,new Rect(x,y,end-x,Row-2),3,3);
            Text(item.Name,x+3,y+1,Brushes.White,end-x-6);
        }
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){
        if(DataContext is not MainViewModel vm || vm.IsBusy)return;
        var pos=e.GetPosition(this);if(pos.X<Labels)return;
        int lane=(int)(pos.Y/Row)-1;
        double time=origin+(pos.X-Labels)/Scale;
        if(lane==-1){vm.SeekTimeline(time);return;}
        var item=Items?.LastOrDefault(i=>i.Lane==lane && i.Start<=time && time<i.Start+i.Duration);
        if(item!=null)vm.OpenPrecisionItem(item,e.ClickCount>=2);
    }
}
