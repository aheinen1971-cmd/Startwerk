using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Startwerk;
public partial class MainWindow
{
    readonly NoticeBook notices=new(Environment.GetCommandLineArgs().Any(a=>a is "--preview" or "--usb-selftest" or "--dialogs" or "--iso-page-test")
        ?null:Path.Combine(Updates.StateDirectory,"notifications.json"));
    void RefreshBadge()=>NoticeNav.Content="Meldungen"+(notices.Unread>0?"  ·  "+notices.Unread:"");
    internal void Notify(string category,string text)
    {
        notices.Add(category,text);
        RefreshBadge();
    }
    void OpenNotices(object sender,RoutedEventArgs args)
    {
        var (dialog,body)=FeatureDialog("Benachrichtigungen");
        dialog.Width=700;
        var controls=new WrapPanel();
        var mark=new Button{Content="Alle als gelesen markieren"};
        var clear=new Button{Content="Liste leeren"};
        controls.Children.Add(mark);controls.Children.Add(clear);body.Children.Add(controls);
        var rows=new StackPanel();
        body.Children.Add(new ScrollViewer{MaxHeight=410,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=rows,Margin=new(0,14,0,0)});
        void Render(){
            rows.Children.Clear();RefreshBadge();
            if(notices.StorageError)rows.Children.Add(new TextBlock{Text="Lokaler Verlauf konnte nicht geladen oder gespeichert werden."});
            if(notices.Items.Count==0)rows.Children.Add(new TextBlock{Text="Keine Meldungen. Hier erscheinen Downloads, Updates, Prüfergebnisse und USB-Aufträge."});
            foreach(var item in notices.Items){
                var row=new StackPanel();
                row.Children.Add(new TextBlock{Text=$"{(item.Read?"":"●  ")}{item.Category}   ·   {item.Time.LocalDateTime:dd.MM.yyyy HH:mm}",FontWeight=FontWeights.SemiBold,Foreground=(Brush)Resources[item.Read?"Muted":"Accent"]});
                row.Children.Add(new TextBlock{Text=item.Message,Margin=new(0,5,0,0)});
                rows.Children.Add(new Border{Style=(Style)Resources["Panel"],Margin=new(0,0,4,8),Child=row});
            }
            mark.IsEnabled=notices.Unread>0;clear.IsEnabled=notices.Items.Count>0;
        }
        mark.Click+=(_,_)=>{notices.ReadAll();Render();};
        clear.Click+=(_,_)=>{if(DialogDesign.Show(dialog,"Alle lokalen Meldungen löschen?","Meldungen",MessageBoxButton.YesNo)==MessageBoxResult.Yes){notices.Clear();Render();}};
        Render();dialog.ShowDialog();
    }

