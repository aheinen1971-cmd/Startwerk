using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Startwerk;

public partial class MainWindow
{
    readonly CancellationTokenSource assistantStop=new();
    readonly Queue<string> recentDiagnostics=new();
    string? lastAiFingerprint,lastAiAnswer;
    bool aiRunning;

    string AssistantContext()=>LocalAssistant.WebsiteContext(WebsiteSafety.Load(WebsiteMonitor.ReportPath))
        +"\n\nLetzter Stickpass:\n"+(lastStickPass?.Report()??"Kein Stickpass in dieser Sitzung.")
        +"\n\nLetzte Programmhinweise:\n"+string.Join("\n",recentDiagnostics);

    async Task DiagnoseWebsites(WebsiteReport report)
    {
        if(busy||aiRunning||!LocalAssistantSettings.Load().AutoDiagnose||report.Results.All(row=>row.State=="Verified"))return;
        string fingerprint=LocalAssistant.Fingerprint(report);
        if(fingerprint==lastAiFingerprint)return;
        aiRunning=true;
        try
        {
            if(!await LocalAssistant.IsReady(assistantStop.Token))return;
            lastAiAnswer=await LocalAssistant.Diagnose(LocalAssistant.WebsiteContext(report),
                "Erkläre die Webseitenprobleme und die verfügbaren Alternativen. Welche nächsten Schritte sind sinnvoll?",assistantStop.Token);
            lastAiFingerprint=fingerprint;
            AiButton.Content="KI-Diagnose ansehen";
            AddLog("Die lokale KI hat eine neue Einschätzung erstellt. Über „KI-Diagnose ansehen“ öffnen.");
        }
        catch(OperationCanceledException){}
        catch(Exception ex){AddLog("Lokale KI: "+ex.Message);}
        finally{aiRunning=false;}
    }

    void OpenAssistant(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        var dialog=new Window
        {
            Owner=this,Title="Startwerk · Lokaler KI-Assistent",Width=850,Height=680,
            MinWidth=640,MinHeight=480,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=new SolidColorBrush(Color.FromRgb(16,21,31)),Foreground=Brushes.White
        };
        var panel=new DockPanel{Margin=new Thickness(20)};
        var top=new StackPanel();
        DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        top.Children.Add(new TextBlock{Text="Lokaler KI-Assistent",FontSize=24,Margin=new Thickness(0,0,0,8)});
        var status=new TextBlock{Text="Ollama und qwen3:4b auf deinem PC. Das Modell wird einmalig heruntergeladen.",TextWrapping=TextWrapping.Wrap};
        top.Children.Add(status);
        var controls=new WrapPanel{Margin=new Thickness(0,12,0,12)};
        top.Children.Add(controls);
        Button Button(string name)
        {
            var button=new Button{Content=name,Padding=new Thickness(10),Margin=new Thickness(0,0,8,6)};
            controls.Children.Add(button);return button;
        }
        var install=Button("Ollama einrichten …");
        var start=Button("Lokalen Dienst starten");
        var pull=Button("Modell laden · ca. 2,5 GB");
        var analyse=Button("Diagnose erstellen");
        var cancel=Button("Abbrechen");cancel.IsEnabled=false;
        var settings=LocalAssistantSettings.Load();
        var automatic=new CheckBox{Content="Neue Webseitenprobleme automatisch erklären",IsChecked=settings.AutoDiagnose,Foreground=Brushes.White,Margin=new Thickness(0,0,0,12)};
        top.Children.Add(automatic);
        automatic.Checked+=(_,_)=>SaveAutomatic(true);
        automatic.Unchecked+=(_,_)=>SaveAutomatic(false);
        void SaveAutomatic(bool enabled)
        {
            try{settings.AutoDiagnose=enabled;settings.Save();}
            catch(Exception ex){status.Text=ex.Message;}
        }
        var question=new TextBox{Text="Erkläre den aktuellen Zustand und passende nächste Schritte.",MaxLength=1500,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
        top.Children.Add(question);
        var answer=new TextBox{Text=lastAiAnswer??"Hier erscheint die Einschätzung der lokalen KI.",IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(12)};
        panel.Children.Add(answer);dialog.Content=panel;
        CancellationTokenSource? active=null;
        async Task Run(Func<CancellationToken,Task> action)
        {
            if(active is not null)return;
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(assistantStop.Token);
            active=stop;
            install.IsEnabled=start.IsEnabled=pull.IsEnabled=analyse.IsEnabled=automatic.IsEnabled=false;
            cancel.IsEnabled=true;
            try{await action(stop.Token);}
            catch(OperationCanceledException){status.Text="KI-Vorgang abgebrochen.";}
            catch(Exception ex){status.Text=ex.Message;}
            finally
            {
                active=null;
                install.IsEnabled=start.IsEnabled=pull.IsEnabled=analyse.IsEnabled=automatic.IsEnabled=true;
                cancel.IsEnabled=false;
            }
        }
        cancel.Click+=(_,_)=>active?.Cancel();
        dialog.Closing+=(_,args)=>{if(active is not null){args.Cancel=true;active.Cancel();}};
        install.Click+=(_,_)=>Process.Start(new ProcessStartInfo("https://ollama.com/download/windows"){UseShellExecute=true});
        start.Click+=async(_,_)=>await Run(async token=>
        {
            LocalAssistant.StartService();
            await Task.Delay(1500,token);
            status.Text=await LocalAssistant.IsReady(token)?"Lokales Modell bereit.":"Dienst gestartet. Das Modell kann jetzt geladen werden.";
        });
        pull.Click+=async(_,_)=>await Run(async token=>
        {
            if(MessageBox.Show(dialog,"Das Modell benötigt einmalig etwa 2,5 GB Download. Jetzt laden?","Lokales Modell",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            await LocalAssistant.PullModel(message=>status.Text=message,token);
            status.Text="Lokales Modell bereit.";
        });
        analyse.Click+=async(_,_)=>await Run(async token=>
        {
            status.Text="Die lokale KI wertet die Beobachtungen aus …";
            answer.Text=await LocalAssistant.Diagnose(AssistantContext(),question.Text,token);
            lastAiAnswer=answer.Text;
            status.Text="Lokale KI-Einschätzung erstellt.";
        });
        dialog.ShowDialog();
    }
}
