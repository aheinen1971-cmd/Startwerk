using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Startwerk;
internal record UsbSnapshot(string Id,string Serial,long Size,string Health,string Status,string? Root,long Free,int Sector);
internal record UsbRate(bool Reading,double Speed,int Percent);
internal static class UsbDiagnostics
{
    const int Block=1024*1024;
    internal static void Validate(Target device,UsbSnapshot s,bool benchmark)
    {
        if(device.Number<0||device.Id!="usb"||string.IsNullOrWhiteSpace(device.UniqueId)||s.Id!=device.UniqueId||
           s.Serial!=device.Serial||s.Size!=device.Size||s.Size<16*Block||s.Sector is not (512 or 4096))
            throw new IOException("USB-Ziel hat sich geändert oder ist nicht eindeutig.");
        if(benchmark&&(s.Root==null||!Regex.IsMatch(s.Root,@"^\\\\\?\\Volume\{[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}\}\\$")||
           s.Free<192*Block||s.Health!="Healthy"||s.Status!="Online"))
            throw new IOException("Der Benchmark braucht ein gesundes, eingebundenes USB-Volume mit mindestens 192 MiB frei.");
    }
    internal static UsbSnapshot Snapshot(Target device,bool benchmark)
    {
        if(device.Number<0)throw new IOException("USB-Ziel fehlt.");
        string data=Backend.RunPs("$d=Get-Disk -Number "+device.Number+@"
            if($d.BusType -ne 'USB' -or $d.IsBoot -or $d.IsSystem -or $d.IsOffline -or $d.IsReadOnly){throw 'USB-Ziel gesperrt.'}
            $vol=$d | Get-Partition | Where-Object { $_.DriveLetter -and !$_.IsHidden -and !$_.IsSystem } |
                 Get-Volume | Where-Object { $_.FileSystem -in 'NTFS','FAT32','exFAT' -and $_.HealthStatus -eq 'Healthy'} |
                 Sort-Object SizeRemaining -Descending | Select-Object -First 1
            [pscustomobject]@{Id=[string]$d.UniqueId; Serial=[string]$d.SerialNumber; Size=[long]$d.Size; Health=[string]$d.HealthStatus;
              Status=($d.OperationalStatus -join ', '); Root=[string]$vol.Path;Free=[long]$vol.SizeRemaining; Sector=[int]$d.LogicalSectorSize} | ConvertTo-Json -Compress");
        var snapshot=JsonSerializer.Deserialize<UsbSnapshot>(data)??throw new IOException("USB-Ziel nicht gefunden.");
        Validate(device,snapshot,benchmark);
        return snapshot;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string file,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);

    // Non-buffered I/O needs aligned addresses, lengths and offsets.
    static SafeFileHandle Open(string path,bool create)
    {
        const uint noBuffer=0x20000000,writeThrough=0x80000000,deleteOnClose=0x04000000;
        var handle=CreateFileW(path,create?0xC0010000u:0x80000000u,create?0u:3u,IntPtr.Zero,create?1u:3u,
            noBuffer|(create?writeThrough|deleteOnClose:0u),IntPtr.Zero);
        if(handle.IsInvalid)throw new IOException("Zugriff nicht möglich: "+new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
        return handle;
    }
    internal static string Run(Target target,bool benchmark,Action<UsbRate> progress,CancellationToken token)
    {
        var before=Snapshot(target,benchmark);
        token.ThrowIfCancellationRequested();
        string result;
        if(benchmark)
            result=Benchmark(before.Root!,progress,token);
        else{
            using var disk=Open(@"\\.\PhysicalDrive"+target.Number,false);
            Snapshot(target,false);
            result=ReadSamples(disk,target.Size,progress,token);
        }
        var after=Snapshot(target,false);
        if(before.Root!=after.Root)throw new IOException("Volume während der Messung gewechselt.");
        return result+"\nWindows meldet: "+after.Health+" · "+after.Status+
            (after.Health!="Healthy"||after.Status!="Online"?"\nAuffälliger Gerätestatus. Daten sichern.":"");
    }
    internal static string Benchmark(string folder,Action<UsbRate> progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string path=Path.Combine(folder,"Startwerk-"+Guid.NewGuid().ToString("N")+".tmp");
        using var file=Open(path,true);
        return Transfer(file,64L*Block,true,progress,token);
    }
    internal static string ReadSamples(SafeFileHandle file,long size,Action<UsbRate> progress,CancellationToken token)
        =>Transfer(file,size,false,progress,token);

    static string Transfer(SafeFileHandle file,long size,bool write,Action<UsbRate> progress,CancellationToken token)
    {
        byte[] raw=GC.AllocateArray<byte>(Block+4096,pinned:true);
        int start=(int)((4096-(Marshal.UnsafeAddrOfPinnedArrayElement(raw,0).ToInt64()&4095))&4095);
        var buffer=raw.AsSpan(start,Block);
        byte[][] hashes=new byte[64][];
        int count=write?64:16;
        var lines=new List<string>();
        foreach(bool reading in write?new[]{false,true}:new[]{true}){
            double elapsed=0;
            var rates=new List<double>();
            for(int i=0;i<count;i++){
                token.ThrowIfCancellationRequested();
                long offset=write?i*(long)Block:((size-Block)/(count-1)*i/4096)*4096;
                if(!reading){RandomNumberGenerator.Fill(buffer);hashes[i]=SHA256.HashData(buffer);}
                var now=Stopwatch.GetTimestamp();
                if(reading){
                    if(RandomAccess.Read(file,buffer,offset)!=Block)throw new IOException("Unvollständige Lesung am USB-Gerät.");
                }else RandomAccess.Write(file,buffer,offset);
                var seconds=Math.Max(0.000001,Stopwatch.GetElapsedTime(now).TotalSeconds);
                elapsed+=seconds;
                if(reading&&write&&!hashes[i].SequenceEqual(SHA256.HashData(buffer)))throw new IOException("Datenfehler beim Rücklesen der Testdatei.");
                rates.Add(1/seconds);
                progress(new(reading,1/seconds,(i+1)*100/count));
            }
            lines.Add((reading?"Lesen":"Schreiben")+$": {count/elapsed:F1} MiB/s im Mittel");
            var median=rates.Order().ElementAt(count/2);
            if(rates.Count(x=>x<median*.25)>=2)lines.Add("Mehrere starke Geschwindigkeitseinbrüche. Anschluss und Stick erneut prüfen.");
        }
        token.ThrowIfCancellationRequested();
        lines.Add(write?"64 MiB geschrieben und per SHA-256 verglichen.":"16 verteilte Lesestichproben ohne Lesefehler. Keine vollständige Speicherprüfung.");
        return string.Join("\n",lines);
    }
}
