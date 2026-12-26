using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Startwerk;
internal static class MediaCopy
{
    const int Block=1024*1024;
    internal static void Pair(Target from,Target to)
    {
        if(from.Number==to.Number||string.Equals(from.UniqueId,to.UniqueId,StringComparison.OrdinalIgnoreCase)||
           from.Serial.Length>0&&string.Equals(from.Serial,to.Serial,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Zwei eindeutig verschiedene USB-Sticks auswählen.");
        if(from.Size!=to.Size)throw new IOException("Die Größe beider Sticks muss bytegenau übereinstimmen.");
    }
    static void Check(long size,int sector)
    {
        if(sector is not (512 or 4096)||size<=0||size%sector!=0)throw new IOException("Ungültige Sektorgröße oder Länge.");
    }
    internal static void Pack(string path,string destination,int sector,string hash,CancellationToken token)
    {
        using var input=File.OpenRead(path);
        Check(input.Length,sector);
        string part=destination+"."+Guid.NewGuid()+".partial";
        using(var file=new FileStream(part,FileMode.CreateNew,FileAccess.Write))
        try
        {
            using(var w=new BinaryWriter(file))
            {
                w.Write("SWB1"u8);w.Write(input.Length);w.Write(sector);w.Write(Convert.FromHexString(hash));
                byte[] buffer=new byte[Block],compressed=new byte[BrotliEncoder.GetMaxCompressedLength(Block)];
                while(input.Position<input.Length)
                {
                    token.ThrowIfCancellationRequested();
                    int count=(int)Math.Min(Block,input.Length-input.Position);
                    input.ReadExactly(buffer,0,count);
                    if(!BrotliEncoder.TryCompress(buffer.AsSpan(0,count),compressed,out int n,2,22))throw new IOException("Kompression fehlgeschlagen.");
                    w.Write(n);w.Write(compressed,0,n);
                }
            }
            Unpack(part,Stream.Null,input.Length,sector,token);
            token.ThrowIfCancellationRequested();
            File.Move(part,destination);
        }
        finally{file.Dispose();File.Delete(part);}
    }
    internal static string Unpack(string path,Stream output,long size,int sector,CancellationToken token)
    {
        Check(size,sector);
        using var file=File.OpenRead(path);
        using var r=new BinaryReader(file);
        if(!r.ReadBytes(4).AsSpan().SequenceEqual("SWB1"u8)||r.ReadInt64()!=size||r.ReadInt32()!=sector)
            throw new IOException("Format, Größe oder Sektorgröße passt nicht zum Ziel.");
        var digest=r.ReadBytes(32);
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer=new byte[Block],packed=new byte[BrotliEncoder.GetMaxCompressedLength(Block)];
        while(size>0)
        {
            token.ThrowIfCancellationRequested();
            int len=r.ReadInt32(),count=(int)Math.Min(Block,size);
            if(len<=0||len>packed.Length)throw new IOException("Fehlerhafte Blockgröße.");
            file.ReadExactly(packed,0,len);
            using var decoder=new BrotliDecoder();
            if(decoder.Decompress(packed.AsSpan(0,len),buffer,out int used,out int n)!=System.Buffers.OperationStatus.Done||used!=len||n!=count)
                throw new IOException("Beschädigter Sicherungsblock.");
            sha.AppendData(buffer,0,count);output.Write(buffer,0,count);size-=count;
        }
        if(file.Position!=file.Length||!sha.GetHashAndReset().SequenceEqual(digest))throw new IOException("Sicherung beschädigt.");
        return Convert.ToHexString(digest);
    }
}
internal record Signal(string Color,string Text)
{
    internal static Signal Rate(UsbImage image,long size,PcProfile pc,string mode,bool matched)
    {
        if(size<image.Bytes)return new("Rot","USB-Ziel zu klein.");
        bool ok=pc.Firmware switch{"UEFI"=>image.Efi&&mode!="BIOS","BIOS"=>image.Bios&&mode!="UEFI",_=>false};
        var notes=new List<string>();
        if(!ok)notes.Add("Startmodus nicht bestätigt");
        if(!matched)notes.Add("kein bestätigter Referenzhash");
        if(pc.Secure!="Inaktiv")notes.Add("Secure-Boot-Signatur offen");
        if(image.Architecture switch{"amd64"=>pc.Architecture!="X64","arm64"=>pc.Architecture!="Arm64",_=>true})notes.Add("CPU-Architektur nicht bestätigt");
        if(image.Windows11)
        {
            if(pc.Tpm!="2.0"||pc.Memory<4L<<30||pc.Firmware!="UEFI")notes.Add("Windows-11-Voraussetzungen prüfen");
            notes.Add("CPU-Freigabe offen");
        }
        return new(notes.Count==0?"Grün":"Gelb",$"Dieser PC · {pc.Firmware} · {pc.Architecture} · TPM {pc.Tpm} · Secure Boot {pc.Secure}\n"+
            (notes.Count==0?"Startmodus und Prüfsumme passen.":string.Join(" · ",notes)));
    }
}
