using Startwerk;
using System.Net;
internal static class ExtraChecks
{
    sealed class SampleHandler(bool redirect=false,bool invalid=false):HttpMessageHandler
    {
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            var u=req.RequestUri!;
            if(!IsoDownloads.TrustedUri("Mint",u)||req.Headers.Range?.ToString()!="bytes=0-262143")throw new Exception("Unexpected request");
            bool mirror=u.Host=="mirrors.kernel.org";
            if(mirror&&redirect)return new(HttpStatusCode.Redirect){Headers={Location=new Uri("https://invalid.example/test.iso")}};
            if(!mirror)await Task.Delay(100,token);
            var data=new byte[262144];
            if(!invalid)"CD001"u8.CopyTo(data.AsSpan(32769));
            var response=new HttpResponseMessage(HttpStatusCode.PartialContent){Content=new ByteArrayContent(data)};
            response.Content.Headers.ContentRange=new(0,262143,1073741824);
            return response;
        }
    }
    internal static async Task Run(string root,Action<bool,string> check,Action<Action,string> reject)
    {
        var item=IsoDownloads.MintSource("https://pub.linuxmint.io/stable/27/linuxmint-27-cinnamon-64bit.iso","Mint","Cinnamon") with{Sha256=new string('A',64)};
        check(item.Version=="27","Mint major-only");
        check(SmartLibrary.Identify("linuxmint-22.3-mate-64bit.iso")==("MintMate","22.3"),"Mint edition");
        check(SmartLibrary.Identify("debian-13.8.0-amd64-netinst.iso")==("Debian","13.8.0"),"Debian version");
        check(SmartLibrary.Identify("Fedora-Workstation-Live-45-1.4.x86_64.iso")==("Fedora","45"),"Fedora version");
        check(SmartLibrary.Identify("Win11_25H2_German_x64.iso").Version=="11_25H2","Windows file version");
        check(SmartLibrary.Newer("22.9","22.10")&&!SmartLibrary.Newer("22","22.0"),"Numeric versions");
        check(SmartLibrary.Identify("26200.6718.Germanium-X64-DE-CLIENTPRO.ISO").Version=="Build 26200.6718","Windows build");
        string first=Path.Combine(root,"linuxmint-22-cinnamon-64bit.iso"), second=Path.Combine(root,"copy.iso"),third=Path.Combine(root,"other.iso");
        var data=new byte[65536];"CD001"u8.CopyTo(data.AsSpan(32769));
        File.WriteAllBytes(first,data);File.WriteAllBytes(second,data);data[0]=1;File.WriteAllBytes(third,data);
        var rows=await SmartLibrary.Scan([first,second,third,first],(_,_)=>Task.FromResult(item),_=>{},default);
        check(rows.Count==3&&rows.Count(x=>x.Details.Contains("Duplikatgruppe"))==2,"Digest duplicates not size");
        check(rows[0].Details.Contains("Neu verfügbar")&&!rows[2].Details.Contains("Duplikatgruppe"),"Newer ISO and independent file");
        "Linux Mint 22 Cinnamon 64-bit"u8.CopyTo(data.AsSpan(32808));File.WriteAllBytes(third,data);
        var renamed=await SmartLibrary.Scan([third],(_,_)=>Task.FromResult(item),_=>{},default);
        check(renamed[0].Provider=="Mint"&&renamed[0].Version=="22","Renamed Mint identified by descriptor");
        var cancelled=new CancellationToken(true);
        try{await SmartLibrary.Scan([first],(_,_)=>Task.FromResult(item),_=>{},cancelled);throw new Exception();}catch(OperationCanceledException){check(true,"Scan cancelled");}
        check(MirrorChoice.Candidates(item with{Sha256=null}).Length==0,"No unsigned comparison");
        check(MirrorChoice.Candidates(item with{Url=new("http://pub.linuxmint.io/test.iso")}).Length==0,"No HTTP");
        check(!IsoDownloads.TrustedUri("Mint",new Uri("https://mirrors.edge.kernel.org/other/test.iso")),"Mirror path scoped");
        foreach(var scenario in new[]{0,1,2}){
            var handler=new SampleHandler(scenario==1,scenario==2);
            using var client=new HttpClient(handler);
            var result=await MirrorChoice.Best(item,_=>{},default,client);
            check(handler.Calls==2&&result.Sha256==item.Sha256&&result.Url.Host==(scenario==0?"mirrors.kernel.org":item.Url.Host),
                new[]{"Fastest server","Unsafe redirect blocked","Invalid samples fallback"}[scenario]);
        }
        try{await MirrorChoice.Best(item,_=>{},cancelled);throw new Exception();}catch(OperationCanceledException){check(true,"Probe cancelled");}
        var history=Path.Combine(root,"notes.json");
        var book=new NoticeBook(history);
        for(int i=0;i<101;i++)book.Add("USB","Test "+i);
        var restored=new NoticeBook(history);restored.Load();
        check(restored.Unread==100&&restored.Items[0].Message=="Test 100","Bounded persisted notices");
        restored.ReadAll();book.Load();check(book.Unread==0&&book.Items.Count==100,"Read persists");
        restored.Clear();book.Load();check(book.Items.Count==0,"Clear persists");
        File.WriteAllText(history,"not-json");book.Load();check(book.StorageError,"Broken history handled");
        var target=new Target("usb","Test",42,"id",1L<<30,"serial");
        var s=new UsbSnapshot("id","serial",1L<<30,"Healthy","Online",@"\\?\Volume{12345678-ABCD-4321-9999-123456789012}\",500000000,512);
        UsbDiagnostics.Validate(target,s,true);
        reject(()=>UsbDiagnostics.Validate(target,s with{Root=@"C:\"},true),"Drive path refused");
        reject(()=>UsbDiagnostics.Validate(target,s with{Serial="other"},false),"Swapped device refused");
        reject(()=>UsbDiagnostics.Validate(target,s with{Free=0},true),"No space");
        reject(()=>UsbDiagnostics.Validate(target,s with{Health="Warning"},true),"Warning blocks benchmark");
        reject(()=>UsbDiagnostics.Validate(target,s with{Sector=1},false),"Invalid sector");
        reject(()=>UsbDiagnostics.Validate(target with{Id="test"},s,false),"Non USB refused");
        var rates=new List<UsbRate>();
        var report=UsbDiagnostics.Benchmark(root,rates.Add,default);
        check(report.Contains("SHA-256")&&rates.Count==128&&rates.All(x=>x.Speed>0)&&rates[63].Percent==100&&rates[127].Percent==100,"64 MiB direct write and verified read");
        check(!Directory.EnumerateFiles(root,"Startwerk-*.tmp").Any(),"Temporary cleanup");
        foreach(bool cancelRead in new[]{false,true}){
            using var stop=new CancellationTokenSource();
            try{UsbDiagnostics.Benchmark(root,x=>{if(x.Reading==cancelRead)stop.Cancel();},stop.Token);throw new Exception();}
            catch(OperationCanceledException){check(!Directory.EnumerateFiles(root,"Startwerk-*.tmp").Any(),"Cleanup after cancellation "+cancelRead);}
        }
        string sample=Path.Combine(root,"disk.bin");
        using(var file=File.Create(sample))file.SetLength(32*1048576);
        using var disk=File.OpenHandle(sample);
        rates.Clear();UsbDiagnostics.ReadSamples(disk,32*1048576,rates.Add,default);
        check(rates.Count==16&&rates.All(x=>x.Reading),"16 read-only samples");
        reject(()=>UsbDiagnostics.ReadSamples(disk,64*1048576,_=>{},default),"Short reads detected");
    }
}
