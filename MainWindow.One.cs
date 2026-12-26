using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Startwerk;
public partial class MainWindow
{
    static Button ActionRow(StackPanel body,string text,Action click,bool primary=false)
    {
        var b=new Button{Content=text,HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new(0,4,0,4)};
        if(primary)DialogDesign.Primary(b);
        b.Click+=(_,_)=>click();
        body.Children.Add(b);return b;
    }
    static void Hint(StackPanel body,string text)=>body.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new(0,8,0,8)});
    ComboBox Drives(StackPanel body,string name)
    {
        Hint(body,name);
        var c=new ComboBox{ItemsSource=Targets.Items.Cast<Target>().ToArray(),DisplayMemberPath="Label"};
        body.Children.Add(c);
        if(c.Items.Count==0)Hint(body,"Stick einstecken und die USB-Liste aktualisieren.");
        return c;
    }
    void Workshop(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        var (d,b)=FeatureDialog("USB-Werkzeuge");
        ActionRow(b,"Express · In drei Schritten zum Stick",()=>{d.Close();Express();},true);
        ActionRow(b,"Startwerk Rescue",()=>{d.Close();Rescue();});
        foreach(string title in new[]{"USB klonen","USB sichern","Sicherung wiederherstellen"})
            ActionRow(b,title,()=>{d.Close();Transfer(title);});
        ActionRow(b,"Einrichtung und Wächter",()=>{d.Close();Setup();});
        d.ShowDialog();
    }
    async void Express()
    {
        var (d,b)=FeatureDialog("Express-Modus");
        string path=ImagePath.Text;
        Hint(b,"1   ISO oder Abbild wählen");
        Button? pick=null;
        pick=ActionRow(b,File.Exists(path)?Path.GetFileName(path):"Datei auswählen",()=>{
            var open=new OpenFileDialog{Filter="Abbilder|*.iso;*.img;*.img.xz"};
            if(open.ShowDialog(d)==true){path=open.FileName;pick!.Content=Path.GetFileName(path);}
        });
        var disk=Drives(b,"2   USB-Ziel wählen");
        Hint(b,"3   Boot-Ampel und Löschbestätigung prüfen. Die Datenprüfung bleibt eingeschaltet.");
        ActionRow(b,"Zur Prüfung",()=>{
            if(File.Exists(path)&&disk.SelectedItem!=null)d.DialogResult=true;
            else DialogDesign.Show(d,"Bitte Datei und USB-Ziel auswählen.");
        },true);
        if(d.ShowDialog()!=true)return;
        if(path!=ImagePath.Text||selectedImage==null)await SelectImage(path);
        if(selectedImage==null||ImagePath.Text!=path){DialogDesign.Show(this,ImageInfo.Text);return;}
        if(selectedImage.Windows)BootChoice.SelectedIndex=selectedImage.Efi&&selectedImage.Bios?2:selectedImage.Efi?0:1;
        Targets.SelectedItem=disk.SelectedItem;Verify.IsChecked=true;
        Start(this,new());
    }
    async void Rescue()
    {
        var (d,b)=FeatureDialog("Startwerk Rescue");
        Hint(b,"Ordne jeder gewünschten Aufgabe ein eigenes startfähiges Rettungs-ISO zu. Die Werkzeuge müssen im jeweiligen ISO enthalten sein. Ein ISO wird direkt vorbereitet, mehrere über Ventoy. Kompatibilität vor dem Einsatz im virtuellen Starttest prüfen.");
        var files=new Dictionary<string,string>();
        foreach(string role in new[]{"Windows-Starthilfe","Datensicherung","Speicherdiagnose","Laufwerkstest","Partitionierung","Virensuche"})
        {
            Button? row=null;
            row=ActionRow(b,role+"   +",()=>{
                if(files.Remove(role)){row!.Content=role+"   +";return;}
                var open=new OpenFileDialog{Filter="Rettungs-ISO|*.iso"};
                if(open.ShowDialog(d)==true){files[role]=open.FileName;row!.Content=role+"  ·  "+Path.GetFileName(open.FileName)+"  ×";}
            });
        }
        ActionRow(b,"Rettungsmedium vorbereiten",()=>{if(files.Count>0)d.DialogResult=true;else DialogDesign.Show(d,"Bitte ein ISO auswählen.");},true);
        if(d.ShowDialog()!=true)return;
        var paths=files.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(paths.Length==1){await SelectImage(paths[0]);if(selectedImage==null)DialogDesign.Show(this,ImageInfo.Text);return;}
        var save=new SaveFileDialog{Filter="Abbild|*.img",FileName="Startwerk-Rescue.img"};
        if(save.ShowDialog(this)!=true)return;
        if(File.Exists(save.FileName)){DialogDesign.Show(this,"Bitte einen freien Dateinamen wählen.");return;}
        await BuildMedia(paths,save.FileName,false);
    }
    async void Transfer(string title)
    {
        bool restore=title=="Sicherung wiederherstellen",backup=title=="USB sichern";
        var (d,b)=FeatureDialog(title);
        Hint(b,"Vollständige Kopie inklusive freier Bereiche und gelöschter Daten. Sicherungen sind nicht verschlüsselt. Auf dem Systemlaufwerk wird Platz für eine vollständige Zwischenkopie benötigt.");
        var from=restore?null:Drives(b,"Quelle · wird gelesen");
        var to=backup?null:Drives(b,"Ziel · gleiche Byte- und Sektorgröße erforderlich");
        ActionRow(b,backup?"Speicherort wählen":restore?"Sicherung öffnen":"Kopie vorbereiten",()=>{
            if(from?.SelectedIndex<0||to?.SelectedIndex<0){DialogDesign.Show(d,"Bitte USB-Auswahl vervollständigen.");return;}
            d.DialogResult=true;
        },true);
        if(d.ShowDialog()!=true)return;
        var source=from?.SelectedItem as Target;
        var target=to?.SelectedItem as Target;
        string? archive=null;
        if(backup||restore)
        {
            FileDialog file=backup?new SaveFileDialog{FileName="Startwerk-USB.swb"}:new OpenFileDialog();
            file.Filter="Startwerk-Sicherung|*.swb";
            if(file.ShowDialog(this)!=true)return;
            archive=file.FileName;
        }
        Navigate(UsbNav);
        await FeatureTask(title,async token=>{
            if(source!=null&&target!=null)MediaCopy.Pair(source,target);
            var device=source??target!;
            int sector=await Task.Run(()=>UsbDiagnostics.Snapshot(device,false).Sector);
            if(source!=null&&target!=null&&await Task.Run(()=>UsbDiagnostics.Snapshot(target,false).Sector)!=sector)
                throw new IOException("Sektorgrößen unterscheiden sich.");
            string root=Path.GetPathRoot(Environment.SystemDirectory)!;
            if(archive!=null)
            {
                Updates.RejectRedirected(archive);
                if(backup&&(File.Exists(archive)||!archive.StartsWith(root,StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("Einen neuen Dateinamen auf dem Systemlaufwerk wählen.");
            }
            string temp=Path.Combine(Updates.StateDirectory,Guid.NewGuid()+".img");
            if(!temp.StartsWith(root,StringComparison.OrdinalIgnoreCase)||new DriveInfo(root).AvailableFreeSpace<device.Size+(256L<<20))
                throw new IOException("Für die Zwischenkopie fehlt Platz auf dem Systemlaufwerk.");
            if(backup&&new DriveInfo(root).AvailableFreeSpace<2*device.Size+(512L<<20))
                throw new IOException("Für Zwischenkopie und Archiv wird vorsorglich die doppelte Stickgröße plus 512 MiB benötigt.");
            Directory.CreateDirectory(Updates.StateDirectory);Updates.RejectRedirected(temp);
            using(File.Open(temp,FileMode.CreateNew,FileAccess.Write)){}
            try
            {
                string hash;
                if(source!=null)hash=await Backend.CopyUsbForProbe(source,temp,AddLog,token);
                else hash=await Task.Run(()=>{using var f=File.OpenWrite(temp);return MediaCopy.Unpack(archive!,f,device.Size,sector,token);},token);
                if(backup)
                {
                    await Task.Run(()=>MediaCopy.Pack(temp,archive!,sector,hash,token),token);
                    AddLog("Sicherung geprüft · "+archive);return;
                }
                token.ThrowIfCancellationRequested();
                if(!ConfirmUsb(target!,$"Quelle · {source?.Label??archive}\nZiel · {target!.Label}\nSeriennummer · {target.Serial}\n{device.Size:N0} Bytes · alle Partitionen werden ersetzt.\nDie Kopie wird zurückgelesen. Ein Abbruch beim Schreiben hinterlässt ein unvollständiges Ziel.",title))
                    throw new OperationCanceledException(new CancellationToken(true));
                InvalidateStickPass(target);
                await Backend.WriteUsb(temp,target,false,true,AddLog,sourceOrigin:archive,progress:UpdateWriteProgress,token:token,exactHash:hash,exactSector:sector);
            }
            finally{File.Delete(temp);}
        });
        string outcome=Status.Text;await Refresh();Status.Text=outcome;
    }
}
