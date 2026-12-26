using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace Startwerk;

internal static class DialogDesign
{
    internal static void Apply(Window window, double minBody=0)
    {
        if(window.Owner is Window owner)
            window.Resources.MergedDictionaries.Add(owner.Resources);
        else
            window.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/Startwerk;component/Design.xaml",UriKind.Relative)});
        window.SetResourceReference(Control.BackgroundProperty,"BaseBg");
        window.SetResourceReference(Control.ForegroundProperty,"Ink");
        window.SetResourceReference(Control.TemplateProperty,"DialogFrame");
        window.FontFamily=new FontFamily("Segoe UI");
        window.FontSize=14;
        window.UseLayoutRounding=true;
        TextOptions.SetTextFormattingMode(window,TextFormattingMode.Display);
        if(!window.Title.StartsWith("Startwerk"))window.Title="Startwerk · "+window.Title;
        var area=SystemParameters.WorkArea;
        window.MinWidth=Math.Min(window.MinWidth,area.Width);
        window.MinHeight=Math.Min(window.MinHeight,area.Height);
        if(!double.IsNaN(window.Height))window.Height=Math.Min(area.Height,window.Height);
        if(!double.IsNaN(window.Width))window.Width=Math.Min(area.Width,window.Width);
        window.MaxHeight=Math.Min(window.MaxHeight,area.Height);
        if(minBody>0&&window.Content is FrameworkElement body)
        {
            window.Content=null;
            body.MinHeight=minBody;
            var scroll=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalContentAlignment=VerticalAlignment.Stretch};
            scroll.SizeChanged+=(_,_)=>body.Height=Math.Max(minBody,scroll.ActualHeight-body.Margin.Top-body.Margin.Bottom-2);
            window.Content=scroll;
        }
        WindowChrome.SetWindowChrome(window,new WindowChrome{
            CaptionHeight=47,GlassFrameThickness=new(0),UseAeroCaptionButtons=false,
            ResizeBorderThickness=new(window.ResizeMode==ResizeMode.NoResize?0:6)});
        window.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand,(_,_)=>window.Close()));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand,(_,_)=>window.WindowState=WindowState.Maximized));
        window.CommandBindings.Add(new CommandBinding(SystemCommands.RestoreWindowCommand,(_,_)=>window.WindowState=WindowState.Normal));
        window.KeyDown+=(_,e)=>{
            if(e.Key!=Key.Escape||e.Handled||Keyboard.FocusedElement is ComboBox {IsDropDownOpen:true})return;
            e.Handled=true;
            window.Close();
        };
    }

    internal static void Primary(Button button)
    {
        button.SetResourceReference(Control.BackgroundProperty,"Blue");
        button.Foreground=Brushes.White;
        button.FontWeight=FontWeights.SemiBold;
    }

    internal static MessageBoxResult Show(string text,string title,MessageBoxButton buttons,MessageBoxImage icon,MessageBoxResult preferred=MessageBoxResult.None)
        =>Show(null,text,title,buttons,icon,preferred);

    internal static MessageBoxResult Show(Window? owner,string text,string title="Startwerk",MessageBoxButton buttons=MessageBoxButton.OK,
        MessageBoxImage icon=MessageBoxImage.Information,MessageBoxResult preferred=MessageBoxResult.None)
    {
        var dialog=new Window{Owner=owner,Title=title,Width=570,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=owner==null?WindowStartupLocation.CenterScreen:WindowStartupLocation.CenterOwner};
        Apply(dialog);
        var body=new StackPanel{Margin=new(22)};
        dialog.Content=body;
        bool warning=icon is MessageBoxImage.Error or MessageBoxImage.Warning;
        var heading=new TextBlock{Text=warning?"Bitte beachten":buttons==MessageBoxButton.OK?"Hinweis":"Deine Auswahl",
            FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,12)};
        if(warning)heading.Foreground=((SolidColorBrush)dialog.Resources["BaseBg"]).Color.R<128?Brushes.Orange:Brushes.SaddleBrown;
        body.Children.Add(heading);
        var message=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=15};
        body.Children.Add(new Border{Style=(Style)dialog.Resources["Panel"],Child=new ScrollViewer{
            Content=message,MaxHeight=SystemParameters.WorkArea.Height*.54,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}});
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new(0,18,0,0)};
        body.Children.Add(actions);
        MessageBoxResult result=buttons switch{
            MessageBoxButton.OK=>MessageBoxResult.OK,MessageBoxButton.YesNo=>MessageBoxResult.No,_=>MessageBoxResult.Cancel};
        void Add(string label,MessageBoxResult choice)
        {
            var b=new Button{Content=label,MinWidth=92,IsDefault=choice==(preferred==MessageBoxResult.None?result:preferred)};
            if(b.IsDefault)Primary(b);
            b.Click+=(_,_)=>{result=choice;dialog.Close();};
            if(b.IsDefault)dialog.Loaded+=(_,_)=>b.Focus();
            actions.Children.Add(b);
        }
        if(buttons is MessageBoxButton.YesNo or MessageBoxButton.YesNoCancel){Add("Ja",MessageBoxResult.Yes);Add("Nein",MessageBoxResult.No);}
        else Add("OK",MessageBoxResult.OK);
        if(buttons is MessageBoxButton.YesNoCancel or MessageBoxButton.OKCancel)Add("Abbrechen",MessageBoxResult.Cancel);
        dialog.ShowDialog();
        return result;
    }
}
