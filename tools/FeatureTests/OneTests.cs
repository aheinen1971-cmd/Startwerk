using Startwerk;
using System.Security.Cryptography;

static class OneTests
{
    internal static void Run(string dir,Action<bool,string> check,Action<Action,string> reject)
    {
        var path=Path.Combine(dir,"one.img");
        string dest=path+".swb";
        try
        {
            foreach(int sector in new[]{512,4096})
            {
                byte[] raw=new byte[2097152+sector];
                new Random(11).NextBytes(raw.AsSpan(1048576));
                string hash=Convert.ToHexString(SHA256.HashData(raw));
                File.WriteAllBytes(path,raw);
                MediaCopy.Pack(path,dest,sector,hash,default);
                var packed=File.ReadAllBytes(dest);
                check(packed.Length<raw.Length,"compress");
                using var output=new MemoryStream();
                check(MediaCopy.Unpack(dest,output,raw.Length,sector,default)==hash&&output.ToArray().SequenceEqual(raw),"round trip "+sector);
                reject(()=>MediaCopy.Pack(path,dest,sector,hash,default),"overwrite blocked");
                reject(()=>MediaCopy.Unpack(dest,Stream.Null,raw.Length+sector,sector,default),"wrong size");
                reject(()=>MediaCopy.Unpack(dest,Stream.Null,raw.Length,sector==512?4096:512,default),"wrong sector");
                foreach(int i in new[]{0,5,12,16,50,packed.Length/2})
                {
                    packed[i]^=1;File.WriteAllBytes(dest,packed);packed[i]^=1;
                    reject(()=>MediaCopy.Unpack(dest,Stream.Null,raw.Length,sector,default),"tamper "+i);
                }
                foreach(var bytes in new[]{packed[..^1],packed.Append((byte)1).ToArray()})
                {
                    File.WriteAllBytes(dest,bytes);
                    reject(()=>MediaCopy.Unpack(dest,Stream.Null,raw.Length,sector,default),"invalid length");
                }
                File.Delete(dest);
                reject(()=>MediaCopy.Pack(path,dest,sector,new string('0',64),default),"source changed");
                try{MediaCopy.Pack(path,dest,sector,hash,new(true));throw new Exception("cancel");}catch(OperationCanceledException){}
                check(!File.Exists(dest)&&!Directory.GetFiles(dir,"one.img.swb.*.partial").Any(),"cleanup");
            }
            var a=new Target("a","A",1,"A",1024,"abc");
            var b=new Target("b","B",2,"B",1024,"def");
            MediaCopy.Pair(a,b);
            foreach(var bad in new[]{a,b with{Serial="ABC"},b with{UniqueId="a"},b with{Size=512}})
                reject(()=>MediaCopy.Pair(a,bad),"unsafe clone");
            var pc=new PcProfile("UEFI","2.0","Inaktiv",8L<<30,"CPU","X64");
            var img=new UsbImage("file",1024,true,true,true,false,"GPT",false,"amd64");
            check(Signal.Rate(img,100,pc,"Both",true).Color=="Rot","red");
            check(Signal.Rate(img,1024,pc,"Both",true).Color=="Grün","green");
            check(Signal.Rate(img,1024,pc,"BIOS",true).Color=="Gelb","BIOS mismatch");
            check(Signal.Rate(img,1024,pc,"Both",false).Color=="Gelb","no hash");
            check(Signal.Rate(img,1024,pc with{Secure="Aktiv"},"Both",true).Color=="Gelb","unknown trust");
            check(Signal.Rate(img with{Windows11=true},1024,pc with{Tpm="1.2"},"Both",true).Text.Contains("Voraussetzungen"),"TPM");
        }
        finally{File.Delete(path);File.Delete(dest);}
    }
}
