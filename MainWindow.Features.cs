using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Startwerk;

public partial class MainWindow
{
    async void CheckPc(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        SetBusy(true);
        try
        {
            Status.Text="Startmodus und Hardware werden gelesen …";
            var pc=await Task.Run(PcProfile.Read);
            string report=pc.Report();
            bool canApply=WindowsMode.IsChecked==true&&pc.Preset!=null&&
                (selectedImage==null||(pc.Preset==0?selectedImage.Efi:selectedImage.Bios));
            if(canApply)
            {
                if(DialogDesign.Show(this,report+"\n\nStartmodus für die Windows-Erstellung übernehmen?","Dieser PC",MessageBoxButton.YesNo,MessageBoxImage.Information,MessageBoxResult.No)==MessageBoxResult.Yes)
                {
                    PcPreset.SelectedIndex=pc.Preset!.Value;
                    BootChoice.SelectedIndex=pc.Preset.Value;
                    AddLog("Startmodus für diesen PC übernommen: "+pc.Firmware);
                }
            }
            else DialogDesign.Show(this,report+"\n\nAutomatische Übernahme nur im passenden Windows-Modus verfügbar.","Dieser PC");
            Status.Text="PC-Prüfung abgeschlossen";
        }
        catch(Exception ex){Status.Text="PC-Prüfung fehlgeschlagen";AddLog(ex.Message);}
        finally{SetBusy(false);}
    }

    (Window Dialog,StackPanel Body) FeatureDialog(string title)
    {
        var body=new StackPanel{Margin=new Thickness(24)};
        var dialog=new Window{Owner=this,Title="Startwerk · "+title,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=620,SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height*.9,
            Background=Background,Foreground=Foreground,Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        DialogDesign.Apply(dialog);
        body.Children.Add(new TextBlock{Text=title,FontSize=24,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,14)});
        return(dialog,body);
    }

