using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Startwerk;
public partial class MainWindow
{
    static string SettingFile(string name)=>Path.Combine(Updates.StateDirectory,name);
    void ShowSetup(object sender,RoutedEventArgs e){if(!busy)Setup();}
    void FirstSetup()
    {
        if(!File.Exists(SettingFile("setup-v1")))Setup();
        else if(File.ReadAllText(SettingFile("setup-v1")).Contains("express"))Express();
        string report=SettingFile("watch.txt");
        if(File.Exists(report)&&new FileInfo(report).Length<100000)
        {
            var lines=File.ReadAllLines(report);
            if(lines.Length>0)Notify("Wächter",lines[0]+" · "+(lines.Any(x=>x.Contains("fehlgeschlagen")||x.Contains("Geaendert")||x.Contains("nicht bestaetigt"))?"Hinweise in der Einrichtung":"Bericht verfügbar"));
        }
    }
    void Setup()
    {
        var (d,b)=FeatureDialog("Startwerk einrichten");
        var settings=Updates.LoadSettings();
        var marker=SettingFile("setup-v1");
        string flags=File.Exists(marker)?File.ReadAllText(marker):"";
        CheckBox Option(string label,bool value)
        {
            var c=new CheckBox{Content=label,IsChecked=value,Margin=new(0,6,0,6)};
            b.Children.Add(c);return c;
        }
        Hint(b,"1   Oberfläche und Start");
        var day=Option("Helles Design",light);
        var quick=Option("Beim Öffnen mit Express beginnen",flags.Contains("express"));
        Hint(b,"2   Programmupdates");
        var check=Option("Nach Updates suchen",settings.AutoCheck);
        var install=Option("Geprüfte Updates automatisch installieren",settings.AutoInstall);
        install.Checked+=(_,_)=>check.IsChecked=true;
        check.Unchecked+=(_,_)=>install.IsChecked=false;
        Hint(b,"3   Hintergrundprüfung");
        var watch=Option("Startwerk Wächter alle sechs Stunden ausführen",flags.Contains("watch"));
        Hint(b,"Optionaler Windows-Auftrag für den angemeldeten Benutzer. Prüft Anbieter, Versionen, öffentliche GitHub-Sicherheitshinweise und ältere Teildownloads. Ergebnisse bleiben lokal. Keine automatische Löschung.");
        var report=SettingFile("watch.txt");
        if(File.Exists(report)&&new FileInfo(report).Length<100000)
            b.Children.Add(new Expander{Header="Letzter Wächterbericht",Content=new TextBlock{Text=File.ReadAllText(report),TextWrapping=TextWrapping.Wrap}});
        var save=ActionRow(b,"Einstellungen übernehmen",()=>{},true);
        save.Click+=async(_,_)=>{
            b.IsEnabled=false;
            bool saving=true;
            System.ComponentModel.CancelEventHandler block=(_,args)=>args.Cancel=saving;
            d.Closing+=block;
            try
            {
                Directory.CreateDirectory(Updates.StateDirectory);
                bool enabled=watch.IsChecked==true;
                if(enabled||flags.Contains("watch"))await Task.Run(()=>ConfigureWatch(enabled));
                settings.AutoCheck=check.IsChecked==true;settings.AutoInstall=settings.AutoCheck&&install.IsChecked==true;
                Updates.SaveSettings(settings);
                if(day.IsChecked!=light)ToggleTheme(this,new());
                Updates.RejectRedirected(marker);
                File.WriteAllText(marker,(enabled?"watch ":"")+(quick.IsChecked==true?"express":""));
                saving=false;d.DialogResult=true;
            }
            catch(Exception ex){DialogDesign.Show(d,ex.Message);}
            finally{d.Closing-=block;b.IsEnabled=true;}
        };
        ActionRow(b,"Später",()=>d.Close());
        d.ShowDialog();
    }
    internal static string WatchScript()
    {
        using var s=new StreamReader(typeof(MainWindow).Assembly.GetManifestResourceStream("Startwerk.Watcher")!);
        var pages=LinuxCatalog.Items.Select(x=>x.Page).Concat(LinuxCatalog.Alternatives.Select(x=>x.Page)).Distinct();
        return s.ReadToEnd().Replace("#CATALOG",string.Join("\r\n",pages.Select(x=>"'"+x.Replace("'","''")+"'")));
    }
    static void ConfigureWatch(bool enable)
    {
        string path=SettingFile("Startwerk-Waechter.ps1");
        Updates.RejectRedirected(path);
        string init="""
            $id=[Security.Principal.WindowsIdentity]::GetCurrent()
            $name='Startwerk-Waechter-'+$id.User.Value
            """;
        if(!enable)
        {
            Backend.RunPs(init+"\nif(Get-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue){Unregister-ScheduledTask -TaskName $name -Confirm:$false}");
            File.Delete(path);return;
        }
        File.WriteAllText(path,WatchScript(),System.Text.Encoding.UTF8);
        Backend.RunPs(init+"\n"+"""
            $file=Join-Path $env:LOCALAPPDATA 'Startwerk\Startwerk-Waechter.ps1'
            $options='-NoProfile -NonInteractive -WindowStyle Hidden '
            if(!(Get-ExecutionPolicy -List | Where-Object ExecutionPolicy -ne 'Undefined')){
                $options+='-ExecutionPolicy RemoteSigned '
            }elseif((Get-ExecutionPolicy) -in 'Restricted','AllSigned'){
                throw 'Die PowerShell-Richtlinie erlaubt den lokalen Waechter nicht.'
            }
            $action=New-ScheduledTaskAction -Execute "$PSHOME\powershell.exe" -Argument ($options+'-File "'+$file+'"')
            $trigger=New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Hours 6)
            $principal=New-ScheduledTaskPrincipal -UserId $id.Name -LogonType Interactive -RunLevel Limited
            $settings=New-ScheduledTaskSettingsSet -StartWhenAvailable -ExecutionTimeLimit (New-TimeSpan -Minutes 20) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
            Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null
            """);
    }
}