    void OpenLibrary(object sender,RoutedEventArgs args)
    {
        if(busy)return;
        var (dialog,body)=FeatureDialog("ISO-Bibliothek");
        dialog.Width=810;
        var paths=LibraryPaths(true).Where(f=>f.EndsWith(".iso",StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        body.Children.Add(new TextBlock{Text="Desktop und Downloads · Versionen aus Dateinamen und ISO-Kennungen. Die Analyse prüft ISO-Kennungen, vergleicht gleich große Dateien per SHA-256 und fragt für unterstützte Linux-Ausgaben den Anbieter ab. Keine Datei wird gelöscht."});
        var list=new ListBox{Height=260,Margin=new(0,14,0,10),Background=Background,Foreground=Foreground};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        body.Children.Add(list);
        var info=new TextBlock{Margin=new(0,0,0,12)};
        body.Children.Add(info);
        var tools=new WrapPanel();
        Button Add(string text){var b=new Button{Content=text,Margin=new(0,4,8,0)};tools.Children.Add(b);return b;}
        var add=Add("Ordner hinzufügen");var scan=Add("Analysieren");var use=Add("Abbild verwenden");var stop=Add("Abbrechen");
        DialogDesign.Primary(scan);body.Children.Add(tools);
        CancellationTokenSource? active=null;
        string? chosen=null;
        void Enable(){
            add.IsEnabled=active==null;use.IsEnabled=active==null&&list.SelectedItem!=null;scan.IsEnabled=active==null&&paths.Count>0;stop.IsEnabled=active!=null;
        }
        void Populate(IEnumerable<LibraryEntry> items){
            list.Items.Clear();
            foreach(var entry in items){
                string line=Path.GetFileName(entry.Path)+"\n"+(entry.Provider+" "+entry.Version+"   "+entry.Details).Trim();
                list.Items.Add(new ListBoxItem{Content=new TextBlock{Text=line,TextWrapping=TextWrapping.Wrap},Tag=entry.Path,ToolTip=entry.Path});
            }
            info.Text=$"{list.Items.Count} ISO-Dateien · Maus über einen Eintrag halten, um den Pfad zu sehen.";
            Enable();
        }
        void Local()=>Populate(paths.Select(p=>{var (provider,version)=SmartLibrary.Identify(p);return new LibraryEntry(p,provider,version,"Lokal");}));
        list.SelectionChanged+=(_,_)=>Enable();
        add.Click+=(_,_)=>{
            var choose=new OpenFolderDialog{Title="ISO-Ordner auswählen"};
            if(choose.ShowDialog(dialog)!=true)return;
            try{paths.UnionWith(Directory.EnumerateFiles(choose.FolderName,"*.iso"));Local();}
            catch(Exception e){info.Text=e.Message;}
        };
        use.Click+=(_,_)=>{chosen=(string)((ListBoxItem)list.SelectedItem).Tag;dialog.DialogResult=true;};
        scan.Click+=async(_,_)=>{
            using var cancel=new CancellationTokenSource();active=cancel;Enable();
            try{
                var results=await Task.Run(()=>SmartLibrary.Scan(paths,(id,t)=>IsoDownloads.LatestLinux(id,t),
                    msg=>Dispatcher.Invoke(()=>info.Text=msg),cancel.Token));
                Populate(results);
                var news=results.Where(x=>x.Details.Contains("Neu verfügbar")).ToList();
                info.Text=$"{results.Count} Dateien · {news.Count} neuere Ausgaben · {results.Count(x=>x.Details.Contains("Duplikatgruppe"))} Dateien in Duplikatgruppen";
                Notify("Bibliothek",info.Text);
                foreach(var n in news.DistinctBy(x=>x.Provider))Notify("ISO-Update",n.Provider+" "+n.Version+" · "+n.Details);
            }catch(OperationCanceledException){info.Text="Analyse abgebrochen.";}
            catch(Exception e){info.Text=e.Message;Notify("Fehler","ISO-Analyse fehlgeschlagen.");}
            finally{active=null;Enable();}
        };
        stop.Click+=(_,_)=>active?.Cancel();
        dialog.Closing+=(_,e)=>{if(active!=null){e.Cancel=true;active.Cancel();}};
        Local();
        if(dialog.ShowDialog()==true&&chosen!=null)_=SelectImage(chosen);
    }

    void OpenDiagnostics(object sender,RoutedEventArgs args)
    {
        if(busy)return;
        var (dialog,body)=FeatureDialog("USB-Diagnose");
        dialog.Width=720;
        var target=new ComboBox{DisplayMemberPath="Label",ItemsSource=Targets.ItemsSource,SelectedItem=Targets.SelectedItem};
        body.Children.Add(target);
        var explain=new TextBlock{Margin=new(0,12,0,12),Text="Gesundheitscheck · Windows-Status und 16 verteilte Lesestichproben ohne Schreibzugriff. Kein Ersatz für einen vollständigen Kapazitätstest.\n\nBenchmark · Eine neue 64-MiB-Datei auf dem geeigneten Volume mit dem meisten freien Platz wird geschrieben, zurückgelesen, verglichen und automatisch entfernt. Bestehende Dateien bleiben erhalten."};
        body.Children.Add(explain);
        var bar=new WrapPanel();
        Button Add(string text){var b=new Button{Content=text};bar.Children.Add(b);return b;}
        var refresh=Add("Aktualisieren");var read=Add("Gesundheitscheck");var bench=Add("Benchmark");var stop=Add("Abbrechen");
        DialogDesign.Primary(read);body.Children.Add(bar);
        var status=new TextBlock{Margin=new(0,14,0,10)};
        body.Children.Add(status);
        var plot=new Canvas{Width=600,Height=138,ClipToBounds=true,Background=(Brush)Resources["Card"]};
        body.Children.Add(new Viewbox{Child=plot,Stretch=Stretch.Uniform,MaxHeight=160});
        body.Children.Add(new TextBlock{Text="Blau · Schreiben      Grün · Lesen      Höhe der Balken relativ zum höchsten Messwert",Margin=new(0,6,0,8),Foreground=(Brush)Resources["Muted"]});
        var result=new TextBlock();body.Children.Add(result);
        var samples=new List<UsbRate>();
        CancellationTokenSource? active=null;
        void Controls(){
            refresh.IsEnabled=target.IsEnabled=active==null;
            bench.IsEnabled=read.IsEnabled=active==null&&target.SelectedItem is Target;
            stop.IsEnabled=active!=null;
        }
        void Reset(){
            samples.Clear();plot.Children.Clear();result.Text="";
            status.Text=target.Items.Count==0?"Kein geeigneter USB-Stick erkannt.":target.SelectedItem==null?"Bitte ein USB-Ziel auswählen.":"Bereit";
            Controls();
        }
        void Draw(UsbRate rate){
            samples.Add(rate);
            if(rate.Percent!=100&&samples.Count%4!=0)return;
            var max=samples.Max(x=>x.Speed);
            plot.Children.Clear();
            double width=600d/Math.Max(samples.Count,16);
            for(int i=0;i<samples.Count;i++){
                double height=132*samples[i].Speed/max;
                var column=new System.Windows.Shapes.Rectangle{Width=width-1,Height=height,Fill=samples[i].Reading?Brushes.MediumSeaGreen:Brushes.DodgerBlue,ToolTip=$"{samples[i].Speed:F1} MiB/s"};
                Canvas.SetLeft(column,i*width);Canvas.SetBottom(column,0);plot.Children.Add(column);
            }
            status.Text=$"{(rate.Reading?"Lesen":"Schreiben")} · {rate.Percent} % · {rate.Speed:F1} MiB/s · Spitze {max:F1} MiB/s";
        }
        async Task Run(bool writing){
            if(active!=null||target.SelectedItem is not Target device)return;
            if(writing&&DialogDesign.Show(dialog,device.Label+"\n\n64 MiB Testdaten kurzzeitig auf diesem Gerät speichern? Bitte den Stick während der Messung angeschlossen lassen.","USB-Benchmark",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            Reset();using var cts=new CancellationTokenSource();active=cts;Controls();status.Text="USB-Ziel wird geprüft …";
            try{
                result.Text=await Task.Run(()=>UsbDiagnostics.Run(device,writing,x=>Dispatcher.Invoke(()=>Draw(x)),cts.Token));
                status.Text="Abgeschlossen · "+device.Label;
                Notify(writing?"USB-Benchmark":"Gesundheitscheck",result.Text);
            }catch(OperationCanceledException){status.Text="Messung abgebrochen";}
            catch(Exception e){status.Text="Messung fehlgeschlagen";result.Text=ErrorHelp.Describe(e);Notify("Fehler","USB-Diagnose fehlgeschlagen. Anschluss und Ziel prüfen.");}
            finally{active=null;Controls();}
        }
        refresh.Click+=async(_,_)=>{refresh.IsEnabled=false;target.ItemsSource=null;await Refresh();target.ItemsSource=Targets.ItemsSource;Reset();};
        target.SelectionChanged+=(_,_)=>Reset();
        read.Click+=async(_,_)=>await Run(false);bench.Click+=async(_,_)=>await Run(true);
        stop.Click+=(_,_)=>active?.Cancel();
        dialog.Closing+=(_,e)=>{if(active!=null){e.Cancel=true;active.Cancel();}};
        Reset();dialog.ShowDialog();
    }
}
