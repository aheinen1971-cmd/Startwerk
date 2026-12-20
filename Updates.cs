using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Startwerk;
public sealed record SignedUpdate(string Payload, string Signature);
public sealed record UpdatePayload(string Repository, string Version, string Tag, string Asset, string Sha256, long Size, string Notes);
public sealed record AvailableUpdate(SignedUpdate Envelope, UpdatePayload Payload);
public sealed record PreparedUpdate(AvailableUpdate Update, string Directory, string PayloadPath) : IDisposable
{
    internal IDisposable? Lease { get; init; }
    public void Dispose() => Lease?.Dispose();
}
public sealed record InstallRequest(SignedUpdate Envelope, string Repository, string Target, string OldSha256, int ParentId, long ParentStartTicks,bool Restore=false);
public sealed class UpdateSettings
{
    public string Repository { get; set; } = "aheinen1971-cmd/Startwerk";
    public bool AutoCheck { get; set; } = true;
    public bool AutoInstall { get; set; }
    public DateTime LastCheckUtc { get; set; }
}
public static class Updates
{
    public static readonly string StateDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Startwerk");
    public static string CacheDirectory => Path.Combine(StateDirectory, "Updates");
    internal static readonly UpdateCache Cache = new(CacheDirectory);
    public static UpdateCleanupResult CleanupCache() => Cache.Cleanup(DateTimeOffset.UtcNow);
    public static Version CurrentVersion => Normalize(typeof(Updates).Assembly.GetName().Version!);
    public static string VersionText => $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";
    public static string PublicKey
    {
        get { using var stream=typeof(Updates).Assembly.GetManifestResourceStream("Startwerk.UpdatePublicKey") ?? throw new IOException("Update-Prüfschlüssel fehlt."); using var reader=new StreamReader(stream); return reader.ReadToEnd(); }
    }
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive=true, WriteIndented=true };
    public static UpdateSettings LoadSettings()
    {
        try { return JsonSerializer.Deserialize<UpdateSettings>(File.ReadAllText(Path.Combine(StateDirectory,"updates.json")),Json) ?? new(); }
        catch(IOException) { return new(); } catch(JsonException) { return new(); }
    }
    public static void SaveSettings(UpdateSettings settings)
    {
        ValidateRepository(settings.Repository); Directory.CreateDirectory(StateDirectory);
        string path=Path.Combine(StateDirectory,"updates.json"),temp=path+"."+Guid.NewGuid()+".tmp";
        try {File.WriteAllText(temp,JsonSerializer.Serialize(settings,Json));File.Move(temp,path,true);} finally {if(File.Exists(temp))File.Delete(temp);}
    }
    public static void ValidateRepository(string repository)
    {
        if(repository.Length>200 || !Regex.IsMatch(repository,@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9_.-]+$") || repository.Split('/')[1] is "." or "..") throw new IOException("GitHub-Projekt bitte als Benutzername/Projektname eingeben.");
    }
    public static Version Normalize(Version v) => new(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
    public static UpdatePayload Verify(SignedUpdate envelope,string repository,string? publicKey=null)
    {
        ValidateRepository(repository);
        if(envelope.Payload==null||envelope.Signature==null)throw new IOException("Update-Signatur fehlt.");
        if(envelope.Payload.Length>90000 || envelope.Signature.Length>2048)throw new IOException("Update-Beschreibung ist zu groß.");
        byte[] body,signature;
        try {body=Convert.FromBase64String(envelope.Payload);signature=Convert.FromBase64String(envelope.Signature);} catch(FormatException ex){throw new IOException("Ungültige Update-Signatur.",ex);}
        using var rsa=RSA.Create();rsa.ImportFromPem(publicKey??PublicKey);
        if(!rsa.VerifyData(body,signature,HashAlgorithmName.SHA256,RSASignaturePadding.Pss))throw new IOException("Die Update-Signatur ist ungültig. Das Update wurde gesperrt.");
        var payload=JsonSerializer.Deserialize<UpdatePayload>(body,Json)??throw new IOException("Leere Update-Beschreibung.");
        if(!string.Equals(payload.Repository,repository,StringComparison.OrdinalIgnoreCase) || payload.Version==null || !Regex.IsMatch(payload.Version,@"^[0-9]+\.[0-9]+\.[0-9]+$") || !Version.TryParse(payload.Version,out _) || payload.Tag!="v"+payload.Version || payload.Asset!="Startwerk.exe" || payload.Sha256==null || !Regex.IsMatch(payload.Sha256,@"^[A-Fa-f0-9]{64}$") || payload.Size<1024 || payload.Size>536870912 || payload.Notes==null || payload.Notes.Length>8000)throw new IOException("Die signierten Update-Angaben passen nicht zu Startwerk.");
        return payload;
    }
    static bool AllowedHost(Uri uri) => uri.Scheme=="https" && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) && uri.Host is "api.github.com" or "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com";
    public static HttpClient CreateClient()
    {
        var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=Timeout.InfiniteTimeSpan};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Startwerk/"+VersionText);return client;
    }
    static async Task<HttpResponseMessage> Fetch(HttpClient client,Uri uri,CancellationToken token)
    {
        for(int redirect=0;redirect<6;redirect++)
        {
            if(!AllowedHost(uri))throw new IOException("Update-Download verweist auf ein nicht zugelassenes Ziel.");
            var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var location=response.Headers.Location;response.Dispose();
                if(location==null)throw new IOException("Ungültige Download-Weiterleitung.");uri=new Uri(uri,location);continue;
            }
            return response;
        }
        throw new IOException("Zu viele Update-Weiterleitungen.");
    }
    static async Task<byte[]> Limited(HttpResponseMessage response,int maximum,CancellationToken token)
    {
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength>maximum)throw new IOException("Update-Antwort ist zu groß.");
        await using var stream=await response.Content.ReadAsStreamAsync(token);using var memory=new MemoryStream();var buffer=new byte[8192];
        while(true){int n=await stream.ReadAsync(buffer,token);if(n==0)break;if(memory.Length+n>maximum)throw new IOException("Update-Antwort ist zu groß.");memory.Write(buffer,0,n);}return memory.ToArray();
    }
    public static async Task<AvailableUpdate?> Check(string repository,CancellationToken token=default,HttpClient? transport=null,string? publicKey=null,Version? currentVersion=null)
    {
        ValidateRepository(repository); using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var owned=transport==null?CreateClient():null;var client=transport??owned!;
        using var release=await Fetch(client,new Uri($"https://api.github.com/repos/{repository}/releases/latest"),timeout.Token);
        if(release.StatusCode==HttpStatusCode.NotFound)throw new IOException("Noch kein öffentliches Release für dieses GitHub-Projekt erreichbar.");
        using var json=JsonDocument.Parse(await Limited(release,262144,timeout.Token));var root=json.RootElement;
        if(root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())return null;
        string tag=root.GetProperty("tag_name").GetString()??"";
        if(!Regex.IsMatch(tag,@"^v[0-9]+\.[0-9]+\.[0-9]+$"))throw new IOException("Das Release verwendet keine unterstützte Versionsnummer.");
        string url=$"https://github.com/{repository}/releases/download/{Uri.EscapeDataString(tag)}/update.json";
        using var description=await Fetch(client,new Uri(url),timeout.Token);
        var envelope=JsonSerializer.Deserialize<SignedUpdate>(await Limited(description,98304,timeout.Token),Json)??throw new IOException("Update-Beschreibung fehlt.");
        var payload=Verify(envelope,repository,publicKey);
        if(payload.Tag!=tag)throw new IOException("Release und signierte Versionsnummer stimmen nicht überein.");
        if(Normalize(Version.Parse(payload.Version))<=Normalize(currentVersion??CurrentVersion))return null;
        return new(envelope,payload);
    }
    public static async Task<PreparedUpdate> Download(AvailableUpdate update,Action<string> log,CancellationToken token=default,HttpClient? transport=null,string? publicKey=null)
        => await DownloadUsingCache(update,log,Cache,token,transport,publicKey);
    internal static async Task<PreparedUpdate> DownloadUsingCache(AvailableUpdate update,Action<string> log,UpdateCache cache,CancellationToken token=default,HttpClient? transport=null,string? publicKey=null)
    {
        var payload=Verify(update.Envelope,update.Payload.Repository,publicKey);
        if(payload!=update.Payload)throw new IOException("Update-Angaben wurden verändert.");
        return await cache.Prepare(update,log,async path =>
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromMinutes(20));
            using var owned=transport==null?CreateClient():null;var client=transport??owned!;
            string url=$"https://github.com/{payload.Repository}/releases/download/{Uri.EscapeDataString(payload.Tag)}/Startwerk.exe";
            using var response=await Fetch(client,new Uri(url),timeout.Token);response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is long length && length!=payload.Size)throw new IOException("Download-Größe stimmt nicht mit dem signierten Update überein.");
            await using var input=await response.Content.ReadAsStreamAsync(timeout.Token);
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);long total=0;int last=-1;var buffer=new byte[1024*1024];
            await using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,buffer.Length,true))
            {
                while(true)
                {
                    int count=await input.ReadAsync(buffer,timeout.Token);if(count==0)break;total+=count;
                    if(total>payload.Size)throw new IOException("Update-Download überschreitet die erwartete Größe.");
                    hash.AppendData(buffer,0,count);await output.WriteAsync(buffer.AsMemory(0,count),timeout.Token);
                    int percent=(int)(total*100/payload.Size);if(percent/10!=last){log($"Update laden: {percent} %");last=percent/10;}
                }
                await output.FlushAsync(timeout.Token);
            }
            if(total!=payload.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(payload.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Update-Prüfsumme stimmt nicht. Die Datei wird nicht installiert.");
            using(var check=File.OpenRead(path)){if(check.ReadByte()!=0x4d||check.ReadByte()!=0x5a)throw new IOException("Update ist keine Windows-Programmdatei.");}
            log("Update heruntergeladen; Signatur, Größe und SHA-256 geprüft.");
        },token);
    }
    internal sealed record Entry(string Folder,DateTime Date,string Version,string Previous,bool Available,bool Current,bool Restored)
    {
        public override string ToString()=>$"{Date:g}   ·   {(Restored?"Zurück zu":"Update auf")} {Version}   ·   "+(Available?"Sicherung "+Previous:"Keine nutzbare Sicherung");
    }

    internal static List<Entry> History(UpdateCache cache,string target,string repository,string? key=null,bool notice=false)
    {
        using var catalog=cache.OpenCatalog();
        var rows=new List<Entry>();
        string? actual=null;
        foreach(string folder in Directory.GetDirectories(cache.Root))
        {
            try
            {
                string result=Path.Combine(folder,"result.txt"),info=Path.Combine(folder,"install.json"),backup=Path.Combine(folder,"previous.exe");
                if(!File.Exists(result))continue;
                cache.ValidateStage(folder);
                RejectRedirected(info);RejectRedirected(result);
                if(new FileInfo(info).Length>150000||new FileInfo(result).Length>128)continue;
                var request=JsonSerializer.Deserialize<InstallRequest>(File.ReadAllText(info),Json);
                if(request?.Envelope==null||!string.Equals(request.Target,target,StringComparison.OrdinalIgnoreCase))continue;
                var payload=Verify(request.Envelope,repository,key);
                if(File.ReadAllText(result)!="Update auf "+payload.Version+" installiert.")continue;
                if(notice&&(DateTime.UtcNow-File.GetLastWriteTimeUtc(result)>TimeSpan.FromHours(24)))continue;
                string old="?";bool valid=false;
                if(!notice)try
                {
                    RejectRedirected(backup);
                    if(new FileInfo(backup).Length is >0 and <=536870912 && Hash(backup)==request.OldSha256)
                    {
                        var v=FileVersionInfo.GetVersionInfo(backup);
                        old=$"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}";
                        valid=true;
                    }
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){}
                actual??=Hash(target);
                rows.Add(new(folder,File.GetLastWriteTime(result),payload.Version,old,valid,actual.Equals(payload.Sha256,StringComparison.OrdinalIgnoreCase),request.Restore));
            }
            catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException or CryptographicException or ArgumentException){}
        }
        return rows.OrderByDescending(row=>row.Date).ToList();
    }

    internal static string? Notice(UpdateCache cache,string target,string repository,string? key=null)
    {
        var entry=History(cache,target,repository,key,true).FirstOrDefault();
        if(entry is not {Current:true}||File.Exists(Path.Combine(entry.Folder,"seen.txt")))return null;
        try{using var file=new FileStream(Path.Combine(entry.Folder,"seen.txt"),FileMode.CreateNew,FileAccess.Write,FileShare.None);}
        catch(IOException){return null;}
        return "Startwerk "+entry.Version+(entry.Restored?" wurde wiederhergestellt.":" wurde erfolgreich installiert.");
    }

    internal static async Task<string> PrepareRestore(Entry entry,string repo,UpdateCache cache,HttpClient? transport=null,string? key=null)
    {
        using var process=Process.GetCurrentProcess();
        string self=Environment.ProcessPath!;
        using var catalog=cache.OpenCatalog();
        var latest=History(cache,self,repo,key).FirstOrDefault();
        if(latest!=entry||!entry.Current||!entry.Available||Normalize(Version.Parse(entry.Previous))>=CurrentVersion)
            throw new IOException("Keine passende Vorgängerversion für diese Programmdatei.");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var owned=transport==null?CreateClient():null;
        using var response=await Fetch(transport??owned!,new Uri($"https://github.com/{repo}/releases/download/v{entry.Previous}/update.json"),timeout.Token);
        var signed=JsonSerializer.Deserialize<SignedUpdate>(await Limited(response,98304,timeout.Token),Json)??throw new IOException("Signatur fehlt.");
        var payload=Verify(signed,repo,key);
        if(payload.Version!=entry.Previous)throw new IOException("Die signierte Version passt nicht zur Sicherung.");
        using var prepared=new PreparedUpdate(new(signed,payload),entry.Folder,Path.Combine(entry.Folder,"previous.exe"));
        return PrepareInstallation(prepared,self,process.Id,process.StartTime.ToUniversalTime().Ticks,cache,key,true);
    }

    public static void BeginInstall(PreparedUpdate prepared)
    {
        var payload=Verify(prepared.Update.Envelope,prepared.Update.Payload.Repository);
        if(Normalize(Version.Parse(payload.Version))<=CurrentVersion)throw new IOException("Diese Update-Version ist nicht neuer als die installierte Version.");
        string self=Environment.ProcessPath??throw new IOException("Programmpfad fehlt.");
        if(Path.GetFileNameWithoutExtension(self).Equals("dotnet",StringComparison.OrdinalIgnoreCase))throw new IOException("Automatische Installation ist nur in der veröffentlichten EXE verfügbar.");
        using var process=Process.GetCurrentProcess();
        string request=PrepareInstallation(prepared,self,process.Id,process.StartTime.ToUniversalTime().Ticks,Cache);
        LaunchInstaller(request);
    }
    internal static void LaunchInstaller(string request)
    {
        string helper=Path.Combine(Path.GetDirectoryName(request)!,"updater.exe");
        var psi=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true};psi.ArgumentList.Add("--apply-update");psi.ArgumentList.Add(request);
        using var helperProcess=Process.Start(psi)??throw new IOException("Update-Hilfsprozess konnte nicht gestartet werden.");
    }
    internal static string PrepareInstallation(PreparedUpdate prepared,string self,int parentId,long parentTicks,UpdateCache cache,string? publicKey=null,bool restore=false)
    {
        var payload=Verify(prepared.Update.Envelope,prepared.Update.Payload.Repository,publicKey);
        if(payload!=prepared.Update.Payload)throw new IOException("Update-Angaben wurden verändert.");
        RejectRedirected(self);cache.ValidateStage(prepared.Directory);
        if(Path.GetFullPath(prepared.PayloadPath)!=Path.Combine(Path.GetFullPath(prepared.Directory),restore?"previous.exe":"payload.exe"))throw new IOException("Ungültiger Update-Dateipfad.");
        using var catalog=cache.OpenCatalog();
        string folder=cache.CreateInstallStage();
        // Installation uses its own stage: two copies of Startwerk can share one download.
        using(var input=new FileStream(prepared.PayloadPath,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            RejectRedirected(prepared.PayloadPath);
            if(input.Length!=payload.Size||!Convert.ToHexString(SHA256.HashData(input)).Equals(payload.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Update-Datei wurde nach dem Download verändert.");
            input.Position=0;using var output=new FileStream(Path.Combine(folder,"payload.exe"),FileMode.CreateNew,FileAccess.Write,FileShare.None);input.CopyTo(output);output.Flush(true);
        }
        File.Copy(self,Path.Combine(folder,"updater.exe"),false);
        string request=Path.Combine(folder,"install.json");
        cache.WriteText(folder,"install.json",JsonSerializer.Serialize(new InstallRequest(prepared.Update.Envelope,prepared.Update.Payload.Repository,Path.GetFullPath(self),Hash(self),parentId,parentTicks,restore),Json));
        return request;
    }
    public static void Apply(string requestPath,string? verificationKey=null)
        => ApplyUsingCache(requestPath,Cache,verificationKey);
    internal static void ApplyUsingCache(string requestPath,UpdateCache cache,string? verificationKey=null,Func<string,bool>? confirmRestore=null)
    {
        using var catalog=cache.OpenCatalog();
        string folder=Path.GetDirectoryName(Path.GetFullPath(requestPath))!;cache.ValidateStage(folder);
        using var installation=UpdateCache.OpenExclusive(Path.Combine(folder,"download.lock"));
        string self=Path.GetFullPath(Environment.ProcessPath!);
        if(self!=Path.Combine(folder,"updater.exe") || Path.GetFullPath(requestPath)!=Path.Combine(folder,"install.json"))throw new IOException("Ungültiger Update-Arbeitsordner.");
        var request=JsonSerializer.Deserialize<InstallRequest>(File.ReadAllText(requestPath),Json)??throw new IOException("Update-Auftrag fehlt.");
        var payload=Verify(request.Envelope,request.Repository,verificationKey);
        var desired=Normalize(Version.Parse(payload.Version));
        if(request.Restore?desired>=CurrentVersion||confirmRestore==null:desired<=CurrentVersion)throw new IOException("Veraltetes Update wurde gesperrt.");
        string target=Path.GetFullPath(request.Target);RejectRedirected(target);
        if(!Hash(self).Equals(request.OldSha256,StringComparison.OrdinalIgnoreCase)||!Hash(target).Equals(request.OldSha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Die bisherige Programmdatei hat sich geändert.");
        try
        {
            using var parent=Process.GetProcessById(request.ParentId);
            if(parent.StartTime.ToUniversalTime().Ticks!=request.ParentStartTicks || !string.Equals(parent.MainModule?.FileName,target,StringComparison.OrdinalIgnoreCase))throw new IOException("Update-Auftrag gehört nicht zur laufenden Startwerk-Version.");
            if(!parent.WaitForExit(90000))throw new IOException("Startwerk wurde noch nicht beendet. Es wurde nichts ersetzt.");
        }
        catch(ArgumentException) { /* Parent already exited. The executable hash is checked again below. */ }
        string source=Path.Combine(folder,"payload.exe");RejectRedirected(source);
        string temporary=Path.Combine(Path.GetDirectoryName(target)!,".Startwerk-"+Guid.NewGuid().ToString("N")+".exe"),backup=Path.Combine(folder,"previous.exe");
        bool replaced=false;
        try
        {
            using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(input.Length!=payload.Size || !Convert.ToHexString(SHA256.HashData(input)).Equals(payload.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Update-Datei wurde nach dem Download verändert.");
                input.Position=0;using var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None);input.CopyTo(output);output.Flush(true);
            }
            if(!Hash(target).Equals(request.OldSha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Programmdatei wurde während des Updates verändert.");
            if(request.Restore&&!confirmRestore!(payload.Version))
            {
                Process.Start(new ProcessStartInfo(target){UseShellExecute=true})?.Dispose();
                return;
            }
            if(request.Restore&&(Hash(target)!=request.OldSha256||!Hash(temporary).Equals(payload.Sha256,StringComparison.OrdinalIgnoreCase)))throw new IOException("Die Programmdateien wurden verändert.");
            File.Copy(target,backup,false);File.Replace(temporary,target,null);replaced=true;
            using var started=Process.Start(new ProcessStartInfo(target){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(target)!})??throw new IOException("Startwerk konnte nicht neu gestartet werden.");
            cache.WriteText(folder,"result.txt","Update auf "+payload.Version+" installiert.");
        }
        catch
        {
            if(replaced && File.Exists(backup))
            {
                if(File.Exists(temporary))File.Delete(temporary);File.Copy(backup,temporary,false);File.Replace(temporary,target,null);
            }
            throw;
        }
        finally {if(File.Exists(temporary))File.Delete(temporary);}
    }
    public static string Hash(string path){using var stream=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(stream));}
    internal static void RejectRedirected(string path)
    {
        string? item=Path.GetFullPath(path);while(item!=null){if((File.Exists(item)||Directory.Exists(item))&&(File.GetAttributes(item)&FileAttributes.ReparsePoint)!=0)throw new IOException("Umgeleiteter Update-Pfad ist nicht zulässig.");item=Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(item));}
    }
}

public sealed record UpdateCleanupResult(int RemovedDownloads,int TrimmedInstallations,int RemovedBackups,int Skipped)
{
    public bool Changed => RemovedDownloads+TrimmedInstallations+RemovedBackups>0;
    public bool Busy { get; init; }
}

internal sealed class UpdateCache(string root,Func<bool>? legacyProcessActive=null)
{
    internal string Root=>root;
    readonly string root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    readonly Func<bool> legacyActive=legacyProcessActive??OtherUpdateProcessRunning;
    static readonly HashSet<string> KnownFiles=new(StringComparer.OrdinalIgnoreCase)
    {"payload.exe","payload.partial","stage.json","stage.json.tmp","ready.json","ready.json.tmp","download.lock","use.lock","updater.exe","install.json","install.json.tmp","previous.exe","result.txt","result.txt.tmp","seen.txt"};
    sealed record StageInfo(string Kind);
    static bool IsSharingViolation(IOException ex) => (ex.HResult&0xffff) is 32 or 33;
    void EnsureRoot(){Updates.RejectRedirected(root);Directory.CreateDirectory(root);Updates.RejectRedirected(root);}
    internal static FileStream OpenExclusive(string path)
    {
        Updates.RejectRedirected(path);
        var stream=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        try{Updates.RejectRedirected(path);return stream;}catch{stream.Dispose();throw;}
    }
    internal FileStream OpenCatalog()
    {
        EnsureRoot();string path=Path.Combine(root,"cache.lock");Updates.RejectRedirected(path);
        // Shared across active operations; cleanup takes the same file exclusively.
        for(int attempt=0;;attempt++)
        {
            try{return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.ReadWrite);}
            catch(IOException ex)when(IsSharingViolation(ex)&&attempt<200){Thread.Sleep(25);}
        }
    }
    async Task<FileStream> OpenCatalogAsync(CancellationToken token)
    {
        EnsureRoot();string path=Path.Combine(root,"cache.lock");Updates.RejectRedirected(path);
        while(true){token.ThrowIfCancellationRequested();try{return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.ReadWrite);}catch(IOException ex)when(IsSharingViolation(ex)){await Task.Delay(50,token);}}
    }
    internal void ValidateStage(string folder)
    {
        folder=Path.GetFullPath(folder);
        if(!string.Equals(Path.GetDirectoryName(folder),root,StringComparison.OrdinalIgnoreCase)||!Guid.TryParseExact(Path.GetFileName(folder),"N",out _))throw new IOException("Ungültiger Update-Arbeitsordner.");
        Updates.RejectRedirected(folder);
    }
    void WriteStage(string folder,string kind)
        =>WriteText(folder,"stage.json",JsonSerializer.Serialize(new StageInfo(kind)));
    internal void WriteText(string folder,string name,string text)
    {
        ValidateStage(folder);
        if(name is not ("stage.json" or "ready.json" or "install.json" or "result.txt"))throw new IOException("Unbekannte Update-Metadatei.");
        string path=Path.Combine(folder,name),temp=path+".tmp";
        Updates.RejectRedirected(path);Updates.RejectRedirected(temp);
        // Never truncate an existing inode: a hard link must not redirect an elevated write.
        if(File.Exists(temp))File.Delete(temp);
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {output.Write(Encoding.UTF8.GetBytes(text));output.Flush(true);}
            File.Move(temp,path,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal string CreateInstallStage()
    {
        string folder=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);ValidateStage(folder);WriteStage(folder,"installation");return folder;
    }
    static async Task<bool> Matches(string path,UpdatePayload payload,CancellationToken token)
    {
        if(!File.Exists(path))return false;
        Updates.RejectRedirected(path);
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024,FileOptions.Asynchronous|FileOptions.SequentialScan);
        return input.Length==payload.Size&&input.ReadByte()==0x4d&&input.ReadByte()==0x5a&&await HashMatches(input,payload.Sha256,token);
    }
    static async Task<bool> HashMatches(FileStream input,string expected,CancellationToken token)
    {input.Position=0;return Convert.ToHexString(await SHA256.HashDataAsync(input,token)).Equals(expected,StringComparison.OrdinalIgnoreCase);}
    internal async Task<PreparedUpdate> Prepare(AvailableUpdate update,Action<string> log,Func<string,Task> transfer,CancellationToken token)
    {
        string identity=update.Payload.Repository.ToUpperInvariant()+"\n"+update.Payload.Version+"\n"+update.Payload.Sha256.ToUpperInvariant()+"\n"+update.Payload.Size;
        string folder=Path.Combine(root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..32].ToLowerInvariant());
        bool completed=false;
        try
        {
            using var catalog=await OpenCatalogAsync(token);
            Directory.CreateDirectory(folder);ValidateStage(folder);
            FileStream? download=null;bool waiting=false;int last=-1;
            while(download==null)
            {
                token.ThrowIfCancellationRequested();
                try{download=OpenExclusive(Path.Combine(folder,"download.lock"));}
                catch(IOException ex)when(IsSharingViolation(ex))
                {
                    if(!waiting){log("Dieses Update wird bereits geladen. Der gemeinsame Download wird verwendet.");waiting=true;}
                    string partial=Path.Combine(folder,"payload.partial");Updates.RejectRedirected(partial);
                    if(File.Exists(partial))
                    {
                        int percent=(int)Math.Min(100,new FileInfo(partial).Length*100/update.Payload.Size);
                        if(percent/10!=last){last=percent/10;log($"Gemeinsamer Update-Download: {percent} %");}
                    }
                    await Task.Delay(100,token);
                }
            }
            using(download)
            {
                string path=Path.Combine(folder,"payload.exe"),partial=Path.Combine(folder,"payload.partial"),ready=Path.Combine(folder,"ready.json");
                if(!await Matches(path,update.Payload,token))
                {
                    // A prepared download is leased until its consumer is done.
                    using(var mutation=OpenExclusive(Path.Combine(folder,"use.lock")))
                    {
                        WriteStage(folder,"download");
                        foreach(string old in new[]{path,partial,ready}){Updates.RejectRedirected(old);if(File.Exists(old))File.Delete(old);}
                        await transfer(partial);
                        token.ThrowIfCancellationRequested();
                        File.Move(partial,path);
                    }
                }
                else log("Bereits geladenes Update erneut geprüft. Kein weiterer Download erforderlich.");
                WriteText(folder,"ready.json",JsonSerializer.Serialize(update.Envelope));
                WriteStage(folder,"download");
                string leasePath=Path.Combine(folder,"use.lock");Updates.RejectRedirected(leasePath);
                var lease=new FileStream(leasePath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.ReadWrite);
                completed=true;return new(update,folder,path){Lease=lease};
            }
        }
        finally
        {
            if(!completed)
            {
                // Failed/cancelled owners leave only their own stage for safe cleanup.
                // A waiting caller's cancellation must never delete the owner's data.
                try{Cleanup(DateTimeOffset.UtcNow,folder);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
    internal UpdateCleanupResult Cleanup(DateTimeOffset now,string? onlyFolder=null)
    {
        if(!Directory.Exists(root))return new(0,0,0,0);
        EnsureRoot();FileStream catalog;
        try{catalog=OpenExclusive(Path.Combine(root,"cache.lock"));}catch(IOException ex)when(IsSharingViolation(ex)){return new(0,0,0,1){Busy=true};}
        using(catalog)
        {
            int downloads=0,trimmed=0,backups=0,skipped=0;bool busy=false;
            foreach(string folder in onlyFolder==null?Directory.GetDirectories(root):new[]{onlyFolder})
            {
                try
                {
                    ValidateStage(folder);if(!Directory.Exists(folder))continue;
                    if(Directory.GetDirectories(folder).Length!=0){skipped++;continue;}
                    var files=Directory.GetFiles(folder);
                    if(files.Any(p=>!KnownFiles.Contains(Path.GetFileName(p)))){skipped++;continue;}
                    foreach(string file in files)Updates.RejectRedirected(file);
                    // Probe every file before deleting anything. Legacy versions do not own cache locks.
                    var handles=new List<FileStream>();
                    try{foreach(string file in files)handles.Add(new FileStream(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None));}
                    finally{foreach(var handle in handles)handle.Dispose();}
                    string meta=Path.Combine(folder,"stage.json"),result=Path.Combine(folder,"result.txt");
                    if(File.Exists(meta)&&new FileInfo(meta).Length>256){skipped++;continue;}
                    string? kind=File.Exists(meta)?JsonSerializer.Deserialize<StageInfo>(File.ReadAllText(meta))?.Kind:null;
                    if(File.Exists(meta)&&kind is not ("download" or "installation")){skipped++;continue;}
                    bool install=File.Exists(Path.Combine(folder,"install.json"))||File.Exists(Path.Combine(folder,"previous.exe"))||kind=="installation";
                    DateTime latest=files.Length==0?Directory.GetLastWriteTimeUtc(folder):files.Max(File.GetLastWriteTimeUtc);
                    if(install)
                    {
                        // Failed installations retain all recovery evidence. Successful ones keep the backup for 30 days.
                        if(!File.Exists(result)||new FileInfo(result).Length>128||!Regex.IsMatch(File.ReadAllText(result),@"^Update auf [0-9]+\.[0-9]+\.[0-9]+ installiert\.$"))
                        {
                            if(File.Exists(Path.Combine(folder,"previous.exe"))||now-latest<TimeSpan.FromDays(1)||legacyActive()){skipped++;continue;}
                            foreach(string file in files)File.Delete(file);
                            Directory.Delete(folder,false);downloads++;continue;
                        }
                        var age=now-File.GetLastWriteTimeUtc(result);
                        if(kind!="installation"&&age<TimeSpan.FromHours(1)){skipped++;continue;}
                        if(age<TimeSpan.FromDays(30))
                        {
                            bool changed=false;foreach(string name in new[]{"payload.exe","payload.partial","updater.exe"}){string p=Path.Combine(folder,name);if(File.Exists(p)){File.Delete(p);changed=true;}}
                            if(changed)trimmed++;continue;
                        }
                    }
                    else if(kind=="download")
                    {
                        if(File.Exists(Path.Combine(folder,"ready.json"))&&File.Exists(Path.Combine(folder,"payload.exe"))&&now-File.GetLastWriteTimeUtc(meta)<TimeSpan.FromDays(7)){skipped++;continue;}
                    }
                    else
                    {
                        // Old unmarked stages are only removed after a day and with no other updater process running.
                        if(kind!=null||now-latest<TimeSpan.FromDays(1)||legacyActive()){skipped++;continue;}
                    }
                    foreach(string file in files)File.Delete(file);
                    Directory.Delete(folder,false);
                    if(install)backups++;else downloads++;
                }
                catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){skipped++;if(ex is IOException io&&IsSharingViolation(io))busy=true;}
            }
            return new(downloads,trimmed,backups,skipped){Busy=busy};
        }
    }
    static bool OtherUpdateProcessRunning()
    {
        foreach(string name in new[]{"Startwerk","updater"})foreach(var process in Process.GetProcessesByName(name))using(process){if(process.Id!=Environment.ProcessId)return true;}
        return false;
    }
}
