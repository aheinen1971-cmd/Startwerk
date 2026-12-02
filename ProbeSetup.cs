using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SharpCompress.Readers.Tar;

namespace Startwerk;

public sealed record ProbeTools(string Qemu, string Firmware, string QemuSha256);

public static class ProbeSetup
{
    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Startwerk", "Bootprobe");
    const string InstallerUrl = "https://qemu.weilnetz.de/w64/2026/qemu-w64-setup-20260811.exe";
    const string InstallerHash = "F98A8AEB5F7FAEA9765B6DEE28316C266CD179D80354A2FED8E50176F9A2E59F";
    const string FirmwareUrl = "https://archive.ubuntu.com/ubuntu/pool/main/e/edk2/ovmf_2024.02-2ubuntu0.10_all.deb";
    const string FirmwareHash = "78A6A3A4FFA666F1CB25E9069E4EC9270B5CEAC7987B6EEFC2674BD3F58A1473";
    static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task<ProbeTools> Ensure(Action<string> log, CancellationToken token, string? selectedQemu = null, string? storage = null)
    {
        await Gate.WaitAsync(token);
        try
        {
            string folder=storage??Folder;
            Directory.CreateDirectory(folder);
            string settings = Path.Combine(folder, "tools.json");
            if (selectedQemu is null && File.Exists(settings))
            {
                ProbeTools? saved = null;
                try
                {
                    saved = JsonSerializer.Deserialize<ProbeTools>(await File.ReadAllTextAsync(settings, token));
                }
                catch (JsonException) { }
                catch (IOException) { }
                if (saved is not null && File.Exists(saved.Qemu))
                {
                    if (!string.Equals(await Hash(saved.Qemu, token), saved.QemuSha256, StringComparison.Ordinal))
                        throw new IOException("Die gespeicherte QEMU-Anwendung hat sich geändert. Bitte über „Bootprobe einrichten“ erneut auswählen.");
                    selectedQemu = saved.Qemu;
                }
            }
            selectedQemu ??= FindQemu();
            if (selectedQemu is null)
            {
                string installer = Path.Combine(folder, "qemu-setup.exe");
                await Download(new Uri(InstallerUrl), installer, 206615928, InstallerHash, log, token);
                token.ThrowIfCancellationRequested();
                log("Bitte die QEMU-Installation im geöffneten Fenster abschließen. Verwende den vorgeschlagenen Installationsordner.");
                using var process = Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true })
                    ?? throw new IOException("Die QEMU-Installation konnte nicht geöffnet werden.");
                await process.WaitForExitAsync();
                token.ThrowIfCancellationRequested();
                selectedQemu = FindQemu();
                if (process.ExitCode != 0 || selectedQemu is null)
                    throw new IOException("QEMU wurde nicht eingerichtet. Du kannst im Stickpass eine vorhandene Installation auswählen.");
            }
            if (Path.GetFileName(selectedQemu) is not ("qemu-system-x86_64.exe" or "qemu-system-x86_64w.exe") || !File.Exists(selectedQemu))
                throw new IOException("Bitte die QEMU-Anwendung für x64 auswählen.");
            string firmware = Path.Combine(folder, "Firmware");
            try { BootProbe.ValidateFirmware(firmware); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string package = Path.Combine(folder, "ovmf.deb");
                await Download(new Uri(FirmwareUrl), package, 5188306, FirmwareHash, log, token);
                log("Geprüfte Startdateien werden eingerichtet …");
                await Task.Run(() => ExtractFirmware(package, firmware), token);
            }
            var result = new ProbeTools(Path.GetFullPath(selectedQemu), firmware, await Hash(selectedQemu, token));
            string temporary = settings + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(result), token);
                File.Move(temporary, settings, true);
            }
            finally { File.Delete(temporary); }
            return result;
        }
        finally { Gate.Release(); }
    }

    static string? FindQemu()
    {
        foreach (string basePath in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "qemu"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "qemu")
        })
        {
            string path = Path.Combine(basePath, "qemu-system-x86_64.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    static async Task<string> Hash(string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
    }

    internal static async Task Download(Uri uri, string path, long size, string digest, Action<string> log, CancellationToken token,
        HttpClient? transport = null)
    {
        if (File.Exists(path) && new FileInfo(path).Length == size && await Hash(path, token) == digest) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        using var owned = transport is null ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan } : null;
        var client = transport ?? owned!;
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            for (int redirect = 0; redirect < 6; redirect++)
            {
                if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0
                    || uri.Host is not ("qemu.weilnetz.de" or "archive.ubuntu.com"))
                    throw new IOException("Die Bootprobe-Komponente verweist auf eine unerwartete Downloadseite.");
                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
                {
                    uri = new Uri(uri, response.Headers.Location ?? throw new IOException("Leere Download-Weiterleitung."));
                    continue;
                }
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long length && length != size)
                    throw new IOException("Die Downloadgröße der Bootprobe-Komponente weicht ab.");
                await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1048576, true))
                {
                    var buffer = new byte[1048576];
                    long total = 0;
                    int last = -1;
                    int count;
                    while ((count = await input.ReadAsync(buffer, timeout.Token)) > 0)
                    {
                        total += count;
                        if (total > size) throw new IOException("Die Downloadgröße wurde überschritten.");
                        hash.AppendData(buffer, 0, count);
                        await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
                        int percent = (int)(100 * total / size);
                        if (percent / 5 != last) { log($"Bootprobe-Komponente laden · {percent} %"); last = percent / 5; }
                    }
                    if (total != size || Convert.ToHexString(hash.GetHashAndReset()) != digest)
                        throw new IOException("Die Prüfsumme der Bootprobe-Komponente stimmt nicht.");
                }
                token.ThrowIfCancellationRequested();
                File.Move(temporary, path, true);
                return;
            }
            throw new IOException("Zu viele Download-Weiterleitungen.");
        }
        finally { File.Delete(temporary); }
    }

    internal static void ExtractFirmware(string package, string destination)
    {
        using var file = File.OpenRead(package);
        if (file.Length != 5188306 || Convert.ToHexString(SHA256.HashData(file)) != FirmwareHash)
            throw new IOException("Das Firmwarepaket stimmt nicht mit dem geprüften Paket überein.");
        file.Position = 0;
        Span<byte> magic = stackalloc byte[8];
        file.ReadExactly(magic);
        if (!magic.SequenceEqual("!<arch>\n"u8)) throw new IOException("Unbekanntes Firmwarepaket.");
        var header = new byte[60];
        while (file.Position < file.Length)
        {
            file.ReadExactly(header);
            string name = Encoding.ASCII.GetString(header, 0, 16).Trim().TrimEnd('/');
            if (!long.TryParse(Encoding.ASCII.GetString(header, 48, 10).Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out long size) || size < 0 || size > file.Length - file.Position)
                throw new IOException("Ungültiges Firmwarearchiv.");
            if (name is not ("data.tar.xz" or "data.tar.zst")) { file.Seek(size + size % 2, SeekOrigin.Current); continue; }
            byte[] data = new byte[checked((int)size)];
            file.ReadExactly(data);
            using var compressed = new MemoryStream(data);
            using var tar = TarReader.Open(compressed);
            Directory.CreateDirectory(destination);
            int extracted = 0;
            while (tar.MoveToNextEntry())
            {
                var entry=tar.Entry;
                string path = entry.Key??"";
                if(path.StartsWith("./", StringComparison.Ordinal))path=path[2..];
                string? output = path switch
                {
                    "usr/share/OVMF/OVMF_CODE_4M.secboot.fd" => BootProbe.CodeFile,
                    "usr/share/OVMF/OVMF_VARS_4M.ms.fd" => BootProbe.KeysFile,
                    _ => null
                };
                if (output is null) continue;
                if (entry.IsDirectory || entry.Size > 4 * 1024 * 1024) throw new IOException("Ungültige Firmwaredatei.");
                string temp = Path.Combine(destination, output + "." + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    using (var source = tar.OpenEntryStream())
                    using (var target = File.Open(temp, FileMode.CreateNew, FileAccess.Write)) source.CopyTo(target);
                    BootProbe.ValidateFirmwareFile(temp, output);
                    File.Move(temp, Path.Combine(destination, output), true);
                    extracted++;
                }
                finally { File.Delete(temp); }
            }
            if (extracted != 2) throw new IOException("Im Paket fehlen die benötigten Startdateien.");
            BootProbe.ValidateFirmware(destination);
            return;
        }
        throw new IOException("Die Startdateien wurden im Paket nicht gefunden.");
    }
}
