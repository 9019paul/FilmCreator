using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
namespace FilmCreator.App.Services;

public sealed partial class StudioForm : Window
{
    readonly StackPanel panel=new() { Margin=new Thickness(18) };
    readonly Dictionary<string,FrameworkElement> fields=new();
    readonly TextBlock error=new() { Foreground=Brushes.Firebrick,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0) };
    public Func<bool>? ValidateInput { get; set; }
    public StudioForm(string title)
    {
        Title=title;Width=490;MaxHeight=780;SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;Owner=Application.Current?.MainWindow;
        var outer=new DockPanel();var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(12)};
        var ok=new Button {Content="적용",IsDefault=true,Padding=new Thickness(20,7,20,7),Margin=new Thickness(4)};
        var cancel=new Button {Content="취소",IsCancel=true,Padding=new Thickness(20,7,20,7),Margin=new Thickness(4)};
        ok.Click+=(_,_)=> {try {if(ValidateInput?.Invoke()!=false)DialogResult=true;}catch(Exception ex){error.Text=ex.Message;}};
        buttons.Children.Add(ok);buttons.Children.Add(cancel);DockPanel.SetDock(buttons,Dock.Bottom);outer.Children.Add(buttons);
        panel.Children.Add(error);outer.Children.Add(new ScrollViewer {Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});Content=outer;
    }
    public void Note(string text)=>panel.Children.Add(new TextBlock {Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,8)});
    public void Text(string key,string label,object? value,bool multiline=false)
    {
        panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,7,0,3)});
        var box=new TextBox{Text=Convert.ToString(value,CultureInfo.InvariantCulture)??"",Padding=new Thickness(5),AcceptsReturn=multiline,Height=multiline?90:28,VerticalScrollBarVisibility=multiline?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden};
        panel.Children.Add(box);fields[key]=box;
    }
    public void Check(string key,string label,bool value){var box=new CheckBox{Content=label,IsChecked=value,Margin=new Thickness(0,9,0,3)};fields[key]=box;panel.Children.Add(box);}
    public void PickFile(string key, string label, string? value, string filter)
    {
        Text(key, label, value);
        var box = (TextBox)fields[key];
        box.IsReadOnly = true;
        var button = new Button { Content = "파일 찾아보기…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,4,0,0) };
        button.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = label, Filter = filter };
            if (dialog.ShowDialog(this) == true) box.Text = dialog.FileName;
        };
        panel.Children.Add(button);
    }
    public void Choice<T>(string key,string label,T value) where T:struct,Enum
    {
        panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,7,0,3)});
        var options=Enum.GetValues<T>().Select(v=>new ChoiceItem(v,Label(v.ToString()))).ToArray();
        var box=new ComboBox{ItemsSource=options,SelectedItem=options.First(x=>Equals(x.Value,value)),Padding=new Thickness(4)};fields[key]=box;panel.Children.Add(box);
    }
    public string Get(string key)=>((TextBox)fields[key]).Text;
    public bool Bool(string key)=>((CheckBox)fields[key]).IsChecked==true;
    public T EnumValue<T>(string key) where T:struct,Enum => (T)((ChoiceItem)((ComboBox)fields[key]).SelectedItem).Value;
    sealed record ChoiceItem(object Value,string Text) { public override string ToString()=>Text; }
    static string Label(string value)=>value switch { "None"=>"없음", "Grayscale"=>"흑백", "Sepia"=>"세피아", "Blur"=>"흐림", "Fade"=>"서서히 겹치기", "WipeLeft"=>"왼쪽으로 닦기", "SlideLeft"=>"왼쪽으로 밀기", "Scroll"=>"위로 흐르기", "Video"=>"영상 원본 소리", "Music"=>"배경음악", "Narration"=>"내레이션", _=>value };
    public double Number(string key,double min,double max)
    {
        if(!double.TryParse(Get(key),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)||!double.IsFinite(n)||n<min||n>max)throw new InvalidOperationException($"값은 {min}~{max} 범위의 숫자로 입력하세요."); return n;
    }
    public int Integer(string key,int min,int max){double n=Number(key,min,max);if(n!=Math.Truncate(n))throw new InvalidOperationException("정수로 입력하세요.");return (int)n;}
}

public static class StudioList
{
    public static void Show<T>(string title,Func<IEnumerable<T>> items,Action<T> edit,Action<T> delete,Action? add=null)
    {
        var w=new Window{Title=title,Width=650,Height=420,Owner=Application.Current.MainWindow,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var list=new ListBox{Margin=new Thickness(10)};
        void Refresh(){list.ItemsSource=items().ToArray();}
        var dock=new DockPanel();var bar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(8)};
        void Button(string name,Action action){var b=new Button{Content=name,Padding=new Thickness(12,6,12,6),Margin=new Thickness(4)};b.Click+=(_,_)=>{action();Refresh();};bar.Children.Add(b);}
        if(add is not null)Button("추가",add);
        Button("편집",()=>{if(list.SelectedItem is T t)edit(t);});Button("삭제",()=>{if(list.SelectedItem is T t)delete(t);});Button("닫기",()=>w.Close());
        DockPanel.SetDock(bar,Dock.Bottom);dock.Children.Add(bar);dock.Children.Add(list);w.Content=dock;Refresh();w.ShowDialog();
    }
}
