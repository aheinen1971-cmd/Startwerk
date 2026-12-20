using System.IO;
using System.Text;
using System.Security.Cryptography;

namespace Startwerk;

// Fixed layout for newly created, offline images. Never opens a device or existing filesystem.
internal static class ExFatImage
{
    const int Cluster=131072,Start=1048576,FatOffset=2048;
    static void Put(byte[] bytes,int index,long value,int width=4)
    {
        for(int i=0;i<width;i++)bytes[index+i]=(byte)(value>>(8*i));
    }
    static uint Sum(byte[] bytes,bool boot=false)
    {
        uint result=0;
        for(int i=0;i<(boot?11*512:bytes.Length);i++)
            if(!boot||i is not (106 or 107 or 112))
                result=unchecked(((result>>1)|(result<<31))+bytes[i]);
        return result;
    }
    static ushort Hash(byte[] bytes,bool entry=false)
    {
        ushort result=0;
        for(int i=0;i<bytes.Length;i++)
            if(!entry||i is not (2 or 3))result=unchecked((ushort)(((result>>1)|(result<<15))+bytes[i]));
        return result;
    }
    static char Upper(char c)=>char.ToUpperInvariant(c);
    static byte[] Entry(string name,int first,long length,bool directory=false)
    {
        if(name.Length is 0 or >255)throw new IOException("Ungültige Dateinamenlänge.");
        int names=(name.Length+14)/15;
        byte[] set=new byte[32*(names+2)];
        set[0]=0x85;set[1]=(byte)(names+1);set[4]=(byte)(directory?16:32);
        var now=DateTime.Now;
        long stamp=((long)(now.Year-1980)<<25)+(now.Month<<21)+(now.Day<<16)+(now.Hour<<11)+(now.Minute<<5)+(now.Second/2);
        foreach(int pos in new[]{8,12,16})Put(set,pos,stamp);
        set[32]=0xc0;set[33]=1;set[35]=(byte)name.Length;
        Put(set,36,Hash(Encoding.Unicode.GetBytes(name.Select(Upper).ToArray())),2);
        Put(set,40,length,8);Put(set,52,first);Put(set,56,length,8);
        for(int i=0;i<names;i++)
        {
            int p=64+i*32;set[p]=0xc1;
            for(int j=0;j<15&&i*15+j<name.Length;j++)Put(set,p+2+j*2,name[i*15+j],2);
        }
        Put(set,2,Hash(set,true),2);
        return set;
    }
    internal static void Write(FileStream disk,long bytes,string[] paths,Action<string> log,CancellationToken token)
    {
        int fatSectors=checked((int)(((bytes/Cluster+2)*4+Start-1)/Start)*2048);
        int heap=FatOffset+fatSectors;
        int count=checked((int)((bytes-heap*512L)/Cluster));
        byte[] fat=new byte[fatSectors*512],bitmap=new byte[(count+7)/8],upper=new byte[Cluster];
        for(int i=0;i<65536;i++)Put(upper,2*i,Upper((char)i),2);
        Put(fat,0,0xfffffff8);Put(fat,4,uint.MaxValue);
        long Address(int c)=>Start+heap*512L+(c-2L)*Cluster;
        int next=2;
        int Allocate(long length)
        {
            int first=next;
            int n=checked((int)((length+Cluster-1)/Cluster));
            if(n<=0||next+n>count+2)throw new IOException("Zu wenig Platz im Multi-Boot-Abbild.");
            for(int i=0;i<n;i++,next++)
            {
                bitmap[(next-2)/8]|=(byte)(1<<((next-2)%8));
                Put(fat,next*4,i==n-1?uint.MaxValue:next+1L);
            }
            return first;
        }
        void Store(long offset,byte[] buffer){disk.Position=offset;disk.Write(buffer);}
        int map=Allocate(bitmap.Length),up=Allocate(upper.Length),root=Allocate(Cluster),sub=Allocate(Cluster);
        byte[] entries=new byte[Cluster];
        entries[0]=0x83;entries[1]=9;Encoding.Unicode.GetBytes("STARTWERK").CopyTo(entries,2);
        entries[32]=0x81;Put(entries,52,map);Put(entries,56,bitmap.Length,8);
        entries[64]=0x82;Put(entries,68,Sum(upper));Put(entries,84,up);Put(entries,88,upper.Length,8);
        int cursor=96;
        void Add(byte[] entry){entry.CopyTo(entries,cursor);cursor+=entry.Length;}
        Add(Entry("ventoy",sub,Cluster,true));
        byte[] settings=Encoding.UTF8.GetBytes("""
            {"theme_uefi":{"display_mode":"CLI"},"control":[{"VTOY_WIN11_BYPASS_CHECK":"0"},{"VTOY_WIN11_BYPASS_NRO":"0"}]}
            """);
        int config=Allocate(settings.Length);
        Store(Address(config),settings);Store(Address(sub),Entry("ventoy.json",config,settings.Length));
        var files=new List<(string Name,int First,long Length,byte[] Digest)>();
        byte[] buffer=new byte[1048576];
        byte[] Transfer(Stream input,long remaining,bool copy)
        {
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            while(remaining>0)
            {
                token.ThrowIfCancellationRequested();
                int n=(int)Math.Min(buffer.Length,remaining);
                input.ReadExactly(buffer,0,n);
                if(copy)disk.Write(buffer,0,n);
                hash.AppendData(buffer,0,n);remaining-=n;
            }
            return hash.GetHashAndReset();
        }
        foreach(string path in paths)
        {
            string name=Path.GetFileName(path);
            log("Kopiere "+name);
            using var source=File.OpenRead(path);
            IsoDownloads.ValidateIsoFile(path);
            int start=Allocate(source.Length);
            Add(Entry(name,start,source.Length));
            disk.Position=Address(start);
            files.Add((name,start,source.Length,Transfer(source,source.Length,true)));
        }
        Store(Address(root),entries);Store(Address(map),bitmap);Store(Address(up),upper);
        Store(Start+FatOffset*512L,fat);
        byte[] boot=new byte[12*512];
        boot[0]=235;boot[1]=118;boot[2]=144;
        "EXFAT   "u8.CopyTo(boot.AsSpan(3));
        Put(boot,64,Start/512,8);Put(boot,72,bytes/512,8);
        Put(boot,80,FatOffset);Put(boot,84,fatSectors);Put(boot,88,heap);Put(boot,92,count);
        Put(boot,96,root);RandomNumberGenerator.Fill(boot.AsSpan(100,4));
        boot[105]=1;boot[108]=9;boot[109]=8;boot[110]=1;boot[111]=128;
        boot[112]=(byte)((next-2L)*100/count);boot[120]=244;
        for(int i=0;i<=8;i++)Put(boot,i*512+510,0xaa55,2);
        uint sum=Sum(boot,true);
        for(int i=11*512;i<boot.Length;i+=4)Put(boot,i,sum);
        Store(Start,boot);Store(Start+boot.Length,boot);
        disk.Flush(true);
        foreach(var file in files)
        {
            log("Prüfe "+file.Name);
            disk.Position=Address(file.First);
            if(!Transfer(disk,file.Length,false).SequenceEqual(file.Digest))
                throw new IOException("Datenprüfung fehlgeschlagen: "+file.Name);
        }
    }
}
