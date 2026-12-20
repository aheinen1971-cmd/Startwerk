using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Startwerk;

// A new MBR + FAT32 image in an ordinary file. No device or mount operations.
internal sealed class FatBoot
{
    const int Cluster=8192,Start=1048576,Reserved=32;
    sealed class Node(string name,string? path,byte[]? content)
    {
        public readonly string Name=name;
        public readonly string? Path=path;
        public readonly byte[]? Content=content;
        public readonly Dictionary<string,Node> Children=new(StringComparer.OrdinalIgnoreCase);
        public bool Directory=>Path==null&&Content==null;
        public long Length=path==null?content?.Length??0:new FileInfo(path).Length;
        public int First;
        public byte[]? Digest;
    }
    readonly Node root=new("",null,null);
    readonly List<Node> files=[];
    internal void Add(string name,string? source,byte[]? content=null)
    {
        var segments=name.Replace('\\','/').Split('/');
        if(segments.Length>32||segments.Any(s=>s.Length is 0 or >255||s.EndsWith('.')||s.EndsWith(' ')||s.IndexOfAny(Path.GetInvalidFileNameChars())>=0))
            throw new IOException("Ungültiger FAT32-Pfad: "+name);
        var parent=root;
        foreach(string part in segments[..^1])
        {
            if(!parent.Children.TryGetValue(part,out var child))parent.Children.Add(part,child=new(part,null,null));
            if(!child.Directory)throw new IOException("Pfadkonflikt: "+name);
            parent=child;
        }
        var file=new Node(segments[^1],source,content);
        if(file.Directory||file.Length>uint.MaxValue||!parent.Children.TryAdd(file.Name,file))
            throw new IOException("Doppelte oder zu große Startdatei: "+name);
        files.Add(file);
    }

