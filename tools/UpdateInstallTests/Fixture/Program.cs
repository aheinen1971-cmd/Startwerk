using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Startwerk;

string root=Environment.GetEnvironmentVariable("STARTWERK_INSTALL_FIXTURE")??throw new IOException("Fixture root missing.");
if(!Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!File.Exists(Path.Combine(root,"fixture.marker")))throw new IOException("Not an isolated fixture directory.");
void Signal(string file,string value)
{
    File.WriteAllText(file+".tmp",value);
    File.Move(file+".tmp",file);
}
var cache=new UpdateCache(Path.Combine(root,"Updates"));
string key=File.ReadAllText(Path.Combine(root,"public.pem"));
if(args.Length==2&&args[0]=="--apply-update")
{
    Updates.ApplyUsingCache(args[1],cache,key,v=>v=="1.0.0"&&File.Exists(Path.Combine(root,"allow")));
    return;
}
if(File.Exists(Path.Combine(root,"restore.json")))
{
    if(Updates.VersionText=="1.0.0")
    {
        Signal(Path.Combine(root,"restored"),Updates.VersionText);return;
    }
    if(args.Contains("--restore"))
    {
        var entry=Updates.History(cache,Environment.ProcessPath!,"fixture/Startwerk",key).Single();
        using var fake=new HttpClient(new FixtureDownload(File.ReadAllBytes(Path.Combine(root,"restore.json"))));
        try
        {
            string path=await Updates.PrepareRestore(entry,"fixture/Startwerk",cache,fake,key);
            Updates.LaunchInstaller(path);
        }
        catch(IOException){Environment.ExitCode=12;}
        return;
    }
    Signal(Path.Combine(root,"declined"),Updates.VersionText);return;
}
if(Assembly.GetExecutingAssembly().GetName().Version!.Major>=2)
{
    Signal(Path.Combine(root,"restarted.json"),JsonSerializer.Serialize(new{Version=Updates.VersionText,ProcessId=Environment.ProcessId,Path=Environment.ProcessPath}));return;
}
var update=JsonSerializer.Deserialize<AvailableUpdate>(File.ReadAllText(Path.Combine(root,"update.json")))!;
using var client=new HttpClient(new FixtureDownload(File.ReadAllBytes(Path.Combine(root,"new.exe"))));
using var prepared=await Updates.DownloadUsingCache(update,_=>{},cache,transport:client,publicKey:key);
using var parent=Process.GetCurrentProcess();
string request=Updates.PrepareInstallation(prepared,Environment.ProcessPath!,parent.Id,parent.StartTime.ToUniversalTime().Ticks,cache,key);
string helper=Path.Combine(Path.GetDirectoryName(request)!,"updater.exe");
var start=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add("--apply-update");start.ArgumentList.Add(request);
using var installer=Process.Start(start)??throw new IOException("Installer did not start.");
Signal(Path.Combine(root,"launch.json"),JsonSerializer.Serialize(new{Request=request,ParentId=parent.Id,InstallerId=installer.Id}));
// Ensure Apply encounters a real, still-running parent and waits for it.
await Task.Delay(1500);

sealed class FixtureDownload(byte[] bytes):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        =>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});
}
