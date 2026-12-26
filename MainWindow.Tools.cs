using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Startwerk;

public partial class MainWindow
{
    CancellationTokenSource? capacityCancellation;

    void UpdateWriteProgress(CapacityProgress state) => Dispatcher.Invoke(() =>
    {
        Progress.IsIndeterminate = false;
        Progress.Value = state.PhasePercent;ShowSample(state,false);
        string phase = state.Phase == "write" ? "Schreiben" : "Rücklesen";
        string remaining = state.Remaining is { } duration
            ? $"ca. {(int)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}"
            : "wird berechnet …";
        double speed = state.ElapsedSeconds > 0 ? state.Done / state.ElapsedSeconds / 1048576 : 0;
        Status.Text = $"{phase} {state.PhasePercent:F0} % · {speed:F1} MiB/s · Restzeit dieser Phase {remaining}";
    });

    void CancelCapacityClick(object sender, RoutedEventArgs e) => RequestCapacityCancellation();

    void RequestCapacityCancellation()
    {
        if (capacityCancellation is null || capacityCancellation.IsCancellationRequested) return;
        CancelCapacityButton.IsEnabled = false;
        Status.Text = "Abbruch angefordert. Bitte warte, bis der Stick freigegeben ist …";
        capacityCancellation.Cancel();TaskTitle.Text="Abbruch angefordert …";SyncAction();
    }

    void UpdateCapacityProgress(CapacityProgress state) => Dispatcher.Invoke(() =>
    {
        if (capacityCancellation is null || capacityCancellation.IsCancellationRequested) return;
        Progress.IsIndeterminate = false;
        Progress.Value = state.OverallPercent;ShowSample(state,true);
        string phase = state.Phase == "write" ? "Schreiben" : "Zurücklesen";
        string remaining = state.Remaining is { } duration
            ? $"ca. {(int)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}"
            : "wird berechnet …";
        Status.Text = $"{phase} {state.PhasePercent:F0} % · Restzeit dieser Phase {remaining}";
    });

    async void ManageStick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        if (Targets.SelectedItem is not Target target)
        {
            DialogDesign.Show(this, "Bitte einen USB-Stick auswählen.");
            return;
        }
        bool test = Equals(((Button)sender).Tag, "Test");
        string action = test ? "Kapazität und Speicher prüfen" : "Als exFAT-Datenspeicher wiederherstellen";
        string serial = string.IsNullOrWhiteSpace(target.Serial) ? "nicht gemeldet" : target.Serial;
        string summary = $"{action}\n\nZiel: {target.Label}\nDatenträgernummer: {target.Number}\nSeriennummer: {serial}\n\nAlle Partitionen und Dateien auf diesem Stick werden gelöscht.";
        if (test) summary += " Der Test beschreibt und liest die gesamte Kapazität. Nach Test oder Abbruch kannst du den Stick wiederherstellen.";
        if (!ConfirmUsb(target, summary, test ? "Löschen und prüfen" : "Löschen und formatieren")) return;

        InvalidateStickPass(target);
        SetBusy(true);
        string result;
        try
        {
            if (test)
            {
                using var cancellation = new CancellationTokenSource();
                capacityCancellation = cancellation;Navigate(HomeNav);SyncAction();
                CancelCapacityButton.IsEnabled = true;
                CancelCapacityButton.Visibility = Visibility.Visible;
                try
                {
                    bool complete = await Backend.TestUsb(target, cancellation.Token, UpdateCapacityProgress, AddLog);
                    result = complete ? "Kapazitätstest bestanden" : "Kapazitätstest abgebrochen";
                    if (complete) Progress.Value = 100;
                    else AddLog("Kapazitätstest abgebrochen. Die USB-Zugriffe sind beendet. Wenn Testdaten geschrieben wurden, kannst du den Stick mit „Stick wiederherstellen“ neu einrichten.");
                }
                finally
                {
                    capacityCancellation = null;
                    CancelCapacityButton.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                await Backend.RestoreUsb(target, AddLog);
                result = "Datenspeicher wiederhergestellt";
                Progress.Value = 100;
            }
        }
        catch (Exception ex)
        {
            result = "USB-Vorgang fehlgeschlagen";
            AddLog(ex.Message);
            DialogDesign.Show(this, ex.Message, result, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { SetBusy(false); }
        await Refresh();
        Status.Text = result;TaskTitle.Text=result;Notify("USB",result);
    }

    async void CheckImageHash(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var file = new OpenFileDialog
        {
            Title = "Datei für SHA-256 auswählen",
            Filter = "Abbilder (*.iso;*.img;*.img.xz)|*.iso;*.img;*.img.xz|Alle Dateien|*.*",
            CheckFileExists = true,
            FileName = ImagePath.Text
        };
        if (file.ShowDialog(this) != true) return;

        var expected=AskChecksum();
        if(expected==null)return;
        await CompareChecksum(file.FileName,expected);
    }

    internal string? AskChecksum()
    {
        var dialog = new Window
        {
            Owner = this, Title = "Datei-Prüfsumme", Width = 620,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock
        {
            Text = "SHA-256 des Anbieters zum Vergleich eingeben. Das Feld kann leer bleiben.",
            TextWrapping = TextWrapping.Wrap
        });
        var input = new TextBox { Margin = new Thickness(0, 12, 0, 12), MaxLength = 256 };
        panel.Children.Add(input);
        var calculate = new Button { Content = "SHA-256 berechnen", IsDefault = true };
        input.TextChanged += (_, _) =>
        {
            string value = input.Text.Trim();
            calculate.IsEnabled = value.Length == 0 || value.Length == 64 && value.All(Uri.IsHexDigit);
        };
        calculate.Click += (_, _) => dialog.DialogResult = true;
        DialogDesign.Primary(calculate);
        var buttons=new WrapPanel();
        buttons.Children.Add(calculate);
        buttons.Children.Add(new Button{Content="Abbrechen",IsCancel=true});
        panel.Children.Add(buttons);
        dialog.Content = panel;
        DialogDesign.Apply(dialog);
        dialog.Loaded+=(_,_)=>input.Focus();
        return dialog.ShowDialog()==true?input.Text.Trim():null;
    }

    async Task CompareChecksum(string fileName,string expected)
    {
        SetBusy(true);
        try
        {
            Status.Text = "SHA-256 wird berechnet …";
            var (digest, matches) = await Backend.CheckFileHash(fileName, expected);
            if(matches.HasValue)MarkVerified(fileName,matches.Value);
            if (matches.HasValue && string.Equals(fileName, ImagePath.Text, StringComparison.OrdinalIgnoreCase))
                selectedManualHash = matches.Value ? digest : expected.Trim();
            Status.Text = matches switch
            {
                true => "Prüfsumme stimmt überein",
                false => "Prüfsumme weicht ab",
                null => "SHA-256 berechnet"
            };
            AddLog($"{Path.GetFileName(fileName)} · SHA-256: {digest}");
            if (matches.HasValue) AddLog(Status.Text + " · Anbieter: " + expected);
        }
        catch (Exception ex)
        {
            Status.Text = "Prüfsumme fehlgeschlagen";
            AddLog(ex.Message);
        }
        finally { SetBusy(false); }
    }
}