    async Task FeatureTask(string title,Func<CancellationToken,Task> run)
    {
        SetBusy(true);
        using var stop=new CancellationTokenSource();
        capacityCancellation=stop;
        CancelCapacityButton.Content="Abbrechen";
        CancelCapacityButton.Visibility=Visibility.Visible;
        CancelCapacityButton.IsEnabled=true;
        Status.Text=title+" läuft …";TaskTitle.Text=title;SyncAction();
        try{await run(stop.Token);Status.Text=title+" abgeschlossen";}
        catch(OperationCanceledException ex){Status.Text=(stop.IsCancellationRequested||ex.CancellationToken.IsCancellationRequested)?"Abgebrochen":"Zeitüberschreitung beim Laden";}
        catch(Exception ex)
        {
            Status.Text=title+" fehlgeschlagen";
            AddLog(ErrorHelp.Describe(ex));
            DialogDesign.Show(this,ErrorHelp.Describe(ex),title,MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        finally
        {
            capacityCancellation=null;CancelCapacityButton.Visibility=Visibility.Collapsed;
            CancelCapacityButton.Content="Test abbrechen";CancelCapacityButton.IsEnabled=true;SetBusy(false);TaskTitle.Text=Status.Text;Notify("Werkzeuge",Status.Text);
        }
    }

    async void CreateMulti(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        var (dialog,body)=FeatureDialog("Multi-Boot erstellen");
        var profile=new ComboBox{ItemsSource=new[]{"UEFI · Windows + Linux Mint (Secure Boot)","BIOS + UEFI · Ventoy für mehrere ISOs"},SelectedIndex=0,Margin=new Thickness(0,0,0,12)};
        body.Children.Add(profile);
        var description=new TextBlock();
        body.Children.Add(description);
        var list=new ListBox{Height=154,Margin=new Thickness(0,12,0,12),Background=(System.Windows.Media.Brush)Resources["Card"],Foreground=Foreground,BorderBrush=(System.Windows.Media.Brush)Resources["Edge"]};
        body.Children.Add(list);
        var buttons=new WrapPanel();
        var add=new Button{Content="ISOs hinzufügen …"};
        var remove=new Button{Content="Entfernen"};
        buttons.Children.Add(add);buttons.Children.Add(remove);body.Children.Add(buttons);
        var details=new TextBlock{Margin=new Thickness(0,14,0,12)};
        body.Children.Add(details);
        body.Children.Add(new TextBlock{Text="Nur vertrauenswürdige Original-ISOs verwenden. Das Abbild wird zuerst auf dem PC gespeichert. Ein USB-Stick mit 512-Byte-Logiksektoren wird erst nach gesonderter Bestätigung beschrieben.",Margin=new Thickness(0,0,0,16)});
        var save=new Button{Content="Multi-Boot-Abbild speichern …",Background=StartButton.Background,Foreground=System.Windows.Media.Brushes.White};
        body.Children.Add(save);
        string[] Paths()=>list.Items.Cast<string>().ToArray();
        void RefreshList()
        {
            save.IsEnabled=false;
            bool native=profile.SelectedIndex==0;
            description.Text=native?"Eine Windows-x64-ISO und eine Linux-Mint-x64-Live-ISO wählen. Die Original-Startdateien werden für UEFI übernommen. Secure Boot prüft sie beim Start. Große Windows-Abbilder benötigen zusätzlichen temporären Speicher. In der VM zuerst Mint im Kompatibilitätsmodus starten.":"2 bis 64 ISOs kombinieren. Startwerk lädt Ventoy "+MultiBoot.Version+" von GitHub und prüft das Paket. Secure Boot kann dieses Menü blockieren.";
            try
            {
                if(native&&list.Items.Count!=2)throw new IOException("Bitte genau zwei ISOs auswählen.");
                long bytes=MultiBoot.Size(Paths());
                details.Text=native?$"Quellen {bytes/1073741824d:F2} GiB inkl. Reserve · FAT32 · Endgröße nach Aufteilung":$"{list.Items.Count} ISOs · Abbild {bytes/1073741824d:F2} GiB · exFAT · BIOS + UEFI";
                save.IsEnabled=true;
            }
            catch(Exception ex){details.Text=ex.Message;}
        }
        profile.SelectionChanged+=(_,_)=>RefreshList();
        add.Click+=(_,_)=>{
            var open=new OpenFileDialog{Multiselect=true,Filter="ISO-Dateien|*.iso"};
            if(open.ShowDialog(dialog)!=true)return;
            foreach(string path in open.FileNames)if(!list.Items.Contains(path))list.Items.Add(path);
            RefreshList();
        };
        remove.Click+=(_,_)=>{if(list.SelectedIndex>=0)list.Items.RemoveAt(list.SelectedIndex);RefreshList();};
        string? destination=null;
        save.Click+=(_,_)=>{
            var chooser=new SaveFileDialog{FileName=profile.SelectedIndex==0?"Startwerk-UEFI.img":"Startwerk-MultiBoot.img",Filter="USB-Abbild|*.img",OverwritePrompt=false};
            if(chooser.ShowDialog(dialog)!=true)return;
            if(File.Exists(chooser.FileName)){details.Text="Bitte einen neuen Dateinamen wählen.";return;}
            destination=chooser.FileName;dialog.DialogResult=true;
        };
        RefreshList();
        if(dialog.ShowDialog()!=true||destination==null)return;
        string[] paths=Paths();
        await BuildMedia(paths,destination,profile.SelectedIndex==0);
    }
    async Task BuildMedia(string[] paths,string destination,bool native)
    {
        bool complete=false;
        await FeatureTask("Multi-Boot",async token=>{
            if(native)
            {
                await Task.Run(()=>NativeUefi.Create(paths,destination,AddLog,token),token);
                complete=true;
                return;
            }
            AddLog("Ventoy wird geladen und geprüft …");
            var package=await MultiBoot.Package(token);
            await Task.Run(()=>MultiBoot.Create(paths,destination,package,AddLog,token),token);
            complete=true;
        });
        if(complete)
        {
            await SelectImage(destination);
            AddLog("Multi-Boot-Abbild gespeichert. Nutze „Virtueller Starttest“ oder wähle das USB-Ziel.");
        }
    }

    async void VirtualTest(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        var target=Targets.SelectedItem as Target;
        var path=preparedImage?.Path??selectedImage?.Path;
        bool image=selectedImage is {Windows:false,Hybrid:true}&&File.Exists(path);
        if(!image&&target==null){DialogDesign.Show(this,"Wähle einen USB-Stick oder ein partitioniertes IMG- bzw. Linux-Abbild aus.","Virtueller Starttest");return;}
        var (dialog,body)=FeatureDialog("Virtueller Starttest");
        var sources=new ComboBox{Margin=new Thickness(0,0,0,10)};
        if(image)sources.Items.Add("Abbild · "+Path.GetFileName(selectedImage!.Path));
        if(target!=null)sources.Items.Add("Stick · "+target.Label);
        sources.SelectedIndex=sources.Items.Count-1;
        var profiles=new ComboBox{ItemsSource=new[]{"BIOS / Legacy","UEFI","UEFI mit Secure Boot","BIOS für Linux · alternative Zeitsteuerung"},SelectedIndex=1};
        body.Children.Add(sources);body.Children.Add(profiles);
        var hint=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Foreground,Margin=new Thickness(0,8,0,0)};
        void ProfileHelp()=>hint.Text=profiles.SelectedIndex switch
        {
            0=>"Bei einem Linux-Fehler mit IO-APIC den alternativen BIOS-Modus wählen.",
            1=>"UEFI ohne Secure Boot in der Testumgebung. Dein PC bleibt unverändert.",
            2=>"Für Windows + Mint das UEFI-Abbild wählen. Secure Boot kann Ventoy blockieren.",
            _=>"Für Linux bei Problemen mit dem virtuellen Timer. Die Uhr deines PCs bleibt unverändert."
        };
        profiles.SelectionChanged+=(_,_)=>ProfileHelp();ProfileHelp();body.Children.Add(hint);
        body.Children.Add(new TextBlock{Text="QEMU startet einen virtuellen x64-PC mit 4 GiB RAM ohne Netzwerk. Das Abbild wird schreibgeschützt geöffnet. Von einem USB-Stick wird zuvor eine temporäre Kopie in voller Stickgröße erstellt. Schließe das Testfenster nach dem Startmenü oder Setup.",Margin=new Thickness(0,14,0,12)});
        body.Children.Add(new TextBlock{Text="Fehlende Komponenten werden bei Bedarf heruntergeladen. QEMU benötigt gegebenenfalls eine Installation. Nur vertrauenswürdige Medien testen.",Margin=new Thickness(0,0,0,12)});
        var choose=new CheckBox{Content="Vorhandene QEMU-Anwendung auswählen",Foreground=Foreground,Margin=new Thickness(0,0,0,14)};
        body.Children.Add(choose);
        var start=new Button{Content="Starttest ausführen",Background=StartButton.Background,Foreground=System.Windows.Media.Brushes.White};
        body.Children.Add(start);start.Click+=(_,_)=>dialog.DialogResult=true;
        if(dialog.ShowDialog()!=true)return;
        var mode=(ProbeMode)profiles.SelectedIndex;
        bool fromFile=image&&sources.SelectedIndex==0;
        string? existing=null;
        if(choose.IsChecked==true)
        {
            var file=new OpenFileDialog{Title="Vertrauenswürdige QEMU-Installation wählen",Filter="QEMU x64|qemu-system-x86_64.exe;qemu-system-x86_64w.exe"};
            if(file.ShowDialog(this)!=true)return;
            existing=file.FileName;
        }
        await FeatureTask("Starttest",async token=>{
            var tools=await ProbeSetup.Ensure(AddLog,token,existing);
            if(fromFile)await BootProbe.RunImage(path!,tools.Qemu,tools.Firmware,mode,token);
            else await BootProbe.Run(target!,tools.Qemu,tools.Firmware,AddLog,token,mode);
            token.ThrowIfCancellationRequested();
            var answer=DialogDesign.Show(this,"War das erwartete Startmenü oder Setup sichtbar?","Beobachtung",MessageBoxButton.YesNoCancel);
            AddLog($"{sources.SelectedItem} · {profiles.SelectedItem} · "+(answer==MessageBoxResult.Yes?"Start beobachtet":answer==MessageBoxResult.No?"Start nicht beobachtet":"Ergebnis offen"));
        });
    }
}
