using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Startwerk;
public partial class MainWindow : Window
{
    bool busy;
    bool selectingSource;
    bool choosingPreset;
    UsbImage? selectedImage;
    CompressedImage? preparedImage;
    string SelectedBoot => (BootChoice.SelectedItem as ComboBoxItem)?.Tag as string ?? "UEFI";
    public bool InstallingUpdate {get;private set;}
    PreparedUpdate? pendingUpdate;
    bool checkingUpdates;
    bool cleaningUpdates;
    DateTime nextUpdateCleanup;
    readonly System.Windows.Threading.DispatcherTimer updateTimer=new(){Interval=TimeSpan.FromSeconds(30)};
    readonly System.Windows.Threading.DispatcherTimer websiteTimer=new(){Interval=TimeSpan.FromMinutes(1)};
    bool checkingWebsites;
    void OpenWebsites(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        new WebsiteWindow(this).ShowDialog();
        if(WebsiteSafety.Load(WebsiteMonitor.ReportPath) is {} report)ShowHealth(report);
    }
    async Task CheckWebsites()
    {
        if(checkingWebsites||busy||InstallingUpdate)return;checkingWebsites=true;
        try
        {
            var previous=WebsiteSafety.Load(WebsiteMonitor.ReportPath);
            if(previous!=null){WebsiteButton.Content=previous.ButtonText;WebsiteButton.ToolTip=previous.Summary;ShowHealth(previous);}
            if(!WebsiteMonitor.IsDue())return;
            var report=await WebsiteMonitor.Refresh();
            WebsiteButton.Content=report.ButtonText;WebsiteButton.ToolTip=report.Summary;ShowHealth(report);
            if(report.Failures>0)Notify("Webseiten",report.Summary);
            AddLog($"Webseitenprüfung abgeschlossen. {report.Summary}. Nächste Prüfung {WebsiteSafety.NextCheck(report).ToLocalTime():HH:mm}.");
            if(report.Results.Any(r=>r.State is "Blocked" or "Unavailable"))await CheckUpdatesOnStartup(true);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){AddLog("Webseitenprüfung: "+ex.Message);}
        finally{checkingWebsites=false;}
    }
    void OpenUpdates(object sender,RoutedEventArgs e){if(!busy)new UpdateWindow(this).ShowDialog();}
    internal void Restore(string request)
    {
        if(busy||InstallingUpdate||checkingUpdates)throw new IOException("Bitte zuerst laufende Aufgaben und Updateprüfungen beenden.");
        Updates.LaunchInstaller(request);
        InstallingUpdate=true;updateTimer.Stop();Application.Current.Shutdown();
    }
    bool UpdateIdle => !busy && !InstallingUpdate && OwnedWindows.Count==0 && string.IsNullOrWhiteSpace(ImagePath.Text);
    bool CanAutoInstall()
    {
        var settings=Updates.LoadSettings();return UpdateIdle&&settings.AutoInstall&&pendingUpdate!=null&&string.Equals(settings.Repository,pendingUpdate.Update.Payload.Repository,StringComparison.OrdinalIgnoreCase);
    }
    public void InstallPreparedUpdate(PreparedUpdate prepared)
    {
        if(InstallingUpdate)return;
        if(busy||OwnedWindows.Cast<Window>().Any(w=>w is not UpdateWindow))throw new IOException("Bitte zuerst andere Aufgaben und Downloadfenster beenden.");
        Updates.BeginInstall(prepared);InstallingUpdate=true;updateTimer.Stop();Application.Current.Shutdown();
    }
    async Task CleanupUpdates()
    {
        if(cleaningUpdates||busy||InstallingUpdate||DateTime.UtcNow<nextUpdateCleanup)return;
        cleaningUpdates=true;
        try
        {
            var result=await Task.Run(Updates.CleanupCache);nextUpdateCleanup=DateTime.UtcNow+(result.Busy?TimeSpan.FromMinutes(5):TimeSpan.FromHours(6));
            if(result.Changed)AddLog($"Update-Aufräumen: {result.RemovedDownloads} Downloadordner entfernt, {result.TrimmedInstallations} Installationen bereinigt, {result.RemovedBackups} abgelaufene Sicherungen entfernt.");
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){nextUpdateCleanup=DateTime.UtcNow.AddMinutes(5);AddLog("Update-Aufräumen wird später erneut versucht: "+ex.Message);}
        finally{cleaningUpdates=false;}
    }
    async Task CheckUpdatesOnStartup(bool force=false)
    {
        var settings=Updates.LoadSettings();
        if(checkingUpdates||!settings.AutoCheck||!force&&DateTime.UtcNow-settings.LastCheckUtc<TimeSpan.FromHours(12))return;
        checkingUpdates=true;
        try
        {
            var available=await Updates.Check(settings.Repository);settings.LastCheckUtc=DateTime.UtcNow;Updates.SaveSettings(settings);
            if(available==null)return;
            Notify("Update","Version "+available.Payload.Version+" verfügbar.");PrefsNav.Content="Einstellungen •";UpdateButton.Content="Update "+available.Payload.Version;AddLog("Update "+available.Payload.Version+" verfügbar.");
            var latestSettings=Updates.LoadSettings();
            if(latestSettings.AutoInstall&&string.Equals(latestSettings.Repository,available.Payload.Repository,StringComparison.OrdinalIgnoreCase))
            {
                var prepared=await Updates.Download(available,AddLog);
                pendingUpdate?.Dispose();pendingUpdate=prepared;
                updateTimer.Start();if(CanAutoInstall())InstallPreparedUpdate(pendingUpdate);
            }
        }
        catch(Exception ex){AddLog("Update-Kanal: "+ex.Message);}
        finally{checkingUpdates=false;}
    }
    async void GetIso(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        var window=new IsoDownloadWindow(this,WindowsMode.IsChecked==true);
        if(window.ShowDialog()==true&&window.Result is {} result)
        {
            Notify("Download","ISO von "+result.Provider+" gespeichert.");
            await SelectImage(result.Path,result);
            AddLog(result.PublisherHashVerified?"Original-ISO heruntergeladen und mit der Anbieter-Prüfsumme bestätigt.":"Original-ISO von Microsoft geladen; keine Anbieter-Vergleichsprüfsumme angegeben.");
        }
    }
    public MainWindow()
    {
        InitializeComponent();Title="Startwerk · Version "+Updates.VersionText;
        AppVersion.Text="Version "+Updates.VersionText;SetupDashboard();
        ConfigureMode();UpdateBootInfo();
        updateTimer.Tick+=(_,_)=>{try{if(pendingUpdate!=null&&CanAutoInstall())InstallPreparedUpdate(pendingUpdate);}catch(Exception ex){updateTimer.Stop();AddLog("Update: "+ex.Message);}};
        websiteTimer.Tick+=async(_,_)=>{await CleanupUpdates();await CheckWebsites();};
        Loaded+=async(_,_)=>{
            await Refresh();
            if(Environment.GetCommandLineArgs().Contains("--preview")||Environment.GetCommandLineArgs().Contains("--iso-page-test")){
                if(WebsiteSafety.Load(WebsiteMonitor.ReportPath) is {} report)ShowHealth(report);
                return;
            }
            try
            {
                if(!Environment.GetCommandLineArgs().Contains("--dialogs"))FirstSetup();
                var notice=await Task.Run(()=>Updates.Notice(Updates.Cache,Environment.ProcessPath!,Updates.LoadSettings().Repository));
                if(notice!=null){Notify("Update",notice);AddLog(notice);AppVersion.Text=notice;AppVersion.TextWrapping=TextWrapping.Wrap;}
            }
            catch(Exception ex){AddLog("Update-Verlauf: "+ex.Message);}
            await CleanupUpdates();websiteTimer.Start();_=CheckWebsites();await CheckUpdatesOnStartup();
        };
        Closed+=(_,_)=>{updateTimer.Stop();websiteTimer.Stop();pendingUpdate?.Dispose();WebsiteMonitor.Cancel();assistantStop.Cancel();ReleasePreparedImage();};
    }
    void AddLog(string text)=>Dispatcher.Invoke(()=>
    {
        recentDiagnostics.Enqueue(text.Length>500?text[..500]:text);
        while(recentDiagnostics.Count>30)recentDiagnostics.Dequeue();
        Log.AppendText($"{DateTime.Now:HH:mm:ss}  {text}{Environment.NewLine}");Log.ScrollToEnd();
    });
    async void ModeChanged(object sender,RoutedEventArgs e)
    {
        if(!IsLoaded||selectingSource)return;
        ReleasePreparedImage();
        ConfigureMode();selectedImage=null;Windows11Compatibility.IsChecked=false;ImagePath.Clear();ImageInfo.Text="Noch keine Quelle ausgewählt.";UpdateBootInfo();await Refresh();
    }
    void ConfigureMode()
    {
        bool win=WindowsMode.IsChecked==true;
        Heading.Text=win?"Windows-USB erstellen":"Linux / IMG auf USB schreiben";
        ModeHint.Text=win?"Windows-ISO auswählen oder herunterladen und das Boot-Verfahren passend zum PC wählen.":"Hybrid-ISO oder bootfähiges IMG auf USB schreiben. IMG.XZ wird vor dem Schreiben entpackt.";
        Notice.Text="Alle Partitionen und Dateien des USB-Ziels werden gelöscht. Vor dem Start Modell, Größe und Datenträgernummer prüfen.";
        Verify.Visibility=Visibility.Visible;GetIsoButton.Visibility=Visibility.Visible;
        GetIsoButton.Content=win?"Windows-ISO von Microsoft holen …":"Aktuelle Linux-ISO holen …";
        TargetHint.Text="Nur USB-Datenträger; System-, Start- und schreibgeschützte Laufwerke sind gesperrt.";
        BootOptions.Visibility=win?Visibility.Visible:Visibility.Collapsed;BootInfo.Visibility=Visibility.Visible;
        CompatibilityOptions.Visibility=win?Visibility.Visible:Visibility.Collapsed;
    }
    void CompatibilityChanged(object sender,RoutedEventArgs e){if(IsLoaded)UpdateBootInfo();}
    void BootChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!IsLoaded)return;
        if(!choosingPreset&&!selectingSource){PcPreset.SelectedIndex=3;PresetHint.Text="";}
        UpdateBootInfo();
    }
    void PcPresetChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!IsLoaded||PcPreset.SelectedIndex==3)return;
        choosingPreset=true;
        try
        {
            BootChoice.SelectedIndex=PcPreset.SelectedIndex;
            PresetHint.Text=PcPreset.SelectedIndex switch
            {
                0=>"Empfehlung für PCs mit UEFI. Das Abbild muss UEFI-Startdateien enthalten.",
                1=>"Empfehlung für PCs mit BIOS / Legacy. Fehlende CPU-Funktionen und Treiber werden dadurch nicht ergänzt.",
                _=>"Für beide Startverfahren muss das Abbild UEFI- und BIOS-Startdateien enthalten."
            };
            UpdateBootInfo();
        }
        finally{choosingPreset=false;}
    }
    void UpdateBootInfo()
    {
        Windows11Compatibility.IsEnabled=selectedImage is {Windows:true,Windows11:true,Architecture:"amd64" or "arm64"};
        if(!Windows11Compatibility.IsEnabled&&Windows11Compatibility.IsChecked==true)Windows11Compatibility.IsChecked=false;
        try{BootInfo.Text=selectedImage is null?"Das Abbild wird nach der Auswahl schreibgeschützt untersucht. Vor dem Schreiben erscheint eine Zusammenfassung.":UsbPlan.Create(selectedImage,selectedImage.Windows?SelectedBoot:"Image",Windows11Compatibility.IsChecked==true).Description;}
        catch(Exception ex){BootInfo.Text=ex.Message;}
    }
    public async Task SelectImage(string path, IsoDownloadResult? download = null)
    {
        if(busy)return;
        ReleasePreparedImage();
        selectedDownload=null;
        selectedManualHash=null;
        SetBusy(true);selectedImage=null;Windows11Compatibility.IsChecked=false;Windows11Compatibility.IsEnabled=false;ImagePath.Clear();ImageInfo.Text="Abbild wird schreibgeschützt untersucht …";
        try
        {
            path=Path.GetFullPath(path);
            if(path.EndsWith(".img.xz",StringComparison.OrdinalIgnoreCase))
            {
                ImageInfo.Text="IMG.XZ wird entpackt und geprüft …";
                preparedImage=await Task.Run(()=>CompressedImage.Expand(path));
            }
            var image=(await UsbImages.Inspect(preparedImage?.Path??path)) with { Path=path };
            if(!image.Windows&&!image.Hybrid)throw new IOException(image.Description);
            selectingSource=true;
            try{if(image.Windows)WindowsMode.IsChecked=true;else RawMode.IsChecked=true;ConfigureMode();BootChoice.SelectedIndex=PcPreset.SelectedIndex<3?PcPreset.SelectedIndex:image.Efi?0:1;}
            finally{selectingSource=false;}
            selectedImage=image;ImagePath.Text=image.Path;ImageInfo.Text=$"{image.Bytes/1073741824.0:F2} GiB"+(preparedImage is null?"":" entpackt")+$" · {image.Description}"+(image.Windows11?$" · Windows 11 ({image.Architecture})":"");
            if(download!=null)MarkVerified(path,download.PublisherHashVerified);
            selectedDownload=download;Navigate(UsbNav);
            Targets.SelectedIndex=-1;UpdateBootInfo();AddLog("Abbild erkannt: "+image.Description);
        }
        catch(Exception ex){ReleasePreparedImage();ImageInfo.Text="Abbild nicht ausgewählt: "+ex.Message;AddLog(ex.Message);}
        finally{SetBusy(false);Progress.IsIndeterminate=false;Status.Text="Bitte Ziel auswählen";UpdateBootInfo();}
    }
    void ReleasePreparedImage()
    {
        preparedImage?.Dispose();
        preparedImage=null;
    }
    async void Browse(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Filter="Abbilder (*.iso;*.img;*.img.xz)|*.iso;*.img;*.img.xz",CheckFileExists=true};
        if(dialog.ShowDialog()==true)await SelectImage(dialog.FileName);
    }
    async void RefreshClick(object sender,RoutedEventArgs e)=>await Refresh();
    async Task Refresh()
    {
        if(busy)return;
        Settings.IsEnabled=false;Navigation.IsEnabled=false;StartButton.IsEnabled=false;
        try{Targets.ItemsSource=null;var targets=await Task.Run(Backend.ListUsb);Targets.ItemsSource=targets;Status.Text=targets.Count==0?"Kein geeigneter USB-Stick gefunden":"Bitte Ziel auswählen";}
        catch(Exception ex){AddLog(ErrorHelp.Describe(ex));Status.Text="USB-Erkennung fehlgeschlagen";}
        finally{Settings.IsEnabled=!busy;Navigation.IsEnabled=!busy;StartButton.IsEnabled=!busy;ShowSelection();}
    }
    void SetBusy(bool value)
    {
        busy=value;Settings.IsEnabled=!value;Navigation.IsEnabled=!value;StartButton.IsEnabled=!value;FeaturePanel.IsEnabled=!value;
        DashboardBusy(value);Progress.IsIndeterminate=value;if(value){Progress.Value=0;Status.Text="Vorgang läuft …";}
    }
    async void Start(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        bool win=WindowsMode.IsChecked==true,verify=Verify.IsChecked==true;string path=ImagePath.Text;
        string writePath=preparedImage?.Path??path;
        if(!File.Exists(path)){DialogDesign.Show(this,"Bitte zuerst eine gültige ISO- oder IMG-Datei auswählen.");return;}
        if(Targets.SelectedItem is not Target target){DialogDesign.Show(this,"Bitte einen USB-Stick auswählen.");return;}
        UsbPlan plan; Signal signal; string checkedDigest;
        using var preflight=new CancellationTokenSource();
        capacityCancellation=preflight;CancelCapacityButton.Visibility=Visibility.Visible;CancelCapacityButton.IsEnabled=true;CancelCapacityButton.Content="Abbrechen";
        SetBusy(true);
        try
        {
            var image=(await UsbImages.Inspect(writePath)) with { Path=path };
            if(image.Windows!=win)throw new IOException("Der Abbildtyp passt nicht mehr zum gewählten Modus. Bitte die Quelle erneut auswählen.");
            plan=UsbPlan.Create(image,win?SelectedBoot:"Image",Windows11Compatibility.IsChecked==true);
            if(image.Bytes>target.Size)throw new IOException("Boot-Ampel Rot · USB-Ziel zu klein.");
            Status.Text="Boot-Ampel · PC und Prüfsumme prüfen …";
            var reference=selectedManualHash??selectedDownload?.Sha256??"";
            await using var checkStream=File.OpenRead(path);
            checkedDigest=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(checkStream,preflight.Token));
            bool matches=checkedDigest.Equals(reference,StringComparison.OrdinalIgnoreCase);
            if(reference.Length>0&&!matches)throw new IOException("Boot-Ampel Rot · SHA-256 stimmt nicht überein.");
            PcProfile pc;
            try{pc=await Task.Run(PcProfile.Read);}catch{pc=new("Unbekannt","Unbekannt","Unbekannt",0,"","");}
            signal=Signal.Rate(image,target.Size,pc,plan.BootMode,matches&&(selectedManualHash!=null||selectedDownload?.PublisherHashVerified==true));
        }
        catch(OperationCanceledException){Status.Text="Prüfung abgebrochen";return;}
        catch(Exception ex){Status.Text="USB-Auftrag nicht gestartet";DialogDesign.Show(this,ErrorHelp.Describe(ex),"USB-Auftrag nicht gestartet");return;}
        finally{capacityCancellation=null;CancelCapacityButton.Visibility=Visibility.Collapsed;CancelCapacityButton.Content="Test abbrechen";SetBusy(false);Progress.IsIndeterminate=false;}
        if(preflight.IsCancellationRequested){Status.Text="Prüfung abgebrochen";return;}
        if(!ConfirmUsb(target,plan.Summary(target,verify),"Löschen und schreiben",signal))return;
        using var stop=new CancellationTokenSource();
        capacityCancellation=stop;writing=true;SetBusy(true);
        CancelCapacityButton.Content="Abbrechen";CancelCapacityButton.Visibility=Visibility.Visible;CancelCapacityButton.IsEnabled=true;
        ShowSelection();Navigate(HomeNav);
        try
        {
            TaskTitle.Text="Quelle wird geprüft";Status.Text="SHA-256 für den Stickpass wird berechnet …";
            await using var original=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024,true);
            string digest=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(original,stop.Token));
            if(digest!=checkedDigest)throw new IOException("Das Abbild wurde seit der Boot-Prüfung verändert.");
            InvalidateStickPass(target);
            bool? efi=null;
            var evidence=new StickEvidence();
            Status.Text="USB-Stick wird geschrieben …";if(!stop.IsCancellationRequested)TaskTitle.Text="USB-Stick wird erstellt";
            AddLog($"Start: {path} → {target.Label}");
            await Backend.WriteUsb(writePath,target,win,verify,line=>
            {
                const string prefix="STICKPASS_X64_EFI ";
                if(line.StartsWith(prefix,StringComparison.Ordinal)&&bool.TryParse(line[prefix.Length..],out bool present))efi=present;
                else if(line.StartsWith("STICKPASS_FILE ",StringComparison.Ordinal)) evidence.Files.Add(System.Text.Json.JsonSerializer.Deserialize<StickFile>(line[15..])!);
                else if(line.StartsWith("STICKPASS_RAW ",StringComparison.Ordinal)) evidence=System.Text.Json.JsonSerializer.Deserialize<StickEvidence>(line[14..])!;
                else AddLog(line);
            },plan.BootMode,plan.Windows11Compatibility,preparedImage is null?null:path,UpdateWriteProgress,stop.Token);
            lastStickPass=StickPass.Record(target,plan,digest,selectedDownload?.Provider,selectedDownload?.Sha256,selectedDownload?.PublisherHashVerified,verify,efi)
                with { ManualHashMatched=string.Equals(digest,selectedManualHash,StringComparison.OrdinalIgnoreCase) };
            lastStickPass.Evidence=evidence;
            SaveStickPass(lastStickPass);
            Notify("USB",verify?"Stick erstellt und geprüft.":"Stick erstellt, Prüfung abgewählt.");
            StickPassButton.IsEnabled=true;
            Progress.IsIndeterminate=false;Progress.Value=100;SetRing(100);Status.Text=TaskTitle.Text="Abgeschlossen";
            AddLog(verify?"USB-Stick geschrieben und Datenprüfung erfolgreich.":"USB-Stick geschrieben; Datenprüfung abgewählt.");
            AddLog("Stickpass verfügbar. Dort stehen Prüfergebnisse und Möglichkeiten zum Starttest.");
            DialogDesign.Show(this,"Der USB-Stick wurde erfolgreich erstellt. Der Stickpass ist unter Einstellungen verfügbar.","Startwerk");
        }
        catch(OperationCanceledException) when(stop.IsCancellationRequested){Status.Text="Abgebrochen";Notify("USB","Schreibauftrag abgebrochen. Stick möglicherweise unvollständig.");AddLog("Abbruch abgeschlossen. Der Stick kann unvollständig sein.");DialogDesign.Show(this,"Der Vorgang wurde abgebrochen. Der Stick kann unvollständig sein.","Startwerk");}
        catch(Exception ex){Notify("Fehler","USB-Schreibvorgang fehlgeschlagen.");Status.Text="Fehlgeschlagen";AddLog("FEHLER: "+ErrorHelp.Describe(ex));DialogDesign.Show(this,ErrorHelp.Describe(ex)+"\n\nNach einem Schreibfehler kann der USB-Stick unvollständig sein.","USB-Vorgang fehlgeschlagen",MessageBoxButton.OK,MessageBoxImage.Error);}
        finally{
            capacityCancellation=null;CancelCapacityButton.Visibility=Visibility.Collapsed;
            CancelCapacityButton.Content="Test abbrechen";CancelCapacityButton.IsEnabled=true;
            SetBusy(false);writing=false;
        }
    }

    bool ConfirmUsb(Target target, string summary, string action,Signal? signal=null)
    {
        var dialog = new Window { Owner = this, Title = "USB-Auftrag prüfen und Ziel löschen", Width = 650, SizeToContent=SizeToContent.Height, MaxHeight=700, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var panel = new StackPanel { Margin = new Thickness(24) };
        DialogDesign.Apply(dialog);
        panel.Children.Add(new TextBlock{Text="Daten auf dem Ziel werden gelöscht",FontSize=23,FontWeight=FontWeights.SemiBold,Margin=new(0,0,0,14)});
        if(signal!=null)panel.Children.Add(new TextBlock{Text="●  Boot-Ampel "+signal.Color+" · "+signal.Text,TextWrapping=TextWrapping.Wrap,Margin=new(0,0,0,12),Foreground=signal.Color=="Grün"?(light?System.Windows.Media.Brushes.DarkGreen:System.Windows.Media.Brushes.LightGreen):(light?System.Windows.Media.Brushes.SaddleBrown:System.Windows.Media.Brushes.Gold)});
        panel.Children.Add(new TextBlock { Text = summary+$"\n\nZum Bestätigen eingeben: LÖSCHEN {target.Number}", TextWrapping = TextWrapping.Wrap });
        var input = new TextBox { Margin = new Thickness(0, 16, 0, 16) }; panel.Children.Add(input);
        var button = new Button { Content = action, IsEnabled = false, Background=System.Windows.Media.Brushes.Firebrick,Foreground=System.Windows.Media.Brushes.White };
        input.TextChanged += (_, _) => button.IsEnabled = input.Text == $"LÖSCHEN {target.Number}";
        button.Click += (_, _) => dialog.DialogResult = true;
        var actions=new WrapPanel();
        actions.Children.Add(new Button{Content="Abbrechen",IsCancel=true});
        actions.Children.Add(button);panel.Children.Add(actions);
        dialog.Loaded+=(_,_)=>input.Focus();
        dialog.Content = new ScrollViewer {Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}; return dialog.ShowDialog() == true;
    }
    void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (capacityCancellation is not null)
        {
            e.Cancel = true;
            RequestCapacityCancellation();
            return;
        }
        if (busy&&!InstallingUpdate) { e.Cancel = true; DialogDesign.Show(this, "Bitte warte, bis der Vorgang beendet ist.", "Vorgang läuft"); }
    }
}
