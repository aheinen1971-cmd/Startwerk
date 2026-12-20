using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Startwerk;

string? repo=AppContext.BaseDirectory;
while(repo!=null&&!File.Exists(Path.Combine(repo,"Startwerk.csproj")))repo=Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(repo));
if(repo==null)throw new IOException("Source root missing.");
string root=Path.Combine(Path.GetTempPath(),"Startwerk-UpdateInstallTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
string project=Path.Combine(repo,"tools","UpdateInstallTests","Fixture","Fixture.csproj");
async Task<string> Build(string version)
{
    string output=Path.Combine(root,"Build-"+version);
    var psi=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
    foreach(string arg in new[]{"publish",project,"-c","Release","-r","win-x64","--self-contained","false","-p:PublishSingleFile=true","-p:Version="+version,"-p:DebugType=None","-o",output,"--nologo"})psi.ArgumentList.Add(arg);
    using var process=Process.Start(psi)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
    using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));await process.WaitForExitAsync(timeout.Token);
    if(process.ExitCode!=0)throw new Exception(await stdout+await stderr);
    return Path.Combine(output,"Fixture.exe");
}
Console.WriteLine("Building isolated old/new single-file restart fixtures.");
string old=await Build("1.0.0"),updated=await Build("2.0.0");
byte[] updatedBytes=File.ReadAllBytes(updated);string newHash=Updates.Hash(updated),oldHash=Updates.Hash(old);
int passed=0;void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);passed++;}
async Task Wait(Func<bool> ready){using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(30));while(!ready())await Task.Delay(25,stop.Token);}
for(int iteration=1;iteration<=3;iteration++)
{
    string home=Path.Combine(root,"Case-"+iteration);Directory.CreateDirectory(home);File.WriteAllText(Path.Combine(home,"fixture.marker"),"");
    using var rsa=RSA.Create(2048);File.WriteAllText(Path.Combine(home,"public.pem"),rsa.ExportSubjectPublicKeyInfoPem());
    var payload=new UpdatePayload("fixture/Startwerk","2.0.0","v2.0.0","Startwerk.exe",newHash,updatedBytes.Length,"Isolated installation and restart fixture");
    byte[] body=JsonSerializer.SerializeToUtf8Bytes(payload);var envelope=new SignedUpdate(Convert.ToBase64String(body),Convert.ToBase64String(rsa.SignData(body,HashAlgorithmName.SHA256,RSASignaturePadding.Pss)));
    File.WriteAllText(Path.Combine(home,"update.json"),JsonSerializer.Serialize(new AvailableUpdate(envelope,payload)));File.Copy(updated,Path.Combine(home,"new.exe"));
    string program=Path.Combine(home,"Programm");Directory.CreateDirectory(program);string target=Path.Combine(program,"Startwerk.exe");File.Copy(old,target);
    var psi=new ProcessStartInfo(target){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};psi.Environment["STARTWERK_INSTALL_FIXTURE"]=home;
    using var process=Process.Start(psi)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
    await Wait(()=>File.Exists(Path.Combine(home,"launch.json")));
    using var launched=JsonDocument.Parse(File.ReadAllText(Path.Combine(home,"launch.json")));string request=launched.RootElement.GetProperty("Request").GetString()!;
    var cache=new UpdateCache(Path.Combine(home,"Updates"));
    await Wait(()=>cache.Cleanup(DateTimeOffset.UtcNow).Busy);
    Check(Updates.Hash(target)==oldHash,"run "+iteration+": running parent is not replaced until it exits; cleanup skips active installer");
    using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30)))await process.WaitForExitAsync(timeout.Token);
    if(process.ExitCode!=0)throw new Exception(await stdout+await stderr);
    string stage=Path.GetDirectoryName(request)!;
    await Wait(()=>File.Exists(Path.Combine(home,"restarted.json"))&&File.Exists(Path.Combine(stage,"result.txt")));
    using var restarted=JsonDocument.Parse(File.ReadAllText(Path.Combine(home,"restarted.json")));
    Check(restarted.RootElement.GetProperty("Version").GetString()=="2.0.0"&&restarted.RootElement.GetProperty("Path").GetString()==target&&restarted.RootElement.GetProperty("ProcessId").GetInt32()!=process.Id,"run "+iteration+": updated single-file EXE really restarts at the original target path");
    Check(Updates.Hash(target)==newHash&&Updates.Hash(Path.Combine(stage,"previous.exe"))==oldHash,"run "+iteration+": installed bytes and rollback backup match their signed/original hashes");
    Check(File.ReadAllText(Path.Combine(stage,"result.txt"))=="Update auf 2.0.0 installiert.","run "+iteration+": real Apply completes successfully with the new independent install stage");
    await Wait(()=>{cache.Cleanup(DateTimeOffset.UtcNow);return !File.Exists(Path.Combine(stage,"payload.exe"))&&!File.Exists(Path.Combine(stage,"updater.exe"));});
    Check(File.Exists(Path.Combine(stage,"previous.exe"))&&Updates.Hash(target)==newHash,"run "+iteration+": post-restart cleanup removes temporary installer files and retains recovery backup");
    string key=rsa.ExportSubjectPublicKeyInfoPem(),repository=payload.Repository;
    var row=Updates.History(cache,target,repository,key).Single();
    Check(row.Available&&row.Current&&row.Previous=="1.0.0"&&row.Version=="2.0.0","history matches current executable and backup");
    Check(Updates.History(cache,old,repository,key).Count==0,"separate installation excluded");
    Check(Updates.Notice(cache,target,repository,key)?.Contains("2.0.0")==true&&Updates.Notice(cache,target,repository,key)==null,"success notice shown exactly once");
    var previous=payload with{Version="1.0.0",Tag="v1.0.0",Sha256=oldHash,Size=new FileInfo(old).Length};
    var data=JsonSerializer.SerializeToUtf8Bytes(previous);
    var signed=new SignedUpdate(Convert.ToBase64String(data),Convert.ToBase64String(rsa.SignData(data,HashAlgorithmName.SHA256,RSASignaturePadding.Pss)));
    string manifest=Path.Combine(home,"restore.json");
    File.WriteAllText(manifest,JsonSerializer.Serialize(signed with{Signature="AAAA"}));
    psi.ArgumentList.Add("--restore");
    async Task<int> Restore()
    {
        using var child=Process.Start(psi)!;
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await child.WaitForExitAsync(stop.Token);
        if(child.ExitCode is not (0 or 12))throw new Exception(await child.StandardError.ReadToEndAsync());
        return child.ExitCode;
    }
    Check(await Restore()==12&&Updates.Hash(target)==newHash,"invalid prior release signature blocked");
    File.WriteAllText(manifest,JsonSerializer.Serialize(signed));
    string backup=Path.Combine(stage,"previous.exe");
    File.AppendAllText(backup,"test");
    Check(await Restore()==12&&Updates.Hash(target)==newHash,"modified backup blocked");
    File.Copy(old,backup,true);
    Check(await Restore()==0,"restore helper launched");
    await Wait(()=>File.Exists(Path.Combine(home,"declined")));
    Check(Updates.Hash(target)==newHash,"declined restore keeps current program");
    File.WriteAllText(Path.Combine(home,"allow"),"");
    Check(await Restore()==0,"confirmed restore started");
    await Wait(()=>File.Exists(Path.Combine(home,"restored"))&&Updates.History(cache,target,repository,key).Count==2);
    Check(Updates.Hash(target)==oldHash&&File.ReadAllText(Path.Combine(home,"restored"))=="1.0.0","original EXE restored and restarted");
    Check(Updates.History(cache,target,repository,key).First() is {Restored:true,Available:true,Current:true,Previous:"2.0.0"},"restore history and safety backup retained");
    cache.Cleanup(DateTimeOffset.UtcNow.AddDays(31));
    Check(!File.Exists(backup),"acknowledged backup expires after 30 days");
}
Console.WriteLine($"{passed} real-process installation/restart checks passed. User applications and user update cache were not touched. Fixtures: {root}");
