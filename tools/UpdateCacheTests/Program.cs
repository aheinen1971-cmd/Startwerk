using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Startwerk;

if(args.Length==2&&args[0]=="--child")
{
    string childHome=args[1];string childKey=File.ReadAllText(Path.Combine(childHome,"public.pem"));
    var update=JsonSerializer.Deserialize<AvailableUpdate>(File.ReadAllText(Path.Combine(childHome,"update.json")))!;
    File.WriteAllText(Path.Combine(childHome,Environment.ProcessId+".started"),"");
    while(!File.Exists(Path.Combine(childHome,"go")))await Task.Delay(20);
    using var client=new HttpClient(new BodyHandler(File.ReadAllBytes(Path.Combine(childHome,"body.exe")),20,Path.Combine(childHome,"requests")));
    using var prepared=await Updates.DownloadUsingCache(update,_=>{},new(Path.Combine(childHome,"Updates")),transport:client,publicKey:childKey);
    File.WriteAllText(Path.Combine(childHome,Environment.ProcessId+".ready"),prepared.PayloadPath);
    return;
}
int passed=0;
void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);passed++;}
async Task Reject(Func<Task> action,string label){bool rejected=false;try{await action();}catch(Exception ex)when(ex is IOException or HttpRequestException or OperationCanceledException){rejected=true;}Check(rejected,label);}
string home=Path.Combine(Path.GetTempPath(),"Startwerk-UpdateCacheTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(home);
using var signer=RSA.Create(2048);string key=signer.ExportSubjectPublicKeyInfoPem();
byte[] body=RandomNumberGenerator.GetBytes(32*1024);body[0]=0x4d;body[1]=0x5a;
AvailableUpdate Release(string version="2.0.0",string repo="sample/Startwerk",string notes="Cache test",byte[]? content=null)
{
    content??=body;
    var payload=new UpdatePayload(repo,version,"v"+version,"Startwerk.exe",Convert.ToHexString(SHA256.HashData(content)),content.Length,notes);
    byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(payload);
    return new(new(Convert.ToBase64String(bytes),Convert.ToBase64String(signer.SignData(bytes,HashAlgorithmName.SHA256,RSASignaturePadding.Pss))),payload);
}
UpdateCache Store(string name)=>new(Path.Combine(home,name,"Updates"));
Task<PreparedUpdate> Fetch(UpdateCache store,AvailableUpdate release,HttpClient client,CancellationToken token=default)=>Updates.DownloadUsingCache(release,_=>{},store,token,client,key);
async Task Wait(Func<bool> condition){using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));while(!condition()){await Task.Delay(25,stop.Token);}}
string Stage(string root,string kind="download")
{
    string folder=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder,"stage.json"),JsonSerializer.Serialize(new{Kind=kind}));return folder;
}
try
{
    var shared=Store("parallel");var release=Release();var handler=new BodyHandler(body,10);using var client=new HttpClient(handler);
    var tasks=Enumerable.Range(0,20).Select(_=>Fetch(shared,release,client)).ToArray();
    var prepared=await Task.WhenAll(tasks);
    Check(handler.Requests==1&&prepared.Select(p=>p.Directory).Distinct().Count()==1,"20 concurrent background/manual callers share exactly one transfer and one stage");
    Check(prepared.All(p=>File.ReadAllBytes(p.PayloadPath).AsSpan().SequenceEqual(body)),"all callers receive the complete verified bytes");
    foreach(var item in prepared)item.Dispose();
    using(var again=await Fetch(shared,Release(notes:"Updated release notes"),client))Check(handler.Requests==1&&again.Update.Payload.Notes=="Updated release notes","completed download reused with latest signed release notes");
    using(var different=await Fetch(shared,Release(repo:"other/Startwerk"),client))Check(handler.Requests==2,"different repositories never share a stage even for identical bytes");
    string payload=prepared[0].PayloadPath;var corrupt=body.ToArray();corrupt[300]^=1;File.WriteAllBytes(payload,corrupt);
    using(var repaired=await Fetch(shared,release,client))Check(handler.Requests==3&&File.ReadAllBytes(repaired.PayloadPath).AsSpan().SequenceEqual(body),"modified cached EXE is detected and fetched again");

    var waiting=Store("waiter");var waitingHandler=new BodyHandler(body,15);using var waitingClient=new HttpClient(waitingHandler);
    var owner=Fetch(waiting,release,waitingClient);await Wait(()=>waitingHandler.Requests==1);
    using(var stop=new CancellationTokenSource())
    {
        var waiter=Fetch(waiting,release,waitingClient,stop.Token);stop.Cancel();
        await Reject(async()=>{using var unused=await waiter;},"cancelling a waiting caller does not cancel the shared owner");
    }
    using(var completed=await owner)Check(waitingHandler.Requests==1&&File.Exists(completed.PayloadPath),"owner finishes after waiter cancellation without a second HTTP request");

    string failedRoot=Path.Combine(home,"failed","Updates");var failed=new UpdateCache(failedRoot);
    using(var stop=new CancellationTokenSource())using(var slowClient=new HttpClient(new BodyHandler(body,50)))
    {
        var pending=Fetch(failed,release,slowClient,stop.Token);
        await Wait(()=>Directory.Exists(failedRoot)&&Directory.GetFiles(failedRoot,"payload.partial",SearchOption.AllDirectories).Length>0);
        await Task.Delay(100);
        Check(failed.Cleanup(DateTimeOffset.UtcNow).RemovedDownloads==0,"cleanup leaves a currently writing download intact");
        stop.Cancel();await Reject(async()=>{using var unused=await pending;},"owner cancellation is observed during streaming");
        Check(Directory.GetDirectories(failedRoot).Length==0,"cancelled partial download and its stage are removed immediately");
    }
    using(var bad=new HttpClient(new BodyHandler(corrupt)))await Reject(async()=>{using var unused=await Fetch(failed,release,bad);},"wrong SHA-256 is rejected");
    Check(Directory.GetDirectories(failedRoot).Length==0,"checksum failure leaves no stage or partial file");
    using(var shortClient=new HttpClient(new BodyHandler(body[..2048],declared:body.Length)))await Reject(async()=>{using var unused=await Fetch(failed,release,shortClient);},"truncated stream with misleading correct Content-Length is rejected");
    Check(Directory.GetDirectories(failedRoot).Length==0,"truncation is cleaned automatically");
    using(var broken=new HttpClient(new BodyHandler(body,status:HttpStatusCode.ServiceUnavailable)))await Reject(async()=>{using var unused=await Fetch(failed,release,broken);},"HTTP failure is reported");
    Check(Directory.GetDirectories(failedRoot).Length==0,"HTTP failure is cleaned automatically");
    using(var retried=await Fetch(failed,release,client))Check(File.ReadAllBytes(retried.PayloadPath).AsSpan().SequenceEqual(body),"retry after interruption succeeds with the original signed payload");

    string cleanRoot=Path.Combine(home,"cleanup","Updates");Directory.CreateDirectory(cleanRoot);bool legacyActive=false;var cleaner=new UpdateCache(cleanRoot,()=>legacyActive);var now=DateTimeOffset.UtcNow;
    string orphan=Stage(cleanRoot);File.WriteAllBytes(Path.Combine(orphan,"payload.partial"),body[..2048]);
    Check(cleaner.Cleanup(now).RemovedDownloads==1&&!Directory.Exists(orphan),"next startup removes an orphaned partial left by a crashed process");
    using(var leased=await Fetch(cleaner,release,client))
    {
        Check(cleaner.Cleanup(now.AddDays(8)).RemovedDownloads==0&&File.Exists(leased.PayloadPath),"old prepared download remains protected while any consumer holds its lease");
        string directory=leased.Directory;leased.Dispose();
        Check(cleaner.Cleanup(now.AddDays(8)).RemovedDownloads==1&&!Directory.Exists(directory),"unused verified downloads expire after seven days");
    }
    string legacy=Path.Combine(cleanRoot,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(legacy);string oldFile=Path.Combine(legacy,"payload.exe");File.WriteAllBytes(oldFile,body[..1024]);File.SetLastWriteTimeUtc(oldFile,now.AddDays(-2).UtcDateTime);
    legacyActive=true;Check(cleaner.Cleanup(now).RemovedDownloads==0&&Directory.Exists(legacy),"unmarked legacy stages are preserved while another old updater may still use them");legacyActive=false;
    Check(cleaner.Cleanup(now).RemovedDownloads==1&&!Directory.Exists(legacy),"old incomplete folders from 0.7.0 and 0.7.1 are also cleaned");
    string locked=Stage(cleanRoot);string lockedFile=Path.Combine(locked,"payload.partial");File.WriteAllBytes(lockedFile,body);
    using(var held=new FileStream(lockedFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None))Check(cleaner.Cleanup(now).RemovedDownloads==0&&Directory.Exists(locked),"locked files cause cleanup to defer the complete stage");
    Check(cleaner.Cleanup(now).RemovedDownloads==1,"deferred cleanup succeeds after the file lock is released");
    string unknown=Stage(cleanRoot);File.WriteAllText(Path.Combine(unknown,"user-data.txt"),"keep");File.WriteAllBytes(Path.Combine(unknown,"payload.partial"),body);
    string unrelated=Path.Combine(cleanRoot,"not-a-stage");Directory.CreateDirectory(unrelated);File.WriteAllText(Path.Combine(unrelated,"payload.partial"),"keep");
    cleaner.Cleanup(now.AddDays(100));Check(File.Exists(Path.Combine(unknown,"user-data.txt"))&&File.Exists(Path.Combine(unknown,"payload.partial"))&&File.Exists(Path.Combine(unrelated,"payload.partial")),"unknown files and non-GUID folders are never removed");
    string outside=Path.Combine(home,"outside");Directory.CreateDirectory(outside);File.WriteAllText(Path.Combine(outside,"payload.partial"),"outside guard");
    cleaner.Cleanup(now.AddDays(100),outside);Check(File.ReadAllText(Path.Combine(outside,"payload.partial"))=="outside guard","cleanup refuses a directory outside its exact cache root");
    string junction=Path.Combine(cleanRoot,Guid.NewGuid().ToString("N"));
    var linkInfo=new ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
    foreach(var arg in new[]{"/c","mklink","/J",junction,outside})linkInfo.ArgumentList.Add(arg);
    using(var linkProcess=Process.Start(linkInfo)!){await linkProcess.WaitForExitAsync();if(linkProcess.ExitCode!=0)throw new Exception("Could not create junction fixture: "+await linkProcess.StandardError.ReadToEndAsync());}
    cleaner.Cleanup(now.AddDays(100));Check(File.ReadAllText(Path.Combine(outside,"payload.partial"))=="outside guard"&&Directory.Exists(junction),"junctions cannot redirect cleanup outside the cache");Directory.Delete(junction,false);
    string fileLinkStage=Stage(cleanRoot);string fileLink=Path.Combine(fileLinkStage,"payload.partial");
    // A directory junction using a file's recognized name is also excluded before deletion.
    var linkInfo2=new ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var arg in new[]{"/c","mklink","/J",fileLink,outside})linkInfo2.ArgumentList.Add(arg);
    using(var child=Process.Start(linkInfo2)!){await child.WaitForExitAsync();if(child.ExitCode!=0)throw new Exception("Could not create nested junction fixture.");}
    cleaner.Cleanup(now.AddDays(100));Check(Directory.Exists(fileLink)&&File.Exists(Path.Combine(outside,"payload.partial")),"nested redirected entries are preserved rather than traversed");Directory.Delete(fileLink,false);

    string installed=Stage(cleanRoot,"installation");foreach(string name in new[]{"payload.exe","updater.exe","previous.exe","install.json"})File.WriteAllBytes(Path.Combine(installed,name),body);
    string result=Path.Combine(installed,"result.txt");File.WriteAllText(result,"Update auf 2.0.0 installiert.");File.SetLastWriteTimeUtc(result,now.AddHours(-2).UtcDateTime);
    var trimmed=cleaner.Cleanup(now);Check(trimmed.TrimmedInstallations==1&&!File.Exists(Path.Combine(installed,"payload.exe"))&&!File.Exists(Path.Combine(installed,"updater.exe"))&&File.Exists(Path.Combine(installed,"previous.exe")),"successful installs discard redundant payload/helper but retain rollback backup");
    Check(cleaner.Cleanup(now.AddDays(29)).RemovedBackups==0&&File.Exists(Path.Combine(installed,"previous.exe")),"rollback backup remains available throughout its 30-day retention");
    Check(cleaner.Cleanup(now.AddDays(31)).RemovedBackups==1&&!Directory.Exists(installed),"completed installation backup expires after 30 days");
    string unsuccessful=Stage(cleanRoot,"installation");File.WriteAllBytes(Path.Combine(unsuccessful,"previous.exe"),body);File.WriteAllText(Path.Combine(unsuccessful,"install.json"),"{}");
    cleaner.Cleanup(now.AddDays(100));Check(File.Exists(Path.Combine(unsuccessful,"previous.exe")),"failed-install recovery backup is never treated as a disposable partial download");
    string abandoned=Stage(cleanRoot,"installation");File.WriteAllBytes(Path.Combine(abandoned,"payload.exe"),body);foreach(string p in Directory.GetFiles(abandoned))File.SetLastWriteTimeUtc(p,now.AddDays(-2).UtcDateTime);
    cleaner.Cleanup(now);Check(!Directory.Exists(abandoned),"abandoned pre-install stage without rollback data is removed after one day");
    string oversized=Stage(cleanRoot);File.WriteAllText(Path.Combine(oversized,"stage.json"),new string('x',1024));File.WriteAllBytes(Path.Combine(oversized,"payload.partial"),body);
    cleaner.Cleanup(now.AddDays(100));Check(File.Exists(Path.Combine(oversized,"payload.partial")),"oversized or unrecognized metadata is not trusted for deletion");
    string unknownMetadata=Stage(cleanRoot);File.WriteAllText(Path.Combine(unknownMetadata,"stage.json"),"{}");File.WriteAllBytes(Path.Combine(unknownMetadata,"payload.partial"),body);
    cleaner.Cleanup(now.AddDays(100));Check(File.Exists(Path.Combine(unknownMetadata,"payload.partial")),"unknown metadata schema is preserved instead of mistaken for a legacy download");
    string hardLinkStage=Stage(cleanRoot);string hardLinkGuard=Path.Combine(home,"outside","hardlink-guard.txt");File.WriteAllText(hardLinkGuard,"keep outside bytes");
    File.Delete(Path.Combine(hardLinkStage,"stage.json"));
    foreach(string name in new[]{"stage.json","stage.json.tmp"})
    {
        var link=new ProcessStartInfo("cmd.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string arg in new[]{"/c","mklink","/H",Path.Combine(hardLinkStage,name),hardLinkGuard})link.ArgumentList.Add(arg);
        using var child=Process.Start(link)!;await child.WaitForExitAsync();if(child.ExitCode!=0)throw new Exception("Hard-link fixture creation failed.");
    }
    cleaner.WriteText(hardLinkStage,"stage.json",JsonSerializer.Serialize(new{Kind="download"}));
    Check(File.ReadAllText(hardLinkGuard)=="keep outside bytes"&&File.ReadAllText(Path.Combine(hardLinkStage,"stage.json")).Contains("download"),"atomic metadata replacement cannot overwrite an external hard-link target");
    using(var catalog=cleaner.OpenCatalog())Check(cleaner.Cleanup(now).Busy,"active installation/catalog lock requests a later cleanup retry");

    var installStore=Store("prepare");using(var ready=await Fetch(installStore,release,client))
    {
        string target1=Path.Combine(home,"old-one.exe"),target2=Path.Combine(home,"old-two.exe");File.Copy(Environment.ProcessPath!,target1);File.Copy(Environment.ProcessPath!,target2);
        string request1=Updates.PrepareInstallation(ready,target1,int.MaxValue,0,installStore,key),request2=Updates.PrepareInstallation(ready,target2,int.MaxValue,0,installStore,key);
        Check(Path.GetDirectoryName(request1)!=Path.GetDirectoryName(request2)&&Path.GetDirectoryName(request1)!=ready.Directory,"different consumers receive separate installation stages from the shared download");
        var request=JsonSerializer.Deserialize<InstallRequest>(File.ReadAllText(request1))!;
        Check(request.Target==target1&&request.OldSha256==Updates.Hash(target1)&&File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(request1)!,"payload.exe")).AsSpan().SequenceEqual(body),"installation stage preserves target identity, old hash and verified payload");
    }

    string processes=Path.Combine(home,"cross-process");Directory.CreateDirectory(processes);Directory.CreateDirectory(Path.Combine(processes,"requests"));File.WriteAllText(Path.Combine(processes,"public.pem"),key);File.WriteAllText(Path.Combine(processes,"update.json"),JsonSerializer.Serialize(release));File.WriteAllBytes(Path.Combine(processes,"body.exe"),body);
    Process StartChild(){var psi=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};psi.ArgumentList.Add("--child");psi.ArgumentList.Add(processes);return Process.Start(psi)!;}
    using(var first=StartChild())using(var second=StartChild())
    {
        await Wait(()=>Directory.GetFiles(processes,"*.started").Length==2);File.WriteAllText(Path.Combine(processes,"go"),"");
        await Task.WhenAll(first.WaitForExitAsync(),second.WaitForExitAsync());
        Check(first.ExitCode==0&&second.ExitCode==0,"independent process callers both complete successfully");
        Check(Directory.GetFiles(Path.Combine(processes,"requests")).Length==1&&Directory.GetFiles(processes,"*.ready").Select(File.ReadAllText).Distinct().Count()==1,"two independent Startwerk processes share one transfer and one verified cached EXE");
    }
    Console.WriteLine($"{passed} cache, concurrency, cancellation and cleanup checks passed. Test root: {home}");
}
finally { /* Keep small isolated fixtures as audit evidence; no user cache is touched. */ }

sealed class BodyHandler(byte[] body,int delay=0,string? requestsFolder=null,long? declared=null,HttpStatusCode status=HttpStatusCode.OK):HttpMessageHandler
{
    int requests;public int Requests=>Volatile.Read(ref requests);
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        Interlocked.Increment(ref requests);if(requestsFolder!=null)File.WriteAllText(Path.Combine(requestsFolder,Guid.NewGuid()+".get"),request.RequestUri!.ToString());
        var content=new StreamContent(new SlowBody(body,delay));content.Headers.ContentLength=declared??body.Length;
        return Task.FromResult(new HttpResponseMessage(status){Content=content});
    }
}
sealed class SlowBody(byte[] body,int delay):MemoryStream(body,false)
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken token=default)
    {if(delay>0)await Task.Delay(delay,token);return await base.ReadAsync(buffer[..Math.Min(buffer.Length,1024)],token);}
}
