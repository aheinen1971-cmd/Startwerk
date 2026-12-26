using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ShapePath=System.Windows.Shapes.Path;
using FilePath=System.IO.Path;


namespace Startwerk;
public partial class MainWindow
{
    readonly List<double> samples=[];
    CapacityProgress? previousSample;
    bool light,writing;
    static readonly string themePath=FilePath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Startwerk","theme.txt");
    static SolidColorBrush Paint(string hex)=>new((Color)ColorConverter.ConvertFromString(hex));
    readonly Dictionary<string,object> night=new();
    void SetupDashboard()
    {
        notices.Load();RefreshBadge();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        foreach(string key in new[]{"BaseBg","Side","Card","Edge","Ink","Muted","Accent","Hover","Hero"})
            night[key]=Resources[key];
        try{if(File.Exists(themePath)&&File.ReadAllText(themePath)=="light")ApplyTheme(true);}catch(IOException){}
        Targets.SelectionChanged+=(_,_)=>{if(!busy)ShowSelection();};
        CancelCapacityButton.IsVisibleChanged+=(_,_)=>SyncAction();
        Navigate(HomeNav);

    }
    void WindowAction(object sender,RoutedEventArgs e)
    {
        switch(((Button)sender).Tag){
            case "0":WindowState=WindowState.Minimized;break;
            case "1":WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;break;
            case "2":Close();break;
        }
    }
    void ApplyTheme(bool value)
    {
        light=value;Aura.Opacity=value?.23:1;
        string[] colors=["#F0F5FB","#FFFFFF","#FFFFFF","#C6D6E7","#112641","#465F79","#006ABC","#DBEAFA","#E6F3FF"];
        int i=0;
        foreach(var pair in night)Resources[pair.Key]=value?Paint(colors[i++]):pair.Value;
        ThemeButton.Content=value?"\uE708":"\uE706";
        DrawPlot();
    }
    void ToggleTheme(object sender,RoutedEventArgs e)
    {
        ApplyTheme(!light);
        try{
            Directory.CreateDirectory(FilePath.GetDirectoryName(themePath)!);
            File.WriteAllText(themePath,light?"light":"dark");
        }catch(Exception ex){AddLog("Design nicht gespeichert: "+ex.Message);}
    }
    void SwitchPage(object sender,RoutedEventArgs e)=>Navigate((Button)sender);
    void Navigate(Button nav)
    {
        HomePage.Visibility=nav==HomeNav?Visibility.Visible:Visibility.Collapsed;
        Preferences.Visibility=nav==PrefsNav?Visibility.Visible:Visibility.Collapsed;
        UsbPage.Visibility=nav==UsbNav||nav==CheckNav?Visibility.Visible:Visibility.Collapsed;
        foreach(var b in new[]{HomeNav,UsbNav,CheckNav,PrefsNav}){
            b.Background=b==nav?(Brush)Resources["Blue"]:Brushes.Transparent;
            if(b==nav)b.Foreground=Brushes.White;else b.ClearValue(ForegroundProperty);
        }
        if(nav==CheckNav)Dispatcher.InvokeAsync(()=>{Targets.BringIntoView();Targets.Focus();CapacityButton.BringIntoView();});
        if(nav==UsbNav){if(busy)UsbPage.ScrollToEnd();else UsbPage.ScrollToTop();}
        if(nav==HomeNav&&!busy){ShowSelection();LoadLibrary();}
    }
    void ShowSelection()
    {
        SourceLine.Text=selectedImage==null?"Windows · Linux · IMG":FilePath.GetFileName(selectedImage.Path);
        SourceLine.ToolTip=selectedImage?.Path;
        TargetLine.Text=Targets.SelectedItem is Target t?"→  "+t.Label:
            Targets.Items.Count>0?"→  USB-Ziel auswählen":"USB-Stick anschließen";
    }
    void ShowHealth(WebsiteReport report)
    {
        HealthDot.Fill=report.Failures>0?Brushes.OrangeRed:report.BrowserChecks>0?Brushes.Orange:Brushes.LimeGreen;
        HealthText.Text=report.ButtonText;
        if(WebsiteSafety.Due(report,DateTime.UtcNow)||report.Results.Length==0){
            HealthDot.Fill=Brushes.Orange;
            HealthText.Text="Webseitenprüfung fällig";
        }
        HealthTime.Text="Zuletzt geprüft am "+report.CompletedUtc.ToLocalTime().ToString("dd.MM. · HH:mm");
        Health.ToolTip=report.Summary;
    }
    readonly Dictionary<string,(long Size,DateTime Modified)> verifiedImages=new(StringComparer.OrdinalIgnoreCase);
    void MarkVerified(string path,bool verified)
    {
        verifiedImages.Remove(path);
        if(!verified)return;
        try{
            var f=new FileInfo(path);
            if(f.Exists)verifiedImages[path]=(f.Length,f.LastWriteTimeUtc);
        }catch(IOException){}
    }
    bool WasVerified(string path)
    {
        if(!verifiedImages.TryGetValue(path,out var stamp))return false;
        try{
            var f=new FileInfo(path);
            return f.Exists&&stamp==(f.Length,f.LastWriteTimeUtc);
        }catch(IOException){return false;}
    }
    IEnumerable<string> LibraryPaths(bool all=false)
    {

        var paths=new List<string>();
        if(selectedImage!=null)paths.Add(selectedImage.Path);
        foreach(var dir in new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            FilePath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads")})
        {
            try{paths.AddRange(Directory.EnumerateFiles(dir,"*.iso").Take(all?int.MaxValue:100));}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists);
    }
    void LoadLibrary()
    {
        Library.Children.Clear();
        foreach(string path in LibraryPaths())
        {
            string name=FilePath.GetFileName(path);
            bool mint=name.Contains("mint",StringComparison.OrdinalIgnoreCase);
            bool win=name.Contains("windows",StringComparison.OrdinalIgnoreCase)||name.Contains("win11",StringComparison.OrdinalIgnoreCase)||name.Contains("clientpro",StringComparison.OrdinalIgnoreCase);
            var row=new DockPanel();
            var badge=new Border{Background=Paint(win?"#007CD5":mint?"#448726":"#CD4806"),CornerRadius=new(win?3:12),Width=28,Height=28,Margin=new(0,0,10,0),
                Child=new TextBlock{Text=win?"\uE782":mint?"lm":"ISO",FontFamily=new(win?"Segoe MDL2 Assets":"Segoe UI"),FontSize=win?18:12,FontWeight=FontWeights.Bold,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center}};
            if(win){
                badge.Background=Brushes.Transparent;
                badge.Child=new ShapePath{Fill=Paint("#10B9FF"),Data=Geometry.Parse("M1,1H13V13H1Z M15,1H27V13H15Z M1,15H13V27H1Z M15,15H27V27H15Z")};
            }
            row.Children.Add(badge);
            var state=new TextBlock{Text=selectedImage?.Path==path?"Ausgewählt":"Lokal",FontSize=13,VerticalAlignment=VerticalAlignment.Center,Margin=new(8,0,0,0)};
            state.SetResourceReference(ForegroundProperty,"Muted");
            if(WasVerified(path)){state.Text="✓ Geprüft";state.Foreground=Paint(light?"#127245":"#64E682");state.ToolTip="Prüfsumme in dieser Sitzung bestätigt";}
            DockPanel.SetDock(state,Dock.Right);row.Children.Add(state);
            row.Children.Add(new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap});
            var button=new Button{Content=row,ToolTip=path,HorizontalContentAlignment=HorizontalAlignment.Stretch,Background=Brushes.Transparent,Margin=new(0),Padding=new(6,6,6,6)};
            button.Click+=async(_,_)=>{if(!busy)await SelectImage(path);};
            Library.Children.Add(button);
        }
        if(Library.Children.Count>=3)return;
        Library.Children.Add(new Button{Content="+   Abbild auswählen",HorizontalContentAlignment=HorizontalAlignment.Left,Background=Brushes.Transparent,Padding=new(6,8,6,8)});
        ((Button)Library.Children[^1]).Click+=Browse;
    }
    void DashboardBusy(bool value)
    {
        DiagnosticNav.IsEnabled=LibraryNav.IsEnabled=Quick.IsEnabled=Library.IsEnabled=Preferences.IsEnabled=IsoNav.IsEnabled=AiButton.IsEnabled=Health.IsEnabled=!value;
        SystemState.Text=value?"Vorgang läuft":"System bereit";
        ReadyDot.Fill=value?Brushes.DeepSkyBlue:Brushes.LimeGreen;
        if(value){
            samples.Clear();previousSample=null;DrawPlot();SetRing(0);
            Rate.Text="– MiB/s";Eta.Text="–:–";Phase.Text="Schreiben";
            TaskTitle.Text="Vorbereitung …";PlotHint.Text="Warte auf Messwerte …";
        }else{
            ShowSelection();PlotHint.Text="Geschwindigkeit beim Schreiben";
            TaskTitle.Text=writing?Status.Text:"USB-Stick erstellen";
            if(!writing&&Progress.Value==0)SetRing(0);
        }
        SyncAction();
    }
    void SyncAction()
    {
        HeroAction.Content=busy&&capacityCancellation!=null?"Abbrechen":busy?"Details anzeigen":"USB-Stick erstellen";
        HeroAction.IsEnabled=capacityCancellation?.IsCancellationRequested!=true;
    }
    void HeroClick(object sender,RoutedEventArgs e)
    {
        if(busy&&capacityCancellation!=null){RequestCapacityCancellation();SyncAction();}
        else Navigate(UsbNav);
    }
    void SetRing(double percent)
    {
        Percent.Text=$"{Math.Floor(percent)} %";
        if(percent<=0){Ring.Data=null;return;}
        double angle=Math.Min(99.999,percent)*Math.PI/50;
        var path=new StreamGeometry();
        using(var c=path.Open()){
            c.BeginFigure(new Point(83,6),false,false);
            c.ArcTo(new Point(83+77*Math.Sin(angle),83-77*Math.Cos(angle)),new Size(77,77),0,percent>50,SweepDirection.Clockwise,true,false);
        }
        Ring.Data=path;
    }
    void ShowSample(CapacityProgress state,bool test)
    {
        if(capacityCancellation?.IsCancellationRequested==true)return;
        if(previousSample?.Phase!=state.Phase){samples.Clear();previousSample=null;}
        var prev=previousSample;
        double seconds=state.ElapsedSeconds-(prev?.ElapsedSeconds??0);
        if(seconds<.25&&state.Done!=state.Total&&prev!=null)return;
        if(seconds>0){
            double rate=Math.Max(0,state.Done-(prev?.Done??0))/seconds/1048576;
            samples.Add(rate);if(samples.Count>90)samples.RemoveAt(0);
            Rate.Text=$"{rate:N1} MiB/s";
            previousSample=state;
        }
        SetRing(test?state.OverallPercent:state.PhasePercent);
        TaskTitle.Text=state.Phase=="read"?"Daten werden geprüft":test?"Kapazitätstest":"USB-Stick wird erstellt";
        Phase.Text=state.Phase=="write"?"Schreiben":"Lesen";
        Eta.Text=state.Remaining is {} t?$"{(int)t.TotalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}":"–:–";
        DrawPlot();
    }
    internal void PreviewDashboard(string mode)
    {
        if(mode=="linux"||mode=="windows"){Navigate(UsbNav);return;}
        if(mode=="check"){Navigate(CheckNav);return;}
        if(mode=="prefs"){Navigate(PrefsNav);return;}
        if(mode=="small"){Width=960;Height=640;}
        if(mode=="light")ApplyTheme(true);
        if(mode is not ("live" or "light" or "small"))return;
        capacityCancellation=new CancellationTokenSource();
        SetBusy(true);
        SourceLine.Text="Windows 11 Pro · 64 Bit";
        TargetLine.Text="→  Teststick · 32 GB";
        SystemState.Text="Simulation";
        long done=0;
        int[] speeds=[8,18,24,32,49,56,52,48,53,60,55,52,63,76,80,74,68,76,84,98,105,98,93,76,65,58,66,79,84,74,69,76,81,75,78,88,93,87,82,84,79,73,78,90,94,87,83,82,88,84];
        long total=speeds.Sum()*1048576L*100/68;
        for(int i=0;i<speeds.Length;i++)
            UpdateWriteProgress(new("write",done+=speeds[i]*1048576L,total,i+1));
    }
    internal void TestDashboard(Action<string> log)
    {
        void Require(bool ok,string name){if(!ok)throw new IOException(name);log("PASS: "+name);}
        ShowHealth(new WebsiteReport(DateTime.UtcNow.AddDays(-1),[]));
        Require(HealthText.Text=="Webseitenprüfung fällig","Stale report not shown as healthy");
        Navigate(UsbNav);Require(UsbPage.Visibility==Visibility.Visible&&HomePage.Visibility==Visibility.Collapsed,"USB page");
        Navigate(PrefsNav);Require(Preferences.Visibility==Visibility.Visible&&UsbPage.Visibility==Visibility.Collapsed,"Settings page");
        Navigate(HomeNav);
        ApplyTheme(true);Require(light&&Resources["Ink"]!=night["Ink"],"Light palette");
        ApplyTheme(false);Require(!light&&Resources["Ink"]==night["Ink"],"Dark palette");
        PreviewDashboard("live");
        Require(Percent.Text=="68 %"&&Ring.Data!=null&&samples.Count==50&&Rate.Text.Contains("84"),"Ring, graph and transfer speed");
        Require(!StartButton.IsEnabled&&!Library.IsEnabled&&!Quick.IsEnabled&&HeroAction.IsEnabled,"No competing write during transfer");
        UpdateWriteProgress(new("read",512,1024,5));
        Require(samples.Count==1&&Percent.Text=="50 %"&&Eta.Text=="00:00:05","Readback resets graph and phase ETA");
        HeroClick(HeroAction,new RoutedEventArgs());
        Require(capacityCancellation!.IsCancellationRequested&&!HeroAction.IsEnabled,"Dashboard requests cancellation");
        UpdateWriteProgress(new("read",1024,1024,6));
        Require(Percent.Text=="50 %","Ignore post-cancel measurement");
        capacityCancellation.Dispose();capacityCancellation=null;SetBusy(false);
        Require(StartButton.IsEnabled&&HeroAction.IsEnabled&&Library.IsEnabled,"Controls restored");
    }
    void ResizePlot(object sender,SizeChangedEventArgs e)=>DrawPlot();
    void DrawPlot()
    {
        double w=Plot.ActualWidth,h=Plot.ActualHeight;
        if(w<=0||h<=0)return;
        Graph.Children.Clear();
        double max=Math.Max(40,Math.Ceiling(samples.DefaultIfEmpty().Max()/40)*40);
        var ticks=new[]{Tick0,Tick1,Tick2,Tick3,Tick4};
        for(int i=0;i<5;i++){
            ticks[i].Text=$"{max*(4-i)/4:0} MiB/s";
            ticks[i].VerticalAlignment=VerticalAlignment.Top;
            Canvas.SetRight(ticks[i],0);Canvas.SetTop(ticks[i],i*h/4);
        }
        void Line(double x,double y,double x2,double y2)=>Graph.Children.Add(new System.Windows.Shapes.Line{X1=x,Y1=y,X2=x2,Y2=y2,Stroke=(Brush)Resources["Edge"],Opacity=.6});
        for(int i=0;i<=4;i++)Line(0,i*h/4,w,i*h/4);
        for(int i=0;i<=10;i++)Line(i*w/10,0,i*w/10,h);
        PlotHint.Visibility=samples.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(samples.Count==0)return;
        var points=new PointCollection();
        for(int i=0;i<samples.Count;i++)points.Add(new Point(i*(w-6)/Math.Max(1,samples.Count-1)+3,3+(h-6)*(1-samples[i]/max)));
        var area=new PointCollection(points){new(w,h),new(0,h)};
        Graph.Children.Add(new Polygon{Points=area,Fill=new LinearGradientBrush(Color.FromArgb(160,0,152,255),Color.FromArgb(0,0,120,255),90)});
        Graph.Children.Add(new Polyline{Points=points,Stroke=(Brush)Resources["Accent"],StrokeThickness=2});
        var dot=new Ellipse{Width=7,Height=7,Fill=(Brush)Resources["Accent"]};
        Canvas.SetLeft(dot,points[^1].X-3.5);Canvas.SetTop(dot,points[^1].Y-3.5);Graph.Children.Add(dot);
    }
}
