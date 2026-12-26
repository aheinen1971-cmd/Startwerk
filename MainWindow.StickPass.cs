using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Startwerk;

public partial class MainWindow
{
    IsoDownloadResult? selectedDownload;
    string? selectedManualHash;
    StickPass? lastStickPass;
    readonly StickPassHistory passHistory=StickPassHistory.Current;

    void SaveStickPass(StickPass pass)
    {
        try { passHistory.Save(pass); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddLog("Stickpass konnte nicht dauerhaft gespeichert werden: "+ex.Message);
        }
    }

    void InvalidateStickPass(Target target)
    {
        if (lastStickPass is { } pass && pass.Target.UniqueId == target.UniqueId) pass.CanProbe = false;
    }

    void OpenStickPass(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        List<StickPass> history;
        try { history=passHistory.Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DialogDesign.Show(this,ex.Message,"Stickpass-Historie");
            return;
        }
        if(lastStickPass is { } current)
        {
            history.RemoveAll(item=>item.Id==current.Id);
            history.Insert(0,current);
        }
        if(history.Count==0)
        {
            DialogDesign.Show(this,"Nach dem erfolgreichen Schreiben eines Sticks erscheint hier automatisch sein Stickpass.","Stickpass-Historie");
            return;
        }
        var pass=history[0];
        var dialog = new Window
        {
            Owner = this, Title = "Startwerk · Stickpässe", Width = 820, Height = 600,
            MinWidth = 620, MinHeight = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new DockPanel { Margin = new Thickness(18) };
        var selector=new ComboBox { ItemsSource=history, DisplayMemberPath=nameof(StickPass.HistoryLabel), SelectedIndex=0, Margin=new Thickness(0,0,0,10) };
        DockPanel.SetDock(selector,Dock.Top);
        panel.Children.Add(selector);
        var controls = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(controls, Dock.Top);
        panel.Children.Add(controls);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(status, Dock.Bottom);
        panel.Children.Add(status);
        var report = new TextBox
        {
            IsReadOnly = true, Text = pass.Report(), TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        panel.Children.Add(report);
        dialog.Content = panel;
        DialogDesign.Apply(dialog,450);

        Button AddButton(string label)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 6), Padding = new Thickness(8) };
            controls.Children.Add(button);
            return button;
        }

        var save = AddButton("Stickpass speichern …");
        DialogDesign.Primary(save);
        var probe = AddButton("UEFI-Bootprobe …");
        var physical = AddButton("Ergebnis am echten PC …");
        var compare = AddButton("Mit Stick vergleichen");
        var setup = AddButton("Bootprobe einrichten …");
        var cancel = AddButton("Bootprobe abbrechen");
        cancel.Visibility = Visibility.Collapsed;
        probe.IsEnabled = pass.SupportsSecureBootProbe;
        status.Text = pass.SupportsSecureBootProbe
            ? "„Bootprobe einrichten“ lädt die geprüften Komponenten. Für den Test wird Platz für eine Kopie des Sticks benötigt."
            : "Gespeicherten Stick anschließen und vergleichen. Für Windows x64 mit UEFI-Startdatei ist danach die Bootprobe verfügbar.";

