using System.Windows;
using System.Diagnostics;

namespace Startwerk;
public sealed record WebsiteRow(string Name,string Status,string Checked,string Address,string Message,string State,string Provider="");
public partial class WebsiteWindow:Window
{
    const string Explanation="Fremde Weiterleitungen und Zertifikatsfehler bleiben gesperrt. Die Prüfung bestätigt Domain und HTTPS, nicht sämtliche Inhalte einer Webseite.";
    WebsiteReport? currentReport;
    public WebsiteWindow(Window owner)
    {
        InitializeComponent();Owner=owner;Resources.MergedDictionaries.Add(owner.Resources);
        ShowReport(WebsiteSafety.Load(WebsiteMonitor.ReportPath));Loaded+=async(_,_)=>await Refresh(false);
    }
    void ShowReport(WebsiteReport? report)
    {
        currentReport=report;
        Rows.ItemsSource=report?.Results.Select(r=>new WebsiteRow(r.Name,r.AlternativeAddress is not null?"Alternative erreichbar":r.State switch{"Verified"=>r.Repaired?"Wiederhergestellt":"Adresse geprüft","Restricted"=>"Im Browser prüfen","Blocked"=>"Gesperrt",_=>"Nicht erreichbar"},r.CheckedUtc.ToLocalTime().ToString("dd.MM. HH:mm"),r.OpenAddress,r.Message,r.AlternativeAddress is null?r.State:"Alternative",r.Provider)).ToArray();
        Summary.Text=report?.Summary??"";
        OpenAlternative.IsEnabled=false;
        Schedule.Text=report==null?"Noch kein gültiges Prüfergebnis gespeichert.":$"Letzte Prüfung: {report.CompletedUtc.ToLocalTime():dd.MM. HH:mm} · Nächste: {WebsiteSafety.NextCheck(report).ToLocalTime():dd.MM. HH:mm}";
    }
    void ShowSelected(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if(Details==null)return;
        var row=Rows.SelectedItem as WebsiteRow;
        var alternative=row is null?null:WebsiteSafety.AvailableAlternative(currentReport,row.Provider);
        OpenAlternative.IsEnabled=alternative is not null;
        Details.Text=row is null?Explanation:$"{row.Name}: {row.Message}\nHauptseite: {currentReport?.Results.FirstOrDefault(result=>result.Provider==row.Provider)?.Address??row.Address}\n"
            +(alternative is null?"":$"Geprüfte Alternative: {alternative.Name}\n{alternative.Page}\n")+Explanation;
    }
    async void OpenAlternativeClick(object sender,RoutedEventArgs e)
    {
        if(Rows.SelectedItem is not WebsiteRow row)return;
        var alternative=WebsiteSafety.AvailableAlternative(currentReport,row.Provider);
        if(alternative is null)return;
        OpenAlternative.IsEnabled=false;
        try
        {
            var check=await WebsiteSafety.Check(alternative.Id,alternative.Name,alternative.Page);
            if(check.State!="Verified")throw new System.IO.IOException(check.Message);
            Process.Start(new ProcessStartInfo(check.FinalAddress??check.Address){UseShellExecute=true});
        }
        catch(Exception ex){Details.Text=ex.Message;}
        finally{OpenAlternative.IsEnabled=Rows.SelectedItem is WebsiteRow selected&&WebsiteSafety.AvailableAlternative(currentReport,selected.Provider) is not null;}
    }
    async void RefreshClick(object sender,RoutedEventArgs e)=>await Refresh(true);
    public async Task Refresh(bool force)
    {
        CheckNow.IsEnabled=false;Schedule.Text="Adressen, HTTPS und Weiterleitungen prüfen …";
        try{ShowReport(await WebsiteMonitor.Refresh(force));}
        catch(OperationCanceledException){Schedule.Text="Prüfung beendet.";}
        catch(Exception ex){Schedule.Text="Prüfergebnis nicht verfügbar: "+ex.Message;}
        finally{CheckNow.IsEnabled=true;}
    }
}
