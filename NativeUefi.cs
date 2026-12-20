using System.IO;
using System.Text;

namespace Startwerk;

internal static class NativeUefi
{
    internal static string Mount(string path,List<string> mounted)
    {
        string quoted="([Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('"+
            Convert.ToBase64String(Encoding.Unicode.GetBytes(Path.GetFullPath(path)))+"')))";
        string result=Backend.RunPs("$p="+quoted+@"
            $image=Get-DiskImage -ImagePath $p
            $ours=!$image.Attached
            try {
                if($ours){$image=Mount-DiskImage -ImagePath $p -Access ReadOnly -PassThru}
                $volumes=@($image | Get-Volume)
                if($volumes.Count -ne 1 -or !$volumes[0].DriveLetter){throw 'Kein ISO-Laufwerk gefunden.'}
                [string]([int]$ours)+[string]$volumes[0].DriveLetter
            } catch {if($ours -and $image.Attached){Dismount-DiskImage -ImagePath $p | Out-Null};throw}
        ").Trim();
        if(result.Length!=2||!char.IsAsciiLetter(result[1]))throw new IOException("ISO-Laufwerk konnte nicht ermittelt werden.");
        if(result[0]=='1')mounted.Add(quoted);
        return result[1]+@":\";
    }
    internal static async Task Create(string[] paths,string destination,Action<string> log,CancellationToken token)
    {
        if(paths.Length!=2)throw new IOException("Bitte eine Windows- und eine Mint-ISO auswählen.");
        MultiBoot.Size(paths);
        destination=Path.GetFullPath(destination);
        var disk=new DriveInfo(Path.GetPathRoot(destination)!);
        if(disk.DriveType!=DriveType.Fixed||!destination.EndsWith(".img",StringComparison.OrdinalIgnoreCase)||File.Exists(destination))
            throw new IOException("Bitte eine neue IMG-Datei auf einem internen Laufwerk auswählen.");
        using var a=File.OpenRead(paths[0]);
        using var b=File.OpenRead(paths[1]);
        var mounted=new List<string>();
        string? work=null;
        try
        {
            token.ThrowIfCancellationRequested();
            log("Prüfe die Startdateien beider ISOs …");
            string windows=Mount(paths[0],mounted),mint=Mount(paths[1],mounted);
            if(File.Exists(Path.Combine(windows,".disk","info")))(windows,mint)=(mint,windows);
            if(!File.Exists(Path.Combine(mint,".disk","info"))||!File.Exists(Path.Combine(mint,"EFI","boot","grubx64.efi")))
                throw new IOException("Bitte eine Linux-Mint-Live-ISO für x64 auswählen.");
            Validate(windows,mint);
            var sources=new[]{"install.wim","install.esd"}.Select(n=>Path.Combine(windows,"sources",n)).Where(File.Exists).ToArray();
            if(sources.Length!=1)throw new IOException("Genau eine Windows-Installation mit install.wim oder install.esd erforderlich.");
            string[] parts=[];
            var source=new FileInfo(sources[0]);
            if(source.Length>uint.MaxValue)
            {
                token.ThrowIfCancellationRequested();
                if(new DriveInfo(Path.GetPathRoot(Path.GetTempPath())!).AvailableFreeSpace<3*source.Length+1073741824L)
                    throw new IOException("Zu wenig temporärer Speicher für die Windows-Editionen.");
                work=Path.Combine(Path.GetTempPath(),"Startwerk-Uefi-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                log("Windows-Editionen werden für FAT32 vorbereitet. Bei Abbruch wird die Windows-Aufteilung abgewartet.");
                await Backend.SplitNative(source.FullName,work,log);
                token.ThrowIfCancellationRequested();
                parts=Directory.GetFiles(work,"install*.swm");
                if(!File.Exists(Path.Combine(work,"install.swm")))throw new IOException("Windows-Teile fehlen.");
            }
            var plan=Plan(windows,mint,parts);
            if(disk.AvailableFreeSpace<plan.Bytes+268435456)throw new IOException("Zu wenig freier Speicher für das UEFI-Abbild.");
            log($"UEFI-Abbild mit {plan.Bytes/1073741824d:F2} GiB wird erstellt.");
            plan.Write(destination,log,token);
        }
        finally
        {
            foreach(var path in mounted)
                try{Backend.RunPs("Dismount-DiskImage -ImagePath "+path+" | Out-Null");}
                catch(Exception ex){log("ISO noch eingebunden: "+ex.Message);}
            if(work!=null&&Directory.Exists(work))try
            {
                foreach(string file in Directory.GetFiles(work))
                    if(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file),@"^install(\.wim|\d*\.swm)$"))File.Delete(file);
                Directory.Delete(work);
            }
            catch(Exception ex){log("Arbeitsordner prüfen: "+work+" · "+ex.Message);}
        }
    }
    internal const string Menu="""
        set timeout=-1
        set default=1
        menuentry 'Linux Mint - Live' {
            set gfxpayload=keep
            linux /casper/vmlinuz boot=casper username=mint hostname=mint ---
            initrd /casper/initrd.lz
        }
        menuentry 'Linux Mint - Kompatibilitaet' {
            set gfxpayload=keep
            linux /casper/vmlinuz boot=casper username=mint hostname=mint noapic nomodeset ---
            initrd /casper/initrd.lz
        }
        menuentry 'Windows - Setup' {
            chainloader /EFI/Boot/windows.efi
        }
        """;
    static void Validate(string windows,string mint)
    {
        foreach(string name in new[]{"EFI/boot/bootx64.efi","EFI/boot/grubx64.efi","casper/vmlinuz","casper/initrd.lz","casper/filesystem.squashfs",".disk/info"})
            if(!File.Exists(Path.Combine(mint,name)))throw new IOException("Mint-Startdatei fehlt: "+name);
        if(!File.ReadAllText(Path.Combine(mint,".disk/info")).StartsWith("Linux Mint",StringComparison.Ordinal))
            throw new IOException("Keine Linux-Mint-Live-ISO erkannt.");
        foreach(string name in new[]{"efi/boot/bootx64.efi","efi/microsoft/boot/bcd","sources/boot.wim"})
            if(!File.Exists(Path.Combine(windows,name)))throw new IOException("Windows-Startdatei fehlt: "+name);
    }
    internal static FatBoot Plan(string windows,string mint,string[] parts)
    {
        Validate(windows,mint);
        var fat=new FatBoot();
        var options=new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
        foreach(string file in Directory.EnumerateFiles(windows,"*",options))
        {
            string rel=Path.GetRelativePath(windows,file).Replace('\\','/');
            if(rel.Equals("efi/boot/bootx64.efi",StringComparison.OrdinalIgnoreCase))rel="efi/boot/windows.efi";
            if(parts.Length>0&&rel.ToLowerInvariant() is "sources/install.esd" or "sources/install.wim")continue;
            fat.Add(rel,file);
        }
        foreach(string part in parts)fat.Add("sources/"+Path.GetFileName(part),part);
        foreach(string folder in new[]{".disk","casper","pool","dists"})
        {
            string dir=Path.Combine(mint,folder);
            if(Directory.Exists(dir))foreach(string file in Directory.EnumerateFiles(dir,"*",options))
                fat.Add(Path.GetRelativePath(mint,file),file);
        }
        foreach(string file in new[]{"bootx64.efi","grubx64.efi","mmx64.efi"})
        {
            string path=Path.Combine(mint,"EFI","boot",file);
            if(File.Exists(path))fat.Add("EFI/boot/"+file,path);
        }
        foreach(string path in new[]{"boot/grub/grub.cfg","efi/ubuntu/grub.cfg","efi/boot/grub.cfg"})
            fat.Add(path,null,Encoding.UTF8.GetBytes(Menu.Replace("\r","")+"\n"));
        return fat;
    }
}
