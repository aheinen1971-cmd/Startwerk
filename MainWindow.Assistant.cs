using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Startwerk;
public partial class MainWindow
{
    readonly CancellationTokenSource assistantStop=new();
    readonly Queue<string> recentDiagnostics=new();
    string AssistantContext()=>ChatGptAssistant.WebsiteContext(WebsiteSafety.Load(WebsiteMonitor.ReportPath))
        +"\n\nLetzter Stickpass:\n"+(lastStickPass?.Report()??"Kein Stickpass in dieser Sitzung.")
        +"\n\nLetzte Programmhinweise:\n"+string.Join("\n",recentDiagnostics);
    void OpenAssistant(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        var service=new ChatGptAssistant();
        var dialog=new Window{Owner=this,Title="Startwerk · ChatGPT-Assistent",Width=900,Height=760,MinWidth=680,MinHeight=560,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var panel=new DockPanel{Margin=new Thickness(20)};var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);panel.Children.Add(top);
        top.Children.Add(new TextBlock{Text="ChatGPT-Assistent",FontWeight=FontWeights.SemiBold,FontSize=26,Margin=new Thickness(0,0,0,8)});
        top.Children.Add(new TextBlock{Text="Nutzt dein ChatGPT-Abo und gegebenenfalls von dir freigegebenes Guthaben. Die Diagnose wird online an OpenAI gesendet, wenn du „Bericht auswerten“ startest.",TextWrapping=TextWrapping.Wrap});
        var controls=new WrapPanel{Margin=new Thickness(0,12,0,8)};top.Children.Add(controls);
        Button Button(string name){var b=new Button{Content=name,Padding=new Thickness(10),Margin=new Thickness(0,0,8,6)};controls.Children.Add(b);return b;}
        var connect=Button("Mit ChatGPT anmelden");var again=Button("Erneut anmelden");var signout=Button("Abmelden");var usage=Button("Nutzung verwalten");var cancel=Button("Abbrechen");cancel.IsEnabled=false;
        top.Children.Add(new TextBlock{Text="ChatGPT-Konto"});
        var accounts=new ComboBox{Margin=new Thickness(0,0,0,8),MinHeight=30};top.Children.Add(accounts);
        top.Children.Add(new TextBlock{Text="Modell aus deinem Abo"});
        var models=new ComboBox{Margin=new Thickness(0,0,0,8),MinHeight=30};top.Children.Add(models);
        var plan=new TextBlock{Text="Noch nicht angemeldet.",Margin=new Thickness(0,0,0,8),TextWrapping=TextWrapping.Wrap};top.Children.Add(plan);
        var question=new TextBox{Text="Erkläre den aktuellen Zustand und passende nächste Schritte.",MaxLength=1500,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};top.Children.Add(question);
        var analyse=new Button{Content="Bericht mit ChatGPT auswerten",Padding=new Thickness(10),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,0,8)};top.Children.Add(analyse);
        var status=new TextBlock{Text="Melde dich an und erlaube die Nutzung deines ChatGPT-Abos.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)};top.Children.Add(status);
        string context=AssistantContext();
        var tabs=new TabControl();var answer=new TextBox{IsReadOnly=true,Text="Hier erscheint die ChatGPT-Einschätzung.",TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(12)};
        tabs.Items.Add(new TabItem{Header="Antwort",Content=answer});
        tabs.Items.Add(new TabItem{Header="Bericht vor dem Senden ansehen",Content=new TextBox{IsReadOnly=true,Text=context,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(12)}});
        panel.Children.Add(tabs);dialog.Content=panel;DialogDesign.Apply(dialog,620);DialogDesign.Primary(analyse);
        CancellationTokenSource? active=null;bool changing=false;
        ChatGptAccount? Selected()=>accounts.SelectedItem as ChatGptAccount;
        void Enabled()
        {
            bool idle=active is null;connect.IsEnabled=accounts.IsEnabled=models.IsEnabled=question.IsEnabled=idle;
            again.IsEnabled=idle&&Selected() is not null;signout.IsEnabled=idle&&Selected()?.Connected==true;
            analyse.IsEnabled=idle&&Selected()?.Connected==true&&models.SelectedItem is ChatGptModel;cancel.IsEnabled=!idle;
        }
        void Accounts()
        {
            changing=true;
            try{var saved=service.State();accounts.ItemsSource=saved.Accounts;accounts.SelectedItem=saved.Accounts.FirstOrDefault(a=>a.Key==saved.Active);}
            finally{changing=false;}
        }
        async Task Catalog(CancellationToken token)
        {
            models.ItemsSource=null;var account=Selected();
            plan.Text=account?.Connected==true?"Verwendet dein ChatGPT-Abo · "+account.Label:"Noch nicht angemeldet oder Abo-Nutzung nicht freigegeben.";
            if(account?.Connected==true)
            {
                models.ItemsSource=await service.Models(account.Key,token);models.SelectedIndex=models.Items.Count>0?0:-1;
                status.Text=models.Items.Count>0?"Bereit. Unter „Bericht vor dem Senden ansehen“ kannst du die übermittelten Daten prüfen.":"Für dieses Konto wurde kein verfügbares Modell gemeldet.";
            }
        }
        async Task Run(Func<CancellationToken,Task> action,int minutes=3)
        {
            if(active is not null)return;
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(assistantStop.Token);stop.CancelAfter(TimeSpan.FromMinutes(minutes));active=stop;Enabled();
            try{await action(stop.Token);}
            catch(OperationCanceledException){status.Text="Vorgang abgebrochen oder Zeitlimit erreicht.";}
            catch(Exception ex){status.Text=ex is System.Net.Http.HttpRequestException?"Die Verbindung zu ChatGPT ist unterbrochen. Bitte später erneut versuchen.":ex.Message;}
            finally{active=null;Enabled();}
        }
        async Task Login(string? key,CancellationToken token)
        {
            status.Text="Bitte die Anmeldung und Abo-Freigabe im Browser abschließen …";
            ChatGptAccount account;
            try{account=await service.SignIn(key,token);}finally{Accounts();}
            dialog.Activate();
            if(!account.WelcomeShown)
            {
                DialogDesign.Show(dialog,"Du verwendest dein ChatGPT-Abo. Unterstützte Anfragen zählen gegen dessen Nutzungsgrenzen und gegebenenfalls gegen von dir freigegebenes Guthaben. Unter „Nutzung verwalten“ kannst du die Nutzung und Freigabe prüfen.","Du verwendest dein ChatGPT-Abo",MessageBoxButton.OK,MessageBoxImage.Information);
                await service.Welcome(account.Key,token);
            }
            await Catalog(token);
        }
        connect.Click+=async(_,_)=>await Run(token=>Login(null,token),10);
        again.Click+=async(_,_)=>{string? key=Selected()?.Key;if(key is not null)await Run(token=>Login(key,token),10);};
        signout.Click+=async(_,_)=>{string? key=Selected()?.Key;if(key is not null)await Run(async token=>
        {
            bool revoked=await service.SignOut(key,token);Accounts();models.ItemsSource=null;plan.Text="Abgemeldet.";
            status.Text=revoked?"Von ChatGPT abgemeldet.":"Lokal abgemeldet. Die Bestätigung von OpenAI fehlt. Bitte die Verbindung zusätzlich in den ChatGPT-Einstellungen trennen.";
        });};
        usage.Click+=(_,_)=>Process.Start(new ProcessStartInfo("https://chatgpt.com/settings/usage"){UseShellExecute=true});
        cancel.Click+=(_,_)=>active?.Cancel();
        accounts.SelectionChanged+=async(_,_)=>{if(!changing&&active is null&&Selected() is ChatGptAccount account)await Run(async token=>{await service.Select(account.Key,token);await Catalog(token);});};
        models.SelectionChanged+=(_,_)=>Enabled();
        analyse.Click+=async(_,_)=>
        {
            if(Selected() is not ChatGptAccount account||models.SelectedItem is not ChatGptModel model)return;
            await Run(async token=>{status.Text="ChatGPT wertet den angezeigten Bericht online aus …";answer.Text=await service.Diagnose(account.Key,model,context,question.Text,token);tabs.SelectedIndex=0;status.Text="ChatGPT-Einschätzung erstellt.";});
        };
        dialog.Closing+=(_,args)=>{if(active is not null){args.Cancel=true;active.Cancel();}};
        dialog.Loaded+=async(_,_)=>await Run(async token=>{Accounts();await Catalog(token);});
        Enabled();dialog.ShowDialog();
    }
}
