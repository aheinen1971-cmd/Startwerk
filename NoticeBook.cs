using System.IO;
using System.Text.Json;

namespace Startwerk;
internal sealed record NoticeItem(DateTimeOffset Time,string Category,string Message,bool Read=false);
internal sealed class NoticeBook(string? file)
{
    internal List<NoticeItem> Items {get;private set;}=[];
    internal int Unread=>Items.Count(x=>!x.Read);
    internal bool StorageError {get;private set;}
    internal void Load()
    {
        if(file==null||!File.Exists(file))return;
        try{
            Updates.RejectRedirected(file);
            if(new FileInfo(file).Length>262144)throw new IOException();
            Items=(JsonSerializer.Deserialize<List<NoticeItem>>(File.ReadAllText(file))??[])
                .Where(x=>x?.Category!=null&&x.Message!=null).Take(100).ToList();
        }catch(Exception){StorageError=true;}
    }
    internal void Add(string category,string text)
    {
        Items.Insert(0,new(DateTimeOffset.Now,category,text.Length>320?text[..320]:text));
        if(Items.Count>100)Items.RemoveRange(100,Items.Count-100);
        Save();
    }
    internal void ReadAll(){Items=Items.Select(x=>x with{Read=true}).ToList();Save();}
    internal void Clear(){Items.Clear();Save();}
    void Save()
    {
        if(file==null)return;
        try{
            Updates.RejectRedirected(file);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            using(var output=File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))JsonSerializer.Serialize(output,Items);
            File.Move(temp,file,true);
            StorageError=false;
        }catch(Exception){StorageError=true;}
    }
}
