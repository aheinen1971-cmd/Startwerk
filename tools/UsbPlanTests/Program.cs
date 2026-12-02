using Startwerk;
int checks=0;
void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);checks++;}
void Reject(Action action,string text){try{action();}catch(IOException){Check(true,text);return;}throw new Exception("Unexpected acceptance: "+text);}
var root=Path.Combine(Path.GetTempPath(),"Startwerk-usb-plan-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
try
{
    string path=Path.Combine(root,"misleading-windows-name.iso");byte[] bytes=new byte[65536];bytes[510]=0x55;bytes[511]=0xAA;bytes[450]=0x83;bytes[458]=1;File.WriteAllBytes(path,bytes);
    var raw=await UsbImages.Inspect(path,_=>Task.FromResult(new IsoFacts(false,false,false)));
    Check(raw.Hybrid&&!raw.Windows&&raw.PartitionTable=="MBR","partitioned ISO recognized by content, not Windows filename");
    var rawPlan=UsbPlan.Create(raw,"Image");
    Check(rawPlan.Description.Contains("unverändert"),"raw image retains its partition scheme and filesystem");
    Reject(()=>UsbPlan.Create(raw,"UEFI"),"raw image cannot be falsely converted to UEFI");
    var windows=await UsbImages.Inspect(path,_=>Task.FromResult(new IsoFacts(true,true,true)));
    Check(windows.Windows,"Windows install files take precedence over hybrid signature");
    var win11=windows with{Windows11=true,Architecture="amd64"};
    Check(!UsbPlan.Create(win11,"UEFI").Windows11Compatibility,"Windows 11 compatibility stays off by default");
    foreach(var mode in new[]{"UEFI","BIOS","Both"})Check(UsbPlan.Create(win11,mode,true).Windows11Compatibility,"Windows 11 opt-in supported with "+mode);
    Check(UsbPlan.Create(win11 with{Architecture="arm64"},"UEFI",true).Windows11Compatibility,"ARM64 uses its own Windows 11 setup architecture");
    Reject(()=>UsbPlan.Create(windows,"UEFI",true),"unknown or older Windows cannot enable compatibility");
    Reject(()=>UsbPlan.Create(raw,"Image",true),"Linux raw image cannot enable Windows 11 compatibility");
    Reject(()=>UsbPlan.Create(win11 with{Architecture="x86"},"BIOS",true),"32-bit image cannot enable Windows 11 compatibility");
    var compatSummary=UsbPlan.Create(win11,"Both",true).Summary(new Target("usb","TEST",7,"TEST",16000000000,"SERIAL"),true);
    Check(compatSummary.Contains("Kompatibilität EIN")&&compatSummary.Contains("TPM")&&compatSummary.Contains("USB-Start")&&compatSummary.Contains("nicht garantiert"),"final confirmation explicitly lists compatibility and its limits");
    foreach(var mode in new[]{"UEFI","BIOS","Both"})Check(UsbPlan.Create(windows,mode).BootMode==mode,"Windows selection: "+mode);
    Check(UsbPlan.Create(windows,"UEFI").Description.Contains("GPT"),"UEFI uses GPT");
    Check(UsbPlan.Create(windows,"Both").Description.Contains("MBR"),"dual boot uses MBR");
    Reject(()=>UsbPlan.Create(windows with{Efi=false},"UEFI"),"missing EFI loader blocks UEFI before confirmation");
    Reject(()=>UsbPlan.Create(windows with{Bios=false},"BIOS"),"missing BIOS files block BIOS before confirmation");
    Reject(()=>UsbPlan.Create(windows with{Bios=false},"Both"),"dual mode requires both boot loaders");
    Reject(()=>UsbPlan.Create(windows,"invalid"),"unknown boot choice rejected");
    var unknown=windows with{Windows=false,Hybrid=false};Reject(()=>UsbPlan.Create(unknown,"Image"),"ordinary non-hybrid ISO rejected for USB raw writing");
    var summary=UsbPlan.Create(windows,"Both").Summary(new Target("usb","USB 77 · TEST · 16 GiB",77,"test",16L*1024*1024*1024,"SERIAL-77"),true);
    Check(summary.Contains("SERIAL-77")&&summary.Contains(path)&&summary.Contains("MBR")&&summary.Contains("gelöscht")&&summary.Contains("Ein"),"review includes exact destination, source, layout, erasure and verification");
    bytes[512]=(byte)'E';bytes[513]=(byte)'F';bytes[514]=(byte)'I';bytes[515]=(byte)' ';bytes[516]=(byte)'P';bytes[517]=(byte)'A';bytes[518]=(byte)'R';bytes[519]=(byte)'T';
    string img=Path.Combine(root,"disk.img");File.WriteAllBytes(img,bytes);
    Check((await UsbImages.Inspect(img,_=>throw new Exception("IMG must not mount"))).PartitionTable=="GPT","GPT IMG recognized without mounting");
    Array.Clear(bytes,512,8);System.Text.Encoding.ASCII.GetBytes("EFI PART").CopyTo(bytes,4096);File.WriteAllBytes(img,bytes);
    Check((await UsbImages.Inspect(img)).PartitionTable=="GPT","GPT image with 4 KiB sectors recognized");
    var lines=new List<string>();await Backend.TestEmbeddedUsb(lines.Add);
    Check(lines.Any(x=>x.Contains("16 Windows boot"))&&lines.Any(x=>x.Contains("9 rejection")),"real embedded PowerShell guard and boot matrix pass without device writes");
    Check(lines.Any(x=>x.Contains("Windows 11 answer file")),"real embedded answer generation, file SHA256, metadata classification and collision guards pass");
    Check(lines.Any(x=>x.Contains("altered readback rejected")), "capacity scan rejects tampered data and reads the final short block");
    Check(lines.Any(x=>x.Contains("whole-disk layout recognized")), "restore fallback recognizes only the unformatted removable layout");
    Check(lines.Any(x=>x.Contains("capacity cancellation before first write")), "worker stops before writing, between writes and between reads");
    var firstProgress=CapacityProgress.Parse("CAPACITY_PROGRESS write 0 100 0.000");
    var fastProgress=CapacityProgress.Parse("CAPACITY_PROGRESS write 2 100 2.999");
    var writeProgress=CapacityProgress.Parse("CAPACITY_PROGRESS write 25 100 10.000");
    var readProgress=CapacityProgress.Parse("CAPACITY_PROGRESS read 25 100 4.000");
    var lastProgress=CapacityProgress.Parse("CAPACITY_PROGRESS read 100 100 6.000");
    Check(firstProgress.Remaining is null && fastProgress.Remaining is null, "ETA waits for bytes and a timing sample");
    Check(writeProgress.PhasePercent==25 && writeProgress.OverallPercent==12.5 && writeProgress.Remaining==TimeSpan.FromSeconds(30), "write ETA and combined progress");
    Check(readProgress.OverallPercent==62.5 && readProgress.Remaining==TimeSpan.FromSeconds(12), "read ETA uses read speed independently");
    Check(lastProgress.OverallPercent==100 && lastProgress.Remaining==TimeSpan.Zero, "finished read shows zero ETA");
    Reject(()=>CapacityProgress.Parse("CAPACITY_PROGRESS write 1 0 1.000"),"invalid progress total rejected");
    Reject(()=>CapacityProgress.Parse("CAPACITY_PROGRESS read 11 10 1.000"),"progress beyond total rejected");
    var passTarget=new Target("usb","USB 7 · Test",7,"Private device id",16000000000,"Private serial");
    var passPlan=UsbPlan.Create(win11,"UEFI");
    string digestFixture=new string('A',64);
    var pass=StickPass.Record(passTarget,passPlan,digestFixture,"Windows",digestFixture.ToLowerInvariant(),true,true,true);
    Check(pass.Provider=="Windows"&&pass.PublisherHashVerified==true&&pass.SupportsSecureBootProbe,"stick pass retains verified provenance when the actual source hash matches");
    string exported=pass.Report();
    Check(exported.Contains("Anbieter-Prüfsumme stimmt überein")&&exported.Contains("Rückleseprüfung  Bestanden")&&!exported.Contains("Private ")&&!exported.Contains(root),"stick pass exports checks without paths or private disk IDs");
    var changedPass=StickPass.Record(passTarget,passPlan,digestFixture,"Windows",new string('B',64),true,false,false);
    Check(changedPass.Provider is null&&changedPass.PublisherHashVerified is null&&!changedPass.SupportsSecureBootProbe
        &&changedPass.Report().Contains("Startdatei fehlt")&&changedPass.Report().Contains("Rückleseprüfung  Abgewählt"),"changed file drops provenance and missing EFI yields a specific finding");
    Check((changedPass with{ManualHashMatched=true}).Report().Contains("Manuell eingegebene Referenz stimmt überein"),"manual SHA-256 match is distinct from provider verification");
    pass.VirtualResult="Testfenster: Setup erreicht";
    Check(pass.Report().Contains("Virtueller Start  Testfenster: Setup erreicht")&&pass.Report().Contains("echten PC  Nicht dokumentiert"),"virtual and physical observations are independent");
    pass.CanProbe=false;
    Check(!pass.SupportsSecureBootProbe,"historical stick pass can no longer launch a probe after destructive reuse");
    pass.CanProbe=true;
    pass.Evidence.Files.Add(new StickFile("sources/boot.wim",123,new string('C',64)));
    var history=new StickPassHistory(Path.Combine(root,"history"));
    history.Save(pass);
    var reloaded=new StickPassHistory(Path.Combine(root,"history")).Load().Single();
    Check(reloaded.Id==pass.Id&&reloaded.VirtualResult==pass.VirtualResult&&reloaded.Evidence.Files.Single()==pass.Evidence.Files.Single()
        &&!reloaded.SupportsSecureBootProbe,"history survives a new instance and requires current content comparison");
    reloaded.PhysicalResult="Manually confirmed";
    history.Save(reloaded);
    Check(history.Load().Count==1&&history.Load()[0].PhysicalResult=="Manually confirmed","history updates the existing report without duplicates");
    File.WriteAllText(Path.Combine(root,"history",Guid.NewGuid().ToString("N")+".json"),"{");
    Check(history.Load().Count==1,"one damaged history file does not hide intact reports");
    byte[] component=System.Text.Encoding.UTF8.GetBytes("verified component fixture");
    string componentHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(component));
    string componentPath=Path.Combine(root,"component.bin");
    using(var setupHttp=new HttpClient(new SetupTransport(_=>new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(component)})))
    {
        await ProbeSetup.Download(new Uri("https://archive.ubuntu.com/component"),componentPath,component.Length,componentHash,_=>{},default,setupHttp);
        Check(File.ReadAllBytes(componentPath).SequenceEqual(component),"setup download verifies size and SHA-256");
        await ProbeSetup.Download(new Uri("https://archive.ubuntu.com/component"),componentPath,component.Length,componentHash,_=>throw new Exception("Cache missed"),default,setupHttp);
        Check(true,"verified setup cache is reused");
    }
    async Task RejectSetup(HttpClient client,string label,Uri? url=null)
    {
        string destination=Path.Combine(root,"rejected-component.bin");
        File.WriteAllText(destination,"previous");
        bool rejected=false;
        try { await ProbeSetup.Download(url??new Uri("https://archive.ubuntu.com/component"),destination,component.Length,componentHash,_=>{},default,client); }
        catch(IOException){rejected=true;}
        Check(rejected&&File.ReadAllText(destination)=="previous"&&!Directory.GetFiles(root,"*.partial").Any(),label);
    }
    using(var badHash=new HttpClient(new SetupTransport(_=>new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(new byte[component.Length])})))
        await RejectSetup(badHash,"wrong component checksum preserves previous file and removes partial download");
    using(var badRedirect=new HttpClient(new SetupTransport(_=>new HttpResponseMessage(System.Net.HttpStatusCode.Redirect){Headers={Location=new Uri("https://example.com/component")}})))
        await RejectSetup(badRedirect,"setup redirects to an unrelated host are rejected");
    if(args.Length==2&&args[0]=="--setup-fixture")
    {
        string firmware=Path.Combine(root,"firmware");
        ProbeSetup.ExtractFirmware(args[1],firmware);
        BootProbe.ValidateFirmware(firmware);
        Check(true,"real pinned Debian package extracts only the two verified firmware files");
        File.WriteAllText(Path.Combine(firmware,BootProbe.KeysFile),"changed");
        Reject(()=>BootProbe.ValidateFirmware(firmware),"modified cached firmware is rejected");
    }
    var armPass=StickPass.Record(passTarget,UsbPlan.Create(win11 with{Architecture="arm64"},"UEFI"),digestFixture,null,null,null,true,false);
    Check(!armPass.SupportsSecureBootProbe&&!armPass.Report().Contains("Startdatei fehlt"),"ARM64 media is excluded from the x64 test profile without a false missing-loader finding");
    var probeArgs=BootProbe.BuildStartInfo(Path.Combine(root,"qemu-system-x86_64.exe"),Path.Combine(root,"stick, test.img"),Path.Combine(root,"code.fd"),Path.Combine(root,"keys.fd")).ArgumentList;
    Check(probeArgs.Contains("q35,smm=on")&&probeArgs.Contains("driver=cfi.pflash01,property=secure,value=on")
        &&probeArgs.Contains("usb-storage,bus=usb3.0,drive=stick,bootindex=1,removable=on")
        &&probeArgs.Any(x=>x.Contains("readonly=on,id=stick")&&x.EndsWith("stick,, test.img"))&&probeArgs[probeArgs.IndexOf("-nic")+1]=="none",
        "UEFI probe has a read-only local USB image, escaped paths, SMM and no network");
    // Independent 7-Zip CRC64 fixture with an 8192-byte partitioned image.
    var compressed = Convert.FromBase64String("/Td6WFoAAATm1rRGAgAhAQIAAAC875584B//ADddAABv/fyfL0YDl81/3shI4WG8z6zf/GCAG9hLHzXgmXPqNgB4Ny/X7uluCAQPAp+3cGUQho1lQgAAAKNUj9yAqdRsAAFTgEAAAAArRr1jscRn+wIAAAAABFla");
    string archive = Path.Combine(root, "sample.img.xz");
    File.WriteAllBytes(archive, compressed);
    const string expected = "D91400AA7143A8CA1D2A51C90055305D413659570CAEE80A6B65C6E9B55C6CFF";
    string expandedPath;
    using (var expanded = await CompressedImage.Expand(archive))
    {
        expandedPath = expanded.Path;
        var (digest, match) = await Backend.CheckFileHash(expanded.Path, expected.ToLowerInvariant());
        Check(digest == expected && match == true && (await UsbImages.Inspect(expanded.Path)).Hybrid, "CRC64 compressed IMG expands to the expected partitioned bytes and matches SHA-256");
        Check((await Backend.CheckFileHash(expanded.Path, new string('0',64))).Matches == false, "wrong SHA-256 detected");
        Check((await Backend.CheckFileHash(expanded.Path, "")).Matches is null, "file hash can be calculated without a reference");
    }
    Check(!File.Exists(expandedPath), "temporary expanded image removed when released");
    // The same IMG encoded independently by liblzma with the two other XZ check types.
    foreach (var (encoded, name) in new[]
    {
        ("/Td6WFoAAAFpIt42AgAhARYAAAB0L+Wj4B//ADVdAABv/fyfL0YDmhOiBcICPUWFbDVFKNlxXZ2XiQn2MUzb05Hd91ECBmzXa7dTh/FRNHE5eHx4AAAAADE9+BkAAU2AQAAAAMAlYVo+MA2LAgAAAAABWVo=", "CRC32"),
        ("/Td6WFoAAArh+wyhAgAhARYAAAB0L+Wj4B//ADVdAABv/fyfL0YDmhOiBcICPUWFbDVFKNlxXZ2XiQn2MUzb05Hd91ECBmzXa7dTh/FRNHE5eHx4AAAAANkUAKpxQ6jKHSpRyQBVMF1BNllXDK7oCmtlxum1XGz/AAFpgEAAAADgYlzGtunfHAIAAAAAClla", "SHA-256")
    })
    {
        File.WriteAllBytes(archive, Convert.FromBase64String(encoded).Concat(new byte[4]).ToArray());
        using var expanded = await CompressedImage.Expand(archive);
        Check((await Backend.CheckFileHash(expanded.Path, expected)).Matches == true, name + " compressed IMG with valid stream padding");
    }
    byte[] corrupt = (byte[])compressed.Clone();
    corrupt[50] ^= 1;
    byte[] badCrc = (byte[])compressed.Clone();
    badCrc[88] ^= 1;
    byte[] badFooter = (byte[])compressed.Clone();
    badFooter[^12] ^= 1;
    byte[] badIndex = (byte[])compressed.Clone();
    badIndex[^13] ^= 1;
    foreach (var (data, name) in new[] { (corrupt, "corrupted XZ payload"), (badCrc, "wrong XZ block CRC64"), (badIndex, "invalid XZ index"), (badFooter, "invalid XZ footer"), (compressed[..^8], "truncated XZ"), (compressed.Concat(compressed).ToArray(), "concatenated XZ") })
    {
        File.WriteAllBytes(archive, data);
        bool rejected = false;
        try { using var invalid = await CompressedImage.Expand(archive); }
        catch (Exception ex) when (ex is IOException or SharpCompress.Common.ArchiveException or ArgumentException) { rejected = true; }
        Check(rejected, name + " rejected");
    }
    if(args.Length==2&&args[0]=="--inspect")Console.WriteLine((await UsbImages.Inspect(args[1])).Description);
}
finally
{
    string full=Path.GetFullPath(root),prefix=Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()))+Path.DirectorySeparatorChar;
    if(full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(full).StartsWith("Startwerk-usb-plan-",StringComparison.Ordinal))Directory.Delete(full,true);
}
Console.WriteLine(checks+" USB planning checks passed. No USB device written.");

sealed class SetupTransport(Func<HttpRequestMessage,HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        => Task.FromResult(respond(request));
}