        CancellationTokenSource? running = null;
        void RequestStop()
        {
            cancel.IsEnabled = false;
            status.Text = "Abbruch angefordert. Startwerk wartet auf die Freigabe …";
            running?.Cancel();
        }
        dialog.Closing += (_, args) =>
        {
            if (running is null) return;
            args.Cancel = true;
            RequestStop();
        };
        cancel.Click += (_, _) => RequestStop();
        setup.Click+=async(_,_) =>
        {
            var answer=DialogDesign.Show(dialog,"Ist QEMU bereits auf deinem PC vorhanden?\n\nJa: vorhandene Installation auswählen.\nNein: geprüften Download laden und das Installationsfenster öffnen.",
                "Bootprobe einrichten",MessageBoxButton.YesNoCancel);
            if(answer==MessageBoxResult.Cancel)return;
            string? existing=null;
            if(answer==MessageBoxResult.Yes)
            {
                var file=new OpenFileDialog{Title="Vorhandenes QEMU auswählen",Filter="QEMU für x64|qemu-system-x86_64.exe;qemu-system-x86_64w.exe",CheckFileExists=true};
                if(file.ShowDialog(dialog)!=true)return;
                existing=file.FileName;
            }
            using var cancellation=new CancellationTokenSource();
            running=cancellation;
            selector.IsEnabled=save.IsEnabled=probe.IsEnabled=physical.IsEnabled=compare.IsEnabled=setup.IsEnabled=false;
            cancel.Visibility=Visibility.Visible;cancel.IsEnabled=true;
            try
            {
                await ProbeSetup.Ensure(message=>status.Text=message,cancellation.Token,existing);
                status.Text="Bootprobe eingerichtet. Startwerk merkt sich die Komponenten für weitere Starts.";
            }
            catch(OperationCanceledException){status.Text="Einrichtung abgebrochen.";}
            catch(Exception ex){status.Text=ex.Message;}
            finally
            {
                running=null;
                selector.IsEnabled=save.IsEnabled=physical.IsEnabled=compare.IsEnabled=setup.IsEnabled=true;
                probe.IsEnabled=pass.SupportsSecureBootProbe;
                cancel.Visibility=Visibility.Collapsed;
            }
        };
        selector.SelectionChanged+=(_,_) =>
        {
            pass=(StickPass)selector.SelectedItem;
            report.Text=pass.Report();
            probe.IsEnabled=pass.SupportsSecureBootProbe;
            compare.IsEnabled=pass.Evidence.RawSha256 is not null||pass.Evidence.Files.Count>0;
            status.Text="Gespeicherte Prüfergebnisse. Vor einer neuen Bootprobe den angeschlossenen Stick vergleichen.";
        };
        compare.IsEnabled=pass.Evidence.RawSha256 is not null||pass.Evidence.Files.Count>0;
        save.Click += (_, _) =>
        {
            var file = new SaveFileDialog
            {
                Filter = "Textdatei (*.txt)|*.txt", DefaultExt = ".txt",
                FileName = $"Startwerk-Stickpass-{pass.WrittenAt:yyyy-MM-dd-HHmm}"
            };
            if (file.ShowDialog(dialog) != true) return;
            try
            {
                File.WriteAllText(file.FileName, pass.Report());
                status.Text = "Stickpass gespeichert.";
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        physical.Click += (_, _) =>
        {
            var answer = DialogDesign.Show(dialog, "Hast du den Stick auf einem echten PC gestartet und das Setup oder Live-System gesehen?\n\nJa: erreicht. Nein: nicht erreicht. Abbrechen: keine Änderung.",
                "Praxistest dokumentieren", MessageBoxButton.YesNoCancel);
            if (answer == MessageBoxResult.Cancel) return;
            pass.PhysicalResult = answer == MessageBoxResult.Yes ? "Setup oder Live-System erreicht (manuell bestätigt)" : "Setup oder Live-System nicht erreicht (manuell gemeldet)";
            SaveStickPass(pass);
            report.Text = pass.Report();
        };
        compare.Click+=async(_,_) =>
        {
            using var cancellation=new CancellationTokenSource();
            running=cancellation;
            selector.IsEnabled=save.IsEnabled=probe.IsEnabled=physical.IsEnabled=compare.IsEnabled=setup.IsEnabled=false;
            cancel.Visibility=Visibility.Visible; cancel.IsEnabled=true;
            try
            {
                var target=await ResolvePassTarget(pass);
                status.Text="Gespeicherte Daten werden gelesen und verglichen …";
                await Backend.RecheckUsb(target,pass.Evidence,state=>
                {
                    if(!cancellation.IsCancellationRequested)
                        status.Text=$"Vergleichen {state.PhasePercent:F0} %";
                },AddLog,cancellation.Token);
                pass.RecheckResult=$"{DateTimeOffset.Now:dd.MM.yyyy HH:mm zzz} · Gespeicherte Dateien bzw. Abbilddaten stimmen überein.";
                pass.CanProbe=true;
                status.Text="Vergleich bestanden.";
            }
            catch(OperationCanceledException){pass.CanProbe=false;status.Text="Vergleich abgebrochen.";}
            catch(Exception ex)
            {
                pass.CanProbe=false;
                pass.RecheckResult=$"{DateTimeOffset.Now:dd.MM.yyyy HH:mm zzz} · Vergleich fehlgeschlagen: {ex.Message}";
                status.Text=ex.Message;
            }
            finally
            {
                SaveStickPass(pass);
                running=null;
                selector.IsEnabled=save.IsEnabled=physical.IsEnabled=compare.IsEnabled=setup.IsEnabled=true;
                probe.IsEnabled=pass.SupportsSecureBootProbe;
                cancel.Visibility=Visibility.Collapsed;
                report.Text=pass.Report();
            }
        };
        probe.Click += async (_, _) =>
        {
            var answer = DialogDesign.Show(dialog, "Startwerk erstellt eine temporäre Kopie des Sticks und startet sie mit QEMU ohne Netzwerk. Schließe das Testfenster, sobald du das Windows-Setup gesehen hast. Verwende eine QEMU-Installation, der du vertraust.",
                "UEFI-Bootprobe", MessageBoxButton.OKCancel);
            if (answer != MessageBoxResult.OK) return;

            using var cancellation = new CancellationTokenSource();
            running = cancellation;
            selector.IsEnabled=compare.IsEnabled=setup.IsEnabled=save.IsEnabled = probe.IsEnabled = physical.IsEnabled = false;
            cancel.Visibility = Visibility.Visible;
            cancel.IsEnabled = true;
            try
            {
                status.Text = "Bootprobe wird vorbereitet …";
                var tools=await ProbeSetup.Ensure(message=>status.Text=message,cancellation.Token);
                var target=await ResolvePassTarget(pass);
                string snapshotHash = await BootProbe.Run(target, tools.Qemu, tools.Firmware, message =>
                {
                    if (!cancellation.IsCancellationRequested) status.Text = message;
                }, cancellation.Token);
                answer = DialogDesign.Show(dialog, "War im virtuellen Testfenster das Windows-Setup zu sehen?\n\nJa: erreicht. Nein: nicht erreicht. Abbrechen: keine Beobachtung.",
                    "Beobachtung zur Bootprobe", MessageBoxButton.YesNoCancel);
                string observed = answer switch
                {
                    MessageBoxResult.Yes => "Windows-Setup erreicht (manuell bestätigt)",
                    MessageBoxResult.No => "Windows-Setup nicht erreicht (manuell gemeldet)",
                    _ => "Fenster geschlossen. Kein Ergebnis bestätigt."
                };
                pass.VirtualResult = $"{DateTimeOffset.Now:dd.MM.yyyy HH:mm zzz} · UEFI-Secure-Boot-Profil · {observed}";
                pass.SnapshotSha256 = snapshotHash;
                SaveStickPass(pass);
                status.Text = "Virtuelle Bootprobe beendet. Ein echter PC wird separat geprüft.";
            }
            catch (OperationCanceledException) { status.Text = "Bootprobe abgebrochen."; }
            catch (Exception ex) { status.Text = ex.Message; }
            finally
            {
                running = null;
                selector.IsEnabled=compare.IsEnabled=setup.IsEnabled=save.IsEnabled = physical.IsEnabled = true;
                probe.IsEnabled = pass.SupportsSecureBootProbe;
                cancel.Visibility = Visibility.Collapsed;
                report.Text = pass.Report();
            }
        };
        dialog.ShowDialog();
    }

    static async Task<Target> ResolvePassTarget(StickPass pass)
    {
        var matches=(await Task.Run(Backend.ListUsb)).Where(item=>item.UniqueId==pass.Target.UniqueId
            &&item.Size==pass.Target.Size&&item.Serial==pass.Target.Serial).ToArray();
        return matches.Length==1?matches[0]:throw new IOException("Bitte den zu diesem Stickpass gehörenden USB-Stick anschließen.");
    }
}
