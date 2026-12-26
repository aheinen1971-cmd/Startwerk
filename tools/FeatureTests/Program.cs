using Startwerk;
if(args.Length>1&&args[0]=="--library"){
    var results=await SmartLibrary.Scan(args[1..],(id,t)=>IsoDownloads.LatestLinux(id,t),Console.WriteLine,default);
    foreach(var item in results)Console.WriteLine($"{Path.GetFileName(item.Path)} · {item.Provider} {item.Version} · {item.Details}");
    return;
}
if(args.Length==1&&args[0]=="--samples")
{
    foreach(string id in new[]{"Debian","Mint","MintMate","MintXfce","Ubuntu","Fedora"}){
        try{
            var s=await IsoDownloads.LatestLinux(id);
            Console.WriteLine(id+" "+s.Version+" "+s.FileName);
            var choice=await MirrorChoice.Best(s,Console.WriteLine,default);
            Console.WriteLine("Selected "+choice.Url.Host);
        }catch(Exception e){Console.WriteLine("FAIL "+id+" "+e.Message);}
    }
    return;
}
if(args.Length==3&&args[0]=="--mounted")
{
    var owned=new List<string>();
    try
    {
        using var a=File.OpenRead(args[1]);
        using var b=File.OpenRead(args[2]);
        string windows=NativeUefi.Mount(args[1],owned),mint=NativeUefi.Mount(args[2],owned);
        Console.WriteLine(windows+" "+mint+" owned="+owned.Count);
        try{await Backend.SplitNative(Path.Combine(windows,"sources/install.esd"),windows,Console.WriteLine);}
        catch(IOException e) when(e.Message.Contains("Ungueltiger Arbeitsordner")){Console.WriteLine(e.Message);return;}
        throw new Exception("Invalid work folder accepted");
    }
    finally{foreach(var p in owned)Backend.RunPs("Dismount-DiskImage -ImagePath "+p+" | Out-Null");}
}
if(args.Length==5&&args[0]=="--native")
{
    var plan=NativeUefi.Plan(args[1],args[2],Directory.GetFiles(args[3],"install*.swm"));
    plan.Write(args[4],Console.WriteLine,default);
    return;
}
int count=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;Console.WriteLine("PASS: "+name);}
void Reject(Action work,string name){try{work();}catch(IOException){Check(true,name);return;}throw new Exception(name);}
var pc=new PcProfile("UEFI","2.0","Aktiv",8589934592,"CPU","X64");
Check(pc.Preset==0&&pc.Report().Contains("UEFI / GPT"),"UEFI recommendation");
Check((pc with{Firmware="BIOS"}).Preset==1,"BIOS recommendation");
Check((pc with{Firmware="Unbekannt"}).Preset==null,"no blind fallback");
Check((pc with{Tpm="1.2"}).Report().Contains("fTPM"),"old TPM");
Check((pc with{Memory=2147483648}).Report().Contains("Weniger"),"low RAM");
Check((pc with{Secure="Inaktiv"}).Report().Contains("nicht als aktiv"),"inactive Secure Boot");
if(args.Contains("--pc"))Console.WriteLine(PcProfile.Read().Report());
var tmp=Directory.CreateTempSubdirectory("Startwerk-Multi-Test-");
try
{
    OneTests.Run(tmp.FullName,Check,Reject);
    await ExtraChecks.Run(tmp.FullName,Check,Reject);
    var a=Path.Combine(tmp.FullName,"a.iso");var b=Path.Combine(tmp.FullName,"b.iso");
    var output=Path.Combine(tmp.FullName,"test.img");
    byte[] data=new byte[65536];File.WriteAllBytes(a,data);
    Reject(()=>MultiBoot.Size([a,b]),"invalid ISO blocked");
    "CD001"u8.CopyTo(data.AsSpan(32769));File.WriteAllBytes(a,data);File.WriteAllBytes(b,data);
    Reject(()=>MultiBoot.Size([a]),"single ISO rejected");
    Reject(()=>MultiBoot.Size([a,a]),"duplicate name rejected");
    Check(MultiBoot.Size([a,b])>data.Length*2,"space reserve");
    Reject(()=>MultiBoot.Create([a,b],output,[1,2],_=>{},default),"changed Ventoy package rejected");
    Check(!File.Exists(output)&&!tmp.GetFiles("*.partial").Any(),"cleanup after failure");
    using var cancel=new CancellationTokenSource();cancel.Cancel();
    try{MultiBoot.Create([a,b],output,[],_=>{},cancel.Token);throw new Exception("cancel");}catch(OperationCanceledException){}
    Check(!File.Exists(output)&&!tmp.GetFiles("*.partial").Any(),"cancellation cleanup");
    var partition=Path.Combine(tmp.FullName,"layout.bin");
    using(var disk=new FileStream(partition,FileMode.CreateNew,FileAccess.ReadWrite))
    {
        const int mb=1048576;
        disk.SetLength(129*mb);
        ExFatImage.Write(disk,128*mb,[a,b],_=>{},default);
        byte[] Read(long offset,int size)
        {
            disk.Position=offset;var data=new byte[size];disk.ReadExactly(data);return data;
        }
        byte[] boot=Read(mb,6144);
        Check(boot.AsSpan(3,8).SequenceEqual("EXFAT   "u8)&&Read(mb+6144,6144).SequenceEqual(boot),"exFAT primary and backup");
        uint sum=0;
        for(int i=0;i<5632;i++)if(i!=106&&i!=107&&i!=112)sum=unchecked(System.Numerics.BitOperations.RotateRight(sum,1)+boot[i]);
        Check(Enumerable.Range(0,128).All(i=>BitConverter.ToUInt32(boot,5632+4*i)==sum),"exFAT boot checksum");
        long Location(int cluster)=>mb+BitConverter.ToInt32(boot,88)*512L+(cluster-2)*131072L;
        var directory=Read(Location(BitConverter.ToInt32(boot,96)),131072);
        Check(directory[0]==0x83&&directory[32]==0x81&&directory[64]==0x82,"volume label, bitmap and uppercase table");
        int pos=96;
        foreach(string name in new[]{"ventoy","a.iso","b.iso"})
        {
            int length=(directory[pos+1]+1)*32;
            var entry=directory[pos..(pos+length)];
            ushort checksum=0;
            for(int i=0;i<length;i++)if(i!=2&&i!=3)checksum=unchecked((ushort)((checksum>>1)+(checksum<<15)+entry[i]));
            Check(checksum==BitConverter.ToUInt16(entry,2)&&System.Text.Encoding.Unicode.GetString(entry,66,2*entry[35])==name,"directory checksum and name "+name);
            long start=Location(BitConverter.ToInt32(entry,52));
            if(name!="ventoy")Check(Read(start,data.Length).SequenceEqual(data),"read by directory offset "+name);
            pos+=length;
        }
        using var stop=new CancellationTokenSource();
        try{ExFatImage.Write(disk,128*mb,[a,b],_=>stop.Cancel(),stop.Token);throw new Exception("cancel failed");}
        catch(OperationCanceledException){Check(true,"stop while writing files");}
    }
    if(args.Contains("--live"))
    {
        MultiBoot.Create([a,b],output,await MultiBoot.Package(default),_=>{},default);
        var img=await UsbImages.Inspect(output);
        Check(img.Hybrid&&img.Bytes==MultiBoot.Size([a,b]),"live Ventoy archive, extracted boot blocks and valid IMG");
        File.Delete(output);
    }
    File.WriteAllText(output,"keep");
    Reject(()=>MultiBoot.Create([a,b],output,[],_=>{},default),"overwrite blocked");
    Check(File.ReadAllText(output)=="keep","existing image intact");
    var fat=new FatBoot();
    fat.Add("Long filename test.bin",null,[123,45,67]);
    Reject(()=>fat.Add("LONG filename test.bin",null,[1]),"FAT case conflict");
    Reject(()=>fat.Add("../outside",null,[1]),"FAT traversal");
    Reject(()=>fat.Add("Long filename test.bin/sub",null,[1]),"FAT file as directory");
    Reject(()=>NativeUefi.Plan(tmp.FullName,tmp.FullName,[]),"missing loaders");
    Check(NativeUefi.Menu.Contains("set default=1")&&NativeUefi.Menu.Split("menuentry")[2].Contains("noapic nomodeset"),"Mint compatibility default");
    Check(NativeUefi.Menu.Contains("chainloader /EFI/Boot/windows.efi"),"Windows loader");
    var testImage=Path.Combine(tmp.FullName,"native.img");
    try{fat.Write(testImage,_=>{},new CancellationToken(true));throw new Exception("Cancellation ignored");}
    catch(OperationCanceledException){Check(!File.Exists(testImage)&&!tmp.GetFiles("*.partial").Any(),"FAT cancel cleanup");}
    fat.Write(testImage,_=>{},default);
    Reject(()=>fat.Write(testImage,_=>{},default),"FAT overwrite blocked");
    using var stream=File.OpenRead(testImage);
    byte[] ReadAt(long offset,int length=512){var data=new byte[length];stream.Position=offset;stream.ReadExactly(data);return data;}
    var mbr=ReadAt(0);
    Check(mbr[450]==12&&BitConverter.ToUInt32(mbr,454)==2048&&BitConverter.ToUInt16(mbr,510)==0xaa55,"FAT partition");
    var sector=ReadAt(1048576);
    Check(sector.SequenceEqual(ReadAt(1048576+6*512))&&sector[16]==2,"backup boot sector");
    int table=BitConverter.ToInt32(sector,36)*512,fatOffset=1048576+32*512;
    Check(ReadAt(fatOffset,table).SequenceEqual(ReadAt(fatOffset+table,table)),"two FATs");
    Check(ReadAt(fatOffset+2*table+8192,3).SequenceEqual(new byte[]{123,45,67}),"FAT payload");
    foreach(var mode in Enum.GetValues<ProbeMode>())
    {
        var options=BootProbe.BuildStartInfo("qemu.exe",output,"code","vars",mode).ArgumentList;
        Check(options.Any(x=>x.Contains("readonly=on,id=stick"))&&options[options.IndexOf("-nic")+1]=="none",mode+" isolated");
        Check(options.Count(x=>x.Contains("if=pflash"))==(mode is ProbeMode.Bios or ProbeMode.BiosLinux?0:2),mode+" firmware");
        Check(options.Contains("q35,smm=on,hpet=off")== (mode==ProbeMode.BiosLinux),mode+" clock selection");
    }
}
finally{foreach(var file in tmp.GetFiles())file.Delete();tmp.Delete();}
Console.WriteLine(count+" feature checks passed.");
if(args.Length==4&&args[0]=="--probe")
{
    foreach(var mode in Enum.GetValues<ProbeMode>())
    {
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try{await BootProbe.RunImage(args[1],args[2],args[3],mode,stop.Token);throw new Exception("Premature VM exit");}
        catch(OperationCanceledException) when(stop.IsCancellationRequested){Console.WriteLine("PASS: QEMU start and cancellation "+mode);}
    }
}
else if(args.Length>=4)
{
    MultiBoot.Create(args[2..],args[1],File.ReadAllBytes(args[0]),Console.WriteLine,default);
    Console.WriteLine("PASS: verified multiboot image");
}
