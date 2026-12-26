using System.IO;
using System.Net;
using System.Net.Http;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Startwerk;

internal record LibraryEntry(string Path,string Provider,string Version,string Details);
internal static class SmartLibrary
{
    internal static (string Provider,string Version) Identify(string name)
    {
        var n=Path.GetFileName(name).ToLowerInvariant();
        var build=Regex.Match(n,@"^(\d{5}\.\d+)\..*client[a-z]*\.iso$");
        if(build.Success)return("Windows","Build "+build.Groups[1].Value);
        foreach(var (id,pattern) in new[]{
            ("Mint",@"^linuxmint-(\d+(?:\.\d+)*?)-(cinnamon|mate|xfce)-64bit\.iso$"),
            ("Ubuntu",@"^ubuntu-(\d+\.\d+(?:\.\d+)?)-desktop-amd64\.iso$"),
            ("Debian",@"^debian-(\d+\.\d+(?:\.\d+)?)-amd64-netinst\.iso$"),
            ("Fedora",@"^fedora-workstation-live(?:-x86_64)?-(\d+)(?:[-.]|$)"),
            ("Windows",@"^win(?:dows)?[ _-]?(1[01](?:[ _-]\d{2}h\d)?)\b|^win(1[01]_\d{2}h\d)_")})
        {
            var match=Regex.Match(n,pattern);
            if(!match.Success)continue;
            string provider=id=="Mint"?match.Groups[2].Value switch{"mate"=>"MintMate","xfce"=>"MintXfce",_=>"Mint"}:id;
            return(provider,(match.Groups[1].Success?match.Groups[1]:match.Groups[2]).Value.ToUpperInvariant());
        }
        return(n.StartsWith("windows")?"Windows":"","");
    }
    static (string Provider,string Version) FromVolume(string path)
    {
        using var file=File.OpenRead(path);
        file.Position=32768;
        byte[] header=new byte[72];file.ReadExactly(header);
        if(Encoding.ASCII.GetString(header,1,5)!="CD001")return ("","");
        string label=Encoding.ASCII.GetString(header,40,32).TrimEnd('\0',' ');
        var mint=Regex.Match(label,@"^Linux Mint (\d+(?:\.\d+)?) (Cinnamon|MATE|Xfce) 64-bit$",RegexOptions.IgnoreCase);
        if(mint.Success)return Identify($"linuxmint-{mint.Groups[1].Value}-{mint.Groups[2].Value}-64bit.iso");
        if(Regex.IsMatch(label,@"^\d{5}_\d+$"))return ("","Build "+label.Replace('_','.'));
        return ("","");
    }
    internal static bool Newer(string local,string remote)
    {
        static Version? Parse(string s)=>Version.TryParse(s.Contains('.')?s:s+".0",out var v)?new Version(v.Major,v.Minor,Math.Max(v.Build,0),Math.Max(v.Revision,0)):null;
        return Parse(local) is {} a&&Parse(remote) is {} b&&b>a;
    }
    internal static async Task<List<LibraryEntry>> Scan(IEnumerable<string> paths,Func<string,CancellationToken,Task<IsoSource>> latest,Action<string> progress,CancellationToken token)
    {
        var results=new List<LibraryEntry>();
        var bySize=new Dictionary<long,List<string>>();
        foreach(var path in paths.Distinct(StringComparer.OrdinalIgnoreCase)){
            token.ThrowIfCancellationRequested();
            try{
                if(!path.EndsWith(".iso",StringComparison.OrdinalIgnoreCase))continue;
                Updates.RejectRedirected(path);
                IsoDownloads.ValidateIsoFile(path);
                var length=new FileInfo(path).Length;
                if(!bySize.TryGetValue(length,out var group))bySize[length]=group=[];
                group.Add(path);
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){results.Add(new(path,"","","Nicht lesbar oder ungültiges ISO"));}
        }
        var versions=new Dictionary<string,string>();
        var hashes=new Dictionary<string,int>();
        foreach(var group in bySize.Values)foreach(var path in group){
            token.ThrowIfCancellationRequested();
            var (provider,version)=Identify(path);
            var info=new List<string>();
            if(version==""){
                try{
                    var volume=FromVolume(path);
                    if(volume.Version!=""){version=volume.Version;if(volume.Provider!="")provider=volume.Provider;info.Add("Aus ISO-Kennung");}
                }catch(IOException){info.Add("Kennung nicht lesbar");}
            }
            if(group.Count>1){
                progress("Vergleiche SHA-256 · "+System.IO.Path.GetFileName(path));
                try{
                    await using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1048576,true);
                    var digest=Convert.ToHexString(await SHA256.HashDataAsync(file,token));
                    if(hashes.TryGetValue(digest,out int first)){
                        string label="Duplikatgruppe "+(first+1);
                        if(!results[first].Details.Contains(label))results[first]=results[first] with{Details=results[first].Details+" · "+label};
                        info.Add(label);
                    }else hashes[digest]=results.Count;
                }catch(Exception e) when(e is IOException or UnauthorizedAccessException){info.Add("Vergleich nicht möglich");}
            }
            if(provider is "" or "Windows")info.Add("Keine automatische Versionsquelle");
            else{
                if(!versions.ContainsKey(provider)){
                    progress("Suche aktuelle Ausgabe · "+provider);
                    try{versions[provider]=(await latest(provider,token)).Version;}
                    catch(Exception) when(!token.IsCancellationRequested){versions[provider]="";}
                }
                string remote=versions[provider];
                info.Add(remote.Length==0?"Versionssuche fehlgeschlagen":Newer(version,remote)?"Neu verfügbar: "+remote:"Beim Anbieter: "+remote);
            }
            results.Add(new(path,provider,version,string.Join(" · ",info)));
        }
        token.ThrowIfCancellationRequested();
        return results;
    }
}