    static void Put(byte[] bytes,int pos,long value,int width=4)
    {
        for(int i=0;i<width;i++)bytes[pos+i]=(byte)(value>>(8*i));
    }
    static string? Short(string name)
    {
        string[] pair=name.ToUpperInvariant().Split('.');
        return pair.Length<=2&&pair[0].Length is >0 and <=8&&(pair.Length==1||pair[1].Length<=3)&&
            Regex.IsMatch(name,@"^[A-Za-z0-9._-]+$")?pair[0].PadRight(8)+(pair.Length>1?pair[1]:"").PadRight(3):null;
    }
    static byte[] Entries(Node dir,int parent)
    {
        using var buffer=new MemoryStream();
        void Item(string alias,int attr,int start,long length)
        {
            var row=new byte[32];Encoding.ASCII.GetBytes(alias.PadRight(11)).CopyTo(row,0);
            row[11]=(byte)attr;Put(row,20,start>>16,2);Put(row,26,start,2);Put(row,28,length);
            foreach(int offset in new[]{16,18,24})Put(row,offset,0x5821,2);
            buffer.Write(row);
        }
        if(parent<0)Item("STARTWERK",8,0,0);
        else{Item(".",16,dir.First,0);Item("..",16,parent,0);}
        int index=0;
        foreach(var file in dir.Children.Values)
        {
            string alias=Short(file.Name)??("SW~"+(++index).ToString("D5")+"   ");
            byte sum=0;
            foreach(char c in alias)sum=unchecked((byte)((sum>>1)+(sum<<7)+c));
            int[] offsets=[1,3,5,7,9,14,16,18,20,22,24,28,30];
            int n=(file.Name.Length+12)/13;
            for(int i=n;i>=1;i--)
            {
                var row=new byte[32];row[0]=(byte)(i|(i==n?64:0));row[11]=15;row[13]=sum;
                for(int j=0;j<13;j++)
                {
                    int k=13*(i-1)+j;
                    Put(row,offsets[j],k<file.Name.Length?file.Name[k]:k==file.Name.Length?0:65535,2);
                }
                buffer.Write(row);
            }
            Item(alias,file.Directory?16:32,file.First,file.Length);
        }
        return buffer.ToArray();
    }
    internal long Bytes=>Math.Max(1024L,(files.Sum(f=>f.Length)+1048575)/1048576+256)*1048576;
    internal void Write(string destination,Action<string> log,CancellationToken token)
    {
        long size=Bytes;
        if(size>31L*1024*Start)throw new IOException("Das UEFI-Abbild darf maximal 31 GiB groß sein.");
        string tmp=destination+"."+Guid.NewGuid().ToString("N")+".partial";
        bool owned=false;
        try
        {
            using(var disk=new FileStream(tmp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {
                owned=true;token.ThrowIfCancellationRequested();
                disk.SetLength(size);
                void Save(long offset,byte[] data){disk.Position=offset;disk.Write(data);}
                int sectors=(int)((size-Start)/512),fatSectors=(sectors/16+130)/128;
                long heap=Start+(Reserved+2*fatSectors)*512L;
                int clusters=(int)((size-heap)/Cluster),next=2;
                long Address(int cluster)=>heap+(cluster-2L)*Cluster;
                byte[] fat=new byte[fatSectors*512];
                Put(fat,0,0x0ffffff8);Put(fat,4,0x0fffffff);
                void Allocate(Node node)
                {
                    if(node.Directory)node.Length=32L*(3+node.Children.Values.Sum(f=>1+(f.Name.Length+12)/13));
                    int count=(int)((node.Length+Cluster-1)/Cluster);
                    if(next+count>clusters+2)throw new IOException("FAT32-Partition zu klein.");
                    node.First=count==0?0:next;
                    for(int i=0;i<count;i++,next++)Put(fat,4*next,i==count-1?0x0fffffff:next+1);
                    foreach(var child in node.Children.Values)Allocate(child);
                    if(node.Directory)node.Length=0;
                }
                Allocate(root);
                void WriteDirectory(Node node,int parent)
                {
                    Save(Address(node.First),Entries(node,parent));
                    foreach(var child in node.Children.Values.Where(c=>c.Directory))WriteDirectory(child,node==root?0:node.First);
                }
                WriteDirectory(root,-1);
                var mbr=new byte[512];RandomNumberGenerator.Fill(mbr.AsSpan(440,4));
                mbr[446]=128;mbr[450]=12;Put(mbr,447,0x002021,3);Put(mbr,451,0xfffffe,3);
                Put(mbr,454,2048);Put(mbr,458,sectors);Put(mbr,510,0xaa55,2);Save(0,mbr);
                var boot=new byte[512];boot[0]=235;boot[1]=88;boot[2]=144;
                "MSWIN4.1"u8.CopyTo(boot.AsSpan(3));Put(boot,11,512,2);boot[13]=16;boot[14]=Reserved;boot[16]=2;
                boot[21]=248;boot[24]=63;boot[26]=255;Put(boot,28,2048);Put(boot,32,sectors);Put(boot,36,fatSectors);
                boot[44]=2;boot[48]=1;boot[50]=6;boot[64]=128;boot[66]=41;RandomNumberGenerator.Fill(boot.AsSpan(67,4));
                "STARTWERK  FAT32   "u8.CopyTo(boot.AsSpan(71));boot[90]=244;Put(boot,510,0xaa55,2);
                var info=new byte[512];Put(info,0,0x41615252);Put(info,484,0x61417272);Put(info,488,clusters-next+2);
                Put(info,492,next);Put(info,510,0xaa55,2);
                foreach(int offset in new[]{0,6}){Save(Start+offset*512,boot);Save(Start+(offset+1)*512,info);}
                Save(Start+Reserved*512,fat);Save(Start+(Reserved+fatSectors)*512,fat);
                var block=new byte[Start];
                byte[] Transfer(Stream input,long length,bool copy)
                {
                    using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    while(length>0)
                    {
                        token.ThrowIfCancellationRequested();
                        int n=(int)Math.Min(block.Length,length);
                        input.ReadExactly(block,0,n);hash.AppendData(block,0,n);
                        if(copy)disk.Write(block,0,n);
                        length-=n;
                    }
                    return hash.GetHashAndReset();
                }
                foreach(var file in files)
                {
                    token.ThrowIfCancellationRequested();
                    if(file.Length==0)continue;
                    if(file.Length>32*Start)log("Kopiere "+file.Name);
                    using Stream input=file.Path==null?new MemoryStream(file.Content!):File.OpenRead(file.Path);
                    if(input.Length!=file.Length)throw new IOException("Geänderte Quelldatei: "+file.Name);
                    disk.Position=Address(file.First);
                    file.Digest=Transfer(input,file.Length,true);
                }
                disk.Flush(true);log($"Prüfe {files.Count} Dateien im UEFI-Abbild …");
                foreach(var file in files.Where(f=>f.Length>0))
                {
                    disk.Position=Address(file.First);
                    if(!Transfer(disk,file.Length,false).SequenceEqual(file.Digest!))throw new IOException("Prüfsumme falsch: "+file.Name);
                }
            }
            token.ThrowIfCancellationRequested();File.Move(tmp,destination);
        }
        finally{if(owned&&File.Exists(tmp))File.Delete(tmp);}
    }
}
