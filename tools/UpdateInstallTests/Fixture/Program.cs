using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Startwerk;

string root=Environment.GetEnvironmentVariable("STARTWERK_INSTALL_FIXTURE")??throw new IOException("Fixture root missing.");
if(!Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)||!File.Exists(Path.Combine(root,"fixture.marker")))throw new IOException("Not an isolated fixture directory.");
var cache=new UpdateCache(Path.Combine(root,"Updates"));
string key=File.ReadAllText(Path.Combine(root,"public.pem"));
if(args.Length==2&&args[0]=="--apply-update"){Updates.ApplyUsingCache(args[1],cache,key);return;}
if(Assembly.GetExecutingAssembly().GetName().Version!.Major>=2)
{
    File.WriteAllText(Path.Combine(root,"restarted.json"),JsonSerializer.Serialize(new{Version=Updates.VersionText,ProcessId=Environment.ProcessId,Path=Environment.ProcessPath}));return;
}
var update=JsonSerializer.Deserialize<AvailableUpdate>(File.ReadAllText(Path.Combine(root,"update.json")))!;
using var client=new HttpClient(new FixtureDownload(File.ReadAllBytes(Path.Combine(root,"new.exe"))));
using var prepared=await Updates.DownloadUsingCache(update,_=>{},cache,transport:client,publicKey:key);
using var parent=Process.GetCurrentProcess();
string request=Updates.PrepareInstallation(prepared,Environment.ProcessPath!,parent.Id,parent.StartTime.ToUniversalTime().Ticks,cache,key);
string helper=Path.Combine(Path.GetDirectoryName(request)!,"updater.exe");
var start=new ProcessStartInfo(helper){UseShellExecute=false,CreateNoWindow=true};start.ArgumentList.Add("--apply-update");start.ArgumentList.Add(request);
using var installer=Process.Start(start)??throw new IOException("Installer did not start.");
File.WriteAllText(Path.Combine(root,"launch.json"),JsonSerializer.Serialize(new{Request=request,ParentId=parent.Id,InstallerId=installer.Id}));
// Ensure Apply encounters a real, still-running parent and waits for it.
await Task.Delay(1500);

sealed class FixtureDownload(byte[] bytes):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        =>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});
}