internal static class MirrorChoice
{
    const int Sample=256*1024;
    internal static Uri[] Candidates(IsoSource s)
    {
        if(s.Sha256?.Length!=64||!s.Sha256.All(Uri.IsHexDigit)||!IsoDownloads.TrustedUri(s.Provider,s.Url)||
           !Regex.IsMatch(s.FileName,@"^[a-zA-Z0-9._-]+\.iso$")||s.Url.Segments.Last()!=s.FileName)return [];
        string? alt=s.Provider switch {
            "Mint" or "MintMate" or "MintXfce" when Regex.IsMatch(s.Version,@"^\d+(\.\d+)*$")=>"https://mirrors.kernel.org/linuxmint/stable/"+s.Version+"/"+s.FileName,
            "Debian"=>"https://ftp.acc.umu.se/debian-cd/current/amd64/iso-cd/"+s.FileName,
            _=>null};
        if(alt==null||!IsoDownloads.TrustedUri(s.Provider,new Uri(alt)))return [];
        return [s.Url,new Uri(alt)];
    }
    internal static async Task<IsoSource> Best(IsoSource source,Action<string> log,CancellationToken token,HttpClient? transport=null)
    {
        token.ThrowIfCancellationRequested();
        var urls=Candidates(source);
        if(urls.Length<2)return source;
        using var owned=transport==null?IsoDownloads.CreateClient():null;
        var client=transport??owned!;
        async Task<double> Measure(Uri url){
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(7));
            try{
                var clock=Stopwatch.StartNew();
                for(int i=0;i<5;i++){
                    if(!IsoDownloads.TrustedUri(source.Provider,url))break;
                    using var request=new HttpRequestMessage(HttpMethod.Get,url);
                    request.Headers.Range=new(0,Sample-1);
                    using var reply=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
                    if((int)reply.StatusCode is 301 or 302 or 303 or 307 or 308 &&reply.Headers.Location is {} next){url=new Uri(url,next);continue;}
                    var range=reply.Content.Headers.ContentRange;
                    if(reply.StatusCode!=HttpStatusCode.PartialContent||range?.Unit!="bytes"||range.From!=0||range.To!=Sample-1||
                        range.Length is not (>Sample and <=IsoDownloads.MaximumSize)||source.Size!=null&&source.Size!=range.Length)break;
                    var buffer=new byte[Sample];
                    using var stream=await reply.Content.ReadAsStreamAsync(timeout.Token);
                    await stream.ReadExactlyAsync(buffer,timeout.Token);
                    string descriptor=Encoding.ASCII.GetString(buffer,32768,32768);
                    if(!descriptor.Contains("CD001")&&!descriptor.Contains("NSR02")&&!descriptor.Contains("NSR03"))break;
                    return Sample/1048576d/Math.Max(.001,clock.Elapsed.TotalSeconds);
                }
            }catch(Exception e) when(e is HttpRequestException or IOException or OperationCanceledException){}
            return 0;
        }
        var rates=await Task.WhenAll(urls.Select(Measure));
        token.ThrowIfCancellationRequested();
        for(int i=0;i<urls.Length;i++)log(urls[i].Host+" · "+(rates[i]>0?$"{rates[i]:F2} MiB/s":"keine gültige Messung"));
        if(rates.Max()==0){log("Keine Vergleichswerte. Originalquelle wird verwendet.");return source;}
        var fastest=urls[Array.IndexOf(rates,rates.Max())];
        log("Schnellste gültige Stichprobe: "+fastest.Host+" · SHA-256 wird nach dem Download geprüft.");
        return source with{Url=fastest};
    }
}
