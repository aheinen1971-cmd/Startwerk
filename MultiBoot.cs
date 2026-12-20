using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using SharpCompress.Compressors.Xz;

namespace Startwerk;

internal static class MultiBoot
{
    internal const string Version="1.1.19";
    const string Digest="7EAA775FC5ECAEF75EE81B5F0E98C976560DB8E1D4032190EA8D70144DA1E4A9";
    const int MiB=1048576;
    internal static long Size(string[] paths)
    {
        if(paths.Length is <2 or >64)throw new IOException("Bitte 2 bis 64 ISO-Dateien auswählen.");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total=0;
        foreach(string path in paths)
        {
            if(!path.EndsWith(".iso",StringComparison.OrdinalIgnoreCase)||!names.Add(Path.GetFileName(path)))
                throw new IOException("Jede ISO braucht einen eindeutigen Dateinamen.");
            IsoDownloads.ValidateIsoFile(path);
            total=checked(total+new FileInfo(path).Length);
        }
        if(total>512L*1024*MiB)throw new IOException("Maximal 512 GiB ISO-Daten werden unterstützt.");
        return ((total+MiB-1)/MiB+Math.Max(128,total/(128*MiB))+33)*MiB;
    }

    internal static async Task<byte[]> Package(CancellationToken token)
    {
        using var client=new HttpClient{Timeout=TimeSpan.FromMinutes(8),MaxResponseContentBufferSize=40*MiB};
        return await client.GetByteArrayAsync($"https://github.com/ventoy/Ventoy/releases/download/v{Version}/ventoy-{Version}-linux.tar.gz",token);
    }

    static Dictionary<string,byte[]> Parts(byte[] package)
    {
        if(Convert.ToHexString(SHA256.HashData(package))!=Digest)throw new IOException("Ventoy-Paket stimmt nicht mit der freigegebenen SHA-256-Prüfsumme überein.");
        using var tar=new TarReader(new GZipStream(new MemoryStream(package),CompressionMode.Decompress));
        var parts=new Dictionary<string,byte[]>();
        while(tar.GetNextEntry() is {} item)
        {
            var name=item.Name.StartsWith("./",StringComparison.Ordinal)?item.Name[2..]:item.Name;
            if(!name.StartsWith($"ventoy-{Version}/",StringComparison.Ordinal))continue;
            name=name[(name.IndexOf('/')+1)..];
            if(name is not ("boot/boot.img" or "boot/core.img.xz" or "ventoy/ventoy.disk.img.xz"))continue;
            using var data=new MemoryStream();
            if(name.EndsWith(".xz"))
            {
                using var decoder=new XZStream(item.DataStream!);
                decoder.CopyTo(data);
            }
            else item.DataStream!.CopyTo(data);
            parts.Add(name,data.ToArray());
        }
        return parts;
    }

    static void BootFiles(Stream image,long dataBytes,byte[] package)
    {
        var parts=Parts(package);
        var mbr=parts["boot/boot.img"];
        var core=parts["boot/core.img.xz"];
        var efi=parts["ventoy/ventoy.disk.img.xz"];
        if(mbr.Length!=512||core.Length<MiB-512||efi.Length!=32*MiB)throw new IOException($"Unerwartete Größe der Startdateien ({mbr.Length}, {core.Length}, {efi.Length}).");
        RandomNumberGenerator.Fill(mbr.AsSpan(384,16));
        RandomNumberGenerator.Fill(mbr.AsSpan(440,4));
        Array.Clear(mbr,446,64);
        void Partition(int pos,byte active,byte type,long start,long count)
        {
            mbr[pos]=active;
            mbr[pos+4]=type;
            foreach(int i in new[]{pos+1,pos+5}){mbr[i]=254;mbr[i+1]=255;mbr[i+2]=255;}
            BitConverter.GetBytes(checked((uint)start)).CopyTo(mbr,pos+8);
            BitConverter.GetBytes(checked((uint)count)).CopyTo(mbr,pos+12);
        }
        Partition(446,128,7,2048,dataBytes/512);
        Partition(462,0,239,2048+dataBytes/512,efi.Length/512);
        mbr[510]=85;mbr[511]=170;
        image.Write(mbr);image.Write(core,0,MiB-512);
        image.Position=MiB+dataBytes;image.Write(efi);
    }

    internal static void Create(string[] paths,string destination,byte[] package,Action<string> log,CancellationToken token)
    {
        long size=Size(paths),dataBytes=size-33L*MiB;
        destination=Path.GetFullPath(destination);
        var volume=new DriveInfo(Path.GetPathRoot(destination)!);
        if(!destination.EndsWith(".img",StringComparison.OrdinalIgnoreCase)||File.Exists(destination)||volume.DriveType!=DriveType.Fixed)
            throw new IOException("Bitte einen neuen IMG-Dateinamen auf einer internen Festplatte wählen.");
        if(volume.AvailableFreeSpace<size+256L*MiB)throw new IOException("Zu wenig freier Speicher für das Multi-Boot-Abbild.");
        string tmp=destination+"."+Guid.NewGuid().ToString("N")+".partial";
        bool created=false;
        try
        {
            using(var disk=new FileStream(tmp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {
                created=true;token.ThrowIfCancellationRequested();
                BootFiles(disk,dataBytes,package);
                ExFatImage.Write(disk,dataBytes,paths,log,token);
            }
            token.ThrowIfCancellationRequested();
            File.Move(tmp,destination);
        }
        finally{if(created&&File.Exists(tmp))File.Delete(tmp);}
    }
}
