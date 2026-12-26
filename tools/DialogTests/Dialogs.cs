using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using System.IO;

namespace Startwerk;
public partial class MainWindow
{
    static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject
    {
        if(root is T match)yield return match;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var item in Children<T>(VisualTreeHelper.GetChild(root,i)))yield return item;
    }
    public void TestDialogs(string output)
    {
        new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
        var report=new List<string>();
        void Require(bool good,string label){if(!good)throw new Exception(label);}
        var device=new Target("test","Teststick · 32 GB",42,"test",32000000000);
        Targets.ItemsSource=new[]{device};Targets.SelectedIndex=0;
        var image=new UsbImage("Demo.iso",4096,true,true,true,false,"GPT");
        lastStickPass=StickPass.Record(device,UsbPlan.Create(image,"UEFI"),new string('A',64),null,null,null,true,true);
        foreach(bool day in new[]{false,true}){
            ApplyTheme(day);
            void Inspect(string name, Action open)
            {
                string key=(day?"Hell-":"Dunkel-")+name;
                bool done=false;
                Exception? error=null;
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(240)};
                timer.Tick+=(_,_)=>{
                    timer.Stop();
                    var w=Application.Current.Windows.Cast<Window>().FirstOrDefault(d=>d.IsVisible&&d!=this);
                    if(w==null)return;
                    try{
                        w.UpdateLayout();
                        Require(w.Template==w.Resources["DialogFrame"],"Frame "+key);
                        Require(name=="Standalone"||w.Foreground==Resources["Ink"],"Theme "+key);
                        Require(w.ActualWidth>300&&w.ActualHeight>=150,"Size "+key);
                        var buttons=Children<Button>(w).ToArray();
                        var inputs=Children<TextBox>(w).ToArray();
                        if(name=="Bibliothek"){
                            Require(!buttons.Single(b=>Equals(b.Content,"Abbild verwenden")).IsEnabled,"No action without selection");
                        }
                        if(name=="Loeschen"){
                            var action=buttons.Single(b=>Equals(b.Content,"Löschen und schreiben"));
                            var input=inputs.Single();
                            Require(!action.IsEnabled&&!action.IsDefault,"Unsafe delete default");
                            input.Text="LÖSCHEN 41";Require(!action.IsEnabled,"Wrong disk accepted");
                            input.Text="LÖSCHEN 42";Require(action.IsEnabled,"Valid confirmation rejected");
                            input.Text="";Require(!action.IsEnabled,"Delete not locked again");
                        }
                        if(name=="Pruefsumme"){
                            var calculate=buttons.Single(b=>Equals(b.Content,"SHA-256 berechnen"));
                            var input=inputs.Single();
                            input.Text=new string('x',64);Require(!calculate.IsEnabled,"Bad digest accepted");
                            input.Text=new string('F',64);Require(calculate.IsEnabled,"Valid digest rejected");input.Text="";
                        }
                        if(name=="Stickpass"){
                            var selector=Children<ComboBox>(w).Single();
                            Require(Children<TextBlock>(selector).Any(t=>t.Text==lastStickPass.HistoryLabel),"Stickpass label missing");
                            Require(selector.ActualHeight<85,"Stickpass overflow");
                        }
                        if(name=="Frage")Require(buttons.Single(b=>b.IsDefault).Content.ToString()=="Abbrechen","Unsafe default");
                        if(name=="Update")Require(!buttons.Single(b=>Equals(b.Content,"Update installieren")).IsEnabled,"Unsafe install default");
                        if(name=="ChatGPT")Require(!buttons.Single(b=>Equals(b.Content,"Bericht mit ChatGPT auswerten")).IsEnabled,"Offline send");
                        if(name=="Multi-Boot")Require(!buttons.Single(b=>Equals(b.Content,"Multi-Boot-Abbild speichern …")).IsEnabled,"Empty multiboot");
                        if(name=="Klein"){
                            w.Height=w.MinHeight;w.Width=w.MinWidth;w.UpdateLayout();
                            var scroll=(ScrollViewer)w.Content;
                            Require(scroll.ScrollableHeight>0,"Small window must scroll");
                            scroll.ScrollToEnd();w.UpdateLayout();
                            Require(scroll.VerticalOffset>0,"Scroll to bottom");
                            scroll.ScrollToTop();w.UpdateLayout();
                        }
                        if(name=="Starttest"){
                            var profiles=Children<ComboBox>(w).Last();
                            Require(profiles.Items.Count==4,"Boot options");
                            profiles.SelectedIndex=2;w.UpdateLayout();
                            Require(Children<TextBlock>(profiles).Any(t=>t.Text=="UEFI mit Secure Boot"),"Boot profile selection");
                        }
                        if(name=="ChatGPT"){
                            var tabs=Children<TabControl>(w).Single();
                            tabs.SelectedIndex=1;w.UpdateLayout();
                            Require(tabs.SelectedContent is TextBox {IsReadOnly:true},"Read-only report");
                            tabs.SelectedIndex=0;w.UpdateLayout();
                        }
                        if(name=="Update"){
                            var oldState=w.WindowState;
                            SystemCommands.MaximizeWindowCommand.Execute(null,w);
                            Require(w.WindowState==WindowState.Maximized,"Maximize");
                            SystemCommands.RestoreWindowCommand.Execute(null,w);
                            Require(w.WindowState==oldState,"Restore");
                            w.UpdateLayout();
                        }
                        var bitmap=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
                        bitmap.Render(w);
                        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
                        using(var file=File.Create(Path.Combine(output,key+".png")))png.Save(file);
                        if(name=="Diagnose"){
                            var chart=Children<Canvas>(w).Single(x=>x.Children.Count==128);
                            Require(chart.Children.Count==128,"Graph samples");
                            var selector=Children<ComboBox>(w).Single();
                            selector.SelectedIndex=-1;
                            Require(!buttons.Single(b=>Equals(b.Content,"Benchmark")).IsEnabled,"No benchmark without device");
                            Require(!buttons.Single(b=>Equals(b.Content,"Gesundheitscheck")).IsEnabled,"No read without device");
                            selector.SelectedIndex=0;
                            Require(buttons.Single(b=>Equals(b.Content,"Benchmark")).IsEnabled,"Enable selected benchmark");
                        }
                        if(name=="Meldungen"){
                            buttons.Single(b=>Equals(b.Content,"Alle als gelesen markieren")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Require(notices.Unread==0,"Mark notifications read");
                        }
                        done=true;
                        if(name=="Frage"||name=="Loeschen"||name=="Pruefsumme"){
                            var keyEvent=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent};
                            w.RaiseEvent(keyEvent);
                            Require(!w.IsVisible,"Escape "+key);
                        }else{
                            SystemCommands.CloseWindowCommand.Execute(null,w);
                            Require(!w.IsVisible,"Close "+key);
                        }
                    }catch(Exception ex){error=ex;}
                    finally{if(w.IsVisible)w.Close();}
                };
                timer.Start();try{open();}finally{timer.Stop();}
                if(error!=null)throw new Exception(key,error);
                Require(done,"Missing window "+key);
                report.Add("PASS "+key);
                File.WriteAllLines(Path.Combine(output,"Dialoge.txt"),report);
            }
            Notify("USB","Testmeldung · Stick geprüft");
            Inspect("Meldungen",()=>OpenNotices(this,new()));
            Inspect("Diagnose",()=>OpenDiagnostics(this,new()));
            Inspect("Bibliothek",()=>OpenLibrary(this,new()));
            Require(!WatchScript().Contains("#CATALOG")&&WatchScript().Contains("linuxmint.com"),"Watch catalog");
            File.WriteAllText(Path.Combine(output,"WatcherTest.ps1"),WatchScript());
            Inspect("Setup",Setup);
            Inspect("Werkzeuge",()=>Workshop(this,new()));
            Inspect("Express",Express);
            Inspect("Rescue",Rescue);
            Inspect("Klon",()=>Transfer("USB klonen"));
            Inspect("Backup",()=>Transfer("USB sichern"));
            Inspect("Restore",()=>Transfer("Sicherung wiederherstellen"));
            Inspect("Ampel",()=>ConfirmUsb(device,"Test","Prüfen",new Signal("Gelb","UEFI · Erfolg nicht bestätigt")));
            Inspect("Update",()=>new UpdateWindow(this).ShowDialog());
            Inspect("Windows",()=>new IsoDownloadWindow(this,true).ShowDialog());
            Inspect("Linux",()=>new IsoDownloadWindow(this,false).ShowDialog());
            Inspect("Klein",()=>new IsoDownloadWindow(this,true).ShowDialog());
            Inspect("Webseiten",()=>new WebsiteWindow(this).ShowDialog());
            Inspect("ChatGPT",()=>OpenAssistant(this,new()));
            Inspect("Stickpass",()=>OpenStickPass(this,new()));
            Inspect("Multi-Boot",()=>CreateMulti(this,new()));
            Inspect("Starttest",()=>VirtualTest(this,new()));
            Inspect("Loeschen",()=>Require(!ConfirmUsb(device,"Teststick · 32 GB · Datenträger 42\nAlle Partitionen und Dateien werden gelöscht.","Löschen und schreiben"),"Cancelled delete"));
            Inspect("Pruefsumme",()=>Require(AskChecksum()==null,"Cancelled checksum"));
            Inspect("Frage",()=>Require(DialogDesign.Show(this,"War das erwartete Startmenü sichtbar?","Beobachtung",MessageBoxButton.YesNoCancel)==MessageBoxResult.Cancel,"Cancelled prompt"));
            Inspect("Fehler",()=>DialogDesign.Show(this,"Bitte einen USB-Stick auswählen.","USB-Auftrag",MessageBoxButton.OK,MessageBoxImage.Warning));
            if(!day)Inspect("Standalone",()=>Require(DialogDesign.Show("Gesicherte Version wiederherstellen?","Wiederherstellung",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.No,"No fallback"));
        }
    }
}
