param([switch]$SelfTest, [string]$ApplicationPath, [string]$RequestJson)
$ErrorActionPreference = 'Stop'
$global:ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
if (!$PSBoundParameters.ContainsKey('RequestJson')) { [Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false) }

function Assert-Target($Disk, $Request) {
    if ($null -eq $Disk -or $Disk.BusType -ne 'USB' -or $Disk.IsBoot -or $Disk.IsSystem -or $Disk.IsReadOnly -or $Disk.IsOffline) { throw 'Das Ziel ist kein freigegebener USB-Datentraeger.' }
    if ([string]::IsNullOrWhiteSpace($Request.UniqueId) -or $Disk.UniqueId -cne $Request.UniqueId -or [long]$Disk.Size -ne [long]$Request.Size -or ([string]$Disk.SerialNumber) -cne ([string]$Request.Serial) -or [int]$Disk.Number -ne [int]$Request.Number) { throw 'Das Ziellaufwerk hat sich geaendert. Bitte neu auswaehlen.' }
}
function Assert-LocalSource($Source, $DiskNumber) {
    $resolved = [StartwerkNative]::FinalPath($Source)
    if ($resolved -notmatch '^\\\\\?\\([A-Za-z]):\\') { throw 'Bitte ein Abbild auf einem lokalen Laufwerk verwenden.' }
    $letter = $Matches[1]
    $partitions = @(Get-Partition -DriveLetter $letter -ErrorAction Stop)
    if ($partitions.Count -ne 1 -or $partitions[0].DiskNumber -eq $DiskNumber) { throw 'Die Quelle darf nicht auf dem USB-Ziel liegen.' }
}
function Get-CheckedDisk($Request) {
    $disk = Get-Disk -Number $Request.Number -ErrorAction Stop
    Assert-Target $disk $Request
    return $disk
}
function Get-Volumes($DiskNumber) {
    return @(Get-Partition | Where-Object DiskNumber -eq $DiskNumber | ForEach-Object { $_.AccessPaths } | Where-Object { $_ -match '^\\\\\?\\Volume\{' } | Select-Object -Unique)
}
function Test-UnformattedRemovableLayout($Disk, $Partitions) {
    return ($Disk.PartitionStyle -eq 'MBR' -and $Partitions.Count -eq 1 -and
        $Partitions[0].Offset -eq 0 -and $Partitions[0].Size -eq $Disk.Size -and
        [int][char]$Partitions[0].DriveLetter -eq 0)
}
function Test-ClearedRemovableLayout($Disk, $Partitions) {
    return ($Disk.PartitionStyle -eq 'MBR' -and
        ($Partitions.Count -eq 0 -or (Test-UnformattedRemovableLayout $Disk $Partitions)))
}
function Initialize-RestoredUsb($Request, [ValidateSet('GPT','MBR')][string]$PartitionStyle='GPT') {
    $disk=Get-CheckedDisk $Request
    if ($disk.PartitionStyle -ne 'RAW') { $disk | Clear-Disk -RemoveData -RemoveOEM -Confirm:$false }
    $disk=Get-CheckedDisk $Request
    if ($disk.PartitionStyle -eq 'RAW') {
        $disk | Initialize-Disk -PartitionStyle $PartitionStyle | Out-Null
    } else {
        # Windows can report an unformatted removable device as one partition starting at byte zero.
        $partitions=@(Get-Partition | Where-Object DiskNumber -eq $disk.Number)
        if (!(Test-ClearedRemovableLayout $disk $partitions)) { throw 'USB-Datentraeger wurde nicht vollstaendig geleert.' }
        # Clear-Disk can leave a valid but empty MBR on removable USB media.
        if ($PartitionStyle -eq 'MBR' -and $partitions.Count -eq 0) {
            Write-Output 'Leerer MBR-Datentraeger erkannt. Neue USB-Partition wird eingerichtet.'
            return
        }
        Write-Output 'Windows meldet ein leeres Wechselmedium. Partitionslayout wird neu eingerichtet.'
        $scriptPath=Join-Path ([IO.Path]::GetTempPath()) ('Startwerk-diskpart-'+[guid]::NewGuid()+'.txt')
        try {
            @("select disk $([int]$disk.Number)",'clean',('convert '+$PartitionStyle.ToLowerInvariant())) | Set-Content -LiteralPath $scriptPath -Encoding ascii
            Assert-LocalSource $scriptPath $disk.Number
            $disk=Get-CheckedDisk $Request
            if (!(Test-ClearedRemovableLayout $disk @(Get-Partition | Where-Object DiskNumber -eq $disk.Number))) { throw 'USB-Partitionslayout hat sich geaendert.' }
            & (Join-Path $env:SystemRoot 'System32\diskpart.exe') /s $scriptPath | Write-Output
            if ($LASTEXITCODE -ne 0) { throw "Partitionslayout konnte nicht neu eingerichtet werden (DiskPart-Code $LASTEXITCODE)." }
        } finally {
            Remove-Item -LiteralPath $scriptPath -ErrorAction SilentlyContinue
        }
    }
}
function Get-CompatibilityFacts($Info) {
    $architecture=switch ([int]$Info.Architecture) { 9 {'amd64'} 12 {'arm64'} default {''} }
    $version=[version]$Info.Version
    return [pscustomobject]@{Windows11=[bool]($Info.InstallationType -eq 'Client' -and $version.Major -eq 10 -and $version.Build -ge 22000 -and $architecture -ne '');Architecture=$architecture}
}
function Get-ImageFacts($Source) {
    $install = (Test-Path -LiteralPath (Join-Path $Source 'sources\install.wim')) -or (Test-Path -LiteralPath (Join-Path $Source 'sources\install.esd')) -or (Test-Path -LiteralPath (Join-Path $Source 'sources\install.swm'))
    $windows = (Test-Path -LiteralPath (Join-Path $Source 'sources\boot.wim')) -and $install
    $efi = @(Get-ChildItem -LiteralPath (Join-Path $Source 'efi\boot') -Filter 'boot*.efi' -File -ErrorAction SilentlyContinue).Count -gt 0
    $bios = (Test-Path -LiteralPath (Join-Path $Source 'bootmgr')) -and (Test-Path -LiteralPath (Join-Path $Source 'boot\bcd'))
    $win11=$false; $architecture=''
    if ($windows) {
        $installFile=@('sources\install.wim','sources\install.esd') | ForEach-Object { Join-Path $Source $_ } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if ($installFile) {
            try {
                $info=Get-WindowsImage -ImagePath $installFile -Index 1 -ErrorAction Stop
                $compat=Get-CompatibilityFacts $info; $architecture=$compat.Architecture; $win11=$compat.Windows11
            } catch { $win11=$false; $architecture='' }
        }
    }
    return [pscustomobject]@{WindowsInstall=[bool]$windows; Efi=[bool]$efi; Bios=[bool]$bios; Windows11=[bool]$win11; Architecture=$architecture}
}
function New-CompatibilityAnswer([string]$Architecture) {
    if ($Architecture -notin @('amd64','arm64')) { throw 'Nicht unterstuetzte Windows-11-Architektur.' }
    $doc=New-Object System.Xml.XmlDocument
    $ns='urn:schemas-microsoft-com:unattend'
    $root=$doc.CreateElement('unattend',$ns); [void]$doc.AppendChild($root)
    $settings=$doc.CreateElement('settings',$ns); $settings.SetAttribute('pass','windowsPE'); [void]$root.AppendChild($settings)
    $component=$doc.CreateElement('component',$ns)
    foreach ($pair in @(@('name','Microsoft-Windows-Setup'),@('processorArchitecture',$Architecture),@('publicKeyToken','31bf3856ad364e35'),@('language','neutral'),@('versionScope','nonSxS'))) { $component.SetAttribute($pair[0],$pair[1]) }
    [void]$settings.AppendChild($component); $run=$doc.CreateElement('RunSynchronous',$ns); [void]$component.AppendChild($run)
    $order=0
    foreach ($value in @('BypassTPMCheck','BypassSecureBootCheck','BypassRAMCheck')) {
        $order++; $command=$doc.CreateElement('RunSynchronousCommand',$ns)
        $action=$doc.CreateAttribute('wcm','action','http://schemas.microsoft.com/WMIConfig/2002/State'); $action.Value='add'; [void]$command.Attributes.Append($action)
        foreach ($pair in @(@('Order',[string]$order),@('Path',('reg.exe ADD HKLM\SYSTEM\Setup\LabConfig /v '+$value+' /t REG_DWORD /d 1 /f')))) {
            $element=$doc.CreateElement($pair[0],$ns); $element.InnerText=$pair[1]; [void]$command.AppendChild($element)
        }
        [void]$run.AppendChild($command)
    }
    return $doc.OuterXml
}
function Assert-CompatibilitySource($Source,$Facts) {
    if (-not $Facts.WindowsInstall -or -not $Facts.Windows11 -or $Facts.Architecture -notin @('amd64','arm64')) { throw 'Kompatibilitaet benoetigt eine erkannte Windows-11-Client-ISO (x64/ARM64) mit WIM-/ESD-Metadaten.' }
    foreach ($name in @('autounattend.xml','unattend.xml','sources\unattend.xml','sources\autounattend.xml')) {
        if (Test-Path -LiteralPath (Join-Path $Source $name)) { throw 'Die ISO enthaelt bereits eine Antwortdatei. Kompatibilitaet deaktivieren oder eine unveraenderte Microsoft-ISO verwenden.' }
    }
}
function Write-CompatibilityAnswer($Destination,[string]$Xml) {
    $path=Join-Path $Destination 'autounattend.xml'
    # CreateNew prevents even a late collision from replacing an existing file.
    $bytes=(New-Object Text.UTF8Encoding($false)).GetBytes($Xml)
    $output=[IO.File]::Open($path,'CreateNew','Write','None')
    try { $output.Write($bytes,0,$bytes.Length); $output.Flush($true) } finally { $output.Dispose() }
    $sha=[Security.Cryptography.SHA256]::Create()
    try { $expected=[BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','') } finally { $sha.Dispose() }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -cne $expected) { throw 'Antwortdatei-Pruefsumme stimmt nicht ueberein.' }
}
function Split-WindowsInstallImage([IO.FileInfo]$InstallFile,[string]$WorkFolder) {
    $dism=Join-Path $env:SystemRoot 'System32\dism.exe'
    $wim=$InstallFile.FullName
    if ($InstallFile.Extension -ieq '.esd') {
        $editions=@(Get-WindowsImage -ImagePath $InstallFile.FullName | Sort-Object ImageIndex)
        if ($editions.Count -eq 0) { throw 'Keine Windows-Editionen in install.esd gefunden.' }
        $wim=Join-Path $WorkFolder 'install.wim'
        foreach ($edition in $editions) {
            Write-Host "install.esd: Edition $($edition.ImageIndex) von $($editions.Count) wird exportiert ($($edition.ImageName)) ..."
            & $dism /English /Export-Image "/SourceImageFile:$($InstallFile.FullName)" "/SourceIndex:$($edition.ImageIndex)" "/DestinationImageFile:$wim" /Compress:max /CheckIntegrity | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "DISM konnte install.esd nicht exportieren (Code $LASTEXITCODE)." }
        }
        $exported=@(Get-WindowsImage -ImagePath $wim | Sort-Object ImageIndex)
        if ($exported.Count -ne $editions.Count) { throw 'Nicht alle Windows-Editionen wurden exportiert.' }
        for ($index=0; $index -lt $editions.Count; $index++) {
            if ($exported[$index].ImageName -cne $editions[$index].ImageName) { throw 'Windows-Editionen stimmen nach dem Export nicht ueberein.' }
        }
    }
    $wimSize=(Get-Item -LiteralPath $wim).Length
    $free=(Get-PSDrive -Name ([IO.Path]::GetPathRoot($WorkFolder).Substring(0,1))).Free
    if ($free -lt $wimSize + 1GB) { throw 'Zu wenig temporaerer Speicher zum Teilen der Windows-Installation.' }
    Write-Host 'Windows-Installation wird in FAT32-kompatible Teile zerlegt ...'
    & $dism /English /Split-Image "/ImageFile:$wim" "/SWMFile:$(Join-Path $WorkFolder 'install.swm')" /FileSize:3800 /CheckIntegrity | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "DISM konnte die Windows-Installation nicht teilen (Code $LASTEXITCODE)." }
    $parts=@(Get-ChildItem -LiteralPath $WorkFolder -Filter 'install*.swm' -File)
    if (!(Test-Path -LiteralPath (Join-Path $WorkFolder 'install.swm') -PathType Leaf) -or @($parts | Where-Object { $_.Length -eq 0 -or $_.Length -gt 4294967295 }).Count -gt 0) {
        throw 'DISM hat keine gueltigen FAT32-kompatiblen Installationsdateien erzeugt.'
    }
    return $parts
}
function Assert-BootMode($Mode, $Facts) {
    if ($Mode -notin @('UEFI','BIOS','Both')) { throw 'Ungueltiges Windows-Bootverfahren.' }
    if ($Mode -in @('UEFI','Both') -and -not $Facts.Efi) { throw 'UEFI-Bootdateien fehlen in der ISO.' }
    if ($Mode -in @('BIOS','Both') -and -not $Facts.Bios) { throw 'BIOS-Bootdateien fehlen in der ISO.' }
}

# Win32 operations are kept in one helper; locks are held through writing and verification.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
public static class StartwerkNative {
 [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
 static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
 [DllImport("kernel32.dll", SetLastError=true)]
 static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr input, uint ilen, IntPtr output, uint olen, out uint returned, IntPtr overlapped);
 [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
 static extern uint GetFinalPathNameByHandle(SafeFileHandle h, StringBuilder buffer, uint length, uint flags);
 public static string FinalPath(string path) {
  using(var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
   var b = new StringBuilder(32768); uint len=GetFinalPathNameByHandle(file.SafeFileHandle,b,(uint)b.Capacity,0);
   if(len==0 || len>=b.Capacity) throw new Win32Exception(Marshal.GetLastWin32Error()); return b.ToString();
  }
 }
 static void Ioctl(SafeFileHandle h, uint code) { uint n; if(!DeviceIoControl(h,code,IntPtr.Zero,0,IntPtr.Zero,0,out n,IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Laufwerk belegt oder nicht zugreifbar. Alle Dateien und Explorer-Fenster auf dem USB-Ziel schliessen."); }
 static List<SafeFileHandle> Lock(string[] volumes, bool dismount=true) {
  var handles=new List<SafeFileHandle>();
  try {
   foreach(string volume in volumes) {
    var h=CreateFile(volume.TrimEnd('\\'),dismount?0xC0000000u:0x80000000u,3,IntPtr.Zero,3,0,IntPtr.Zero);
    if(h.IsInvalid) { h.Dispose(); throw new Win32Exception(Marshal.GetLastWin32Error()); }
    handles.Add(h); Ioctl(h,0x90018);
   }
   if(dismount) foreach(var h in handles) Ioctl(h,0x90020);
   return handles;
  } catch { foreach(var h in handles) h.Dispose(); throw; }
 }
 public static void CheckAvailable(string[] volumes) { var handles=Lock(volumes); foreach(var h in handles) h.Dispose(); }
 public static string TransferFile(string source, string destination, long done, long total, Stopwatch clock, string cancelEvent=null) {
  using(var signal=string.IsNullOrEmpty(cancelEvent)?null:EventWaitHandle.OpenExisting(cancelEvent))
  using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read))
  using(var output=string.IsNullOrEmpty(destination)?null:new FileStream(destination,FileMode.Create,FileAccess.Write,FileShare.None))
  using(var hash=SHA256.Create()) {
   var buffer=new byte[1024*1024];
   long last=clock.ElapsedMilliseconds;
   int count;
   string phase=output==null?"read":"write";
   while((count=input.Read(buffer,0,buffer.Length))!=0) {
    if(signal!=null && signal.WaitOne(0)) return null;
    if(output!=null) output.Write(buffer,0,count);
    hash.TransformBlock(buffer,0,count,null,0);
    done+=count;
    if(clock.ElapsedMilliseconds-last>=1000) {
     ReportCapacity(Console.WriteLine,phase,done,total,clock); last=clock.ElapsedMilliseconds;
    }
   }
   if(output!=null) output.Flush(true);
   hash.TransformFinalBlock(new byte[0],0,0);
   ReportCapacity(Console.WriteLine,phase,done,total,clock);
   return BitConverter.ToString(hash.Hash).Replace("-","");
  }
 }
 public static string HashRaw(int number, long length, int sector, string[] volumes, string cancelEvent) {
  if((sector!=512 && sector!=4096) || length<=0) throw new IOException("Ungueltige Vergleichsgroesse.");
  using(var signal=EventWaitHandle.OpenExisting(cancelEvent)) {
   var handles=Lock(volumes,false);
   try {
    using(var disk=new FileStream(@"\\.\PhysicalDrive"+number,FileMode.Open,FileAccess.Read,FileShare.ReadWrite,1,FileOptions.None))
    using(var hash=SHA256.Create()) {
     var buffer=new byte[4*1024*1024];
     var clock=Stopwatch.StartNew();
     long done=0,last=0;
     while(done<length) {
      if(signal.WaitOne(0)) return null;
      int count=(int)Math.Min(buffer.Length,length-done);
      int aligned=((count+sector-1)/sector)*sector;
      int read=disk.Read(buffer,0,aligned);
      if(read!=aligned) throw new IOException("Unvollstaendige USB-Daten.");
      hash.TransformBlock(buffer,0,count,null,0);
      done+=count;
      if(clock.ElapsedMilliseconds-last>=1000 || done==length) {
       ReportCapacity(Console.WriteLine,"read",done,length,clock);last=clock.ElapsedMilliseconds;
      }
     }
     hash.TransformFinalBlock(new byte[0],0,0);
     return BitConverter.ToString(hash.Hash).Replace("-","");
    }
   } finally {foreach(var h in handles) h.Dispose();}
  }
 }
 public static bool CopyForProbe(int number, long capacity, int sector, string[] volumes, string destination, string cancelEvent) {
  if((sector!=512 && sector!=4096) || capacity<=0 || capacity%sector!=0) throw new IOException("Ungueltige USB-Sektoren.");
  using(var signal=EventWaitHandle.OpenExisting(cancelEvent)) {
   if(signal.WaitOne(0)) return false;
   var handles=Lock(volumes,false);
   try {
    using(var disk=new FileStream(@"\\.\PhysicalDrive"+number,FileMode.Open,FileAccess.Read,FileShare.ReadWrite,1,FileOptions.None))
    using(var copy=new FileStream(destination,FileMode.Open,FileAccess.Write,FileShare.None,1024*1024))
    using(var hash=SHA256.Create()) {
     if(copy.Length!=0) throw new IOException("Die lokale Testdatei ist nicht leer.");
     var buffer=new byte[4*1024*1024];
     int last=-1;
     for(long done=0;done<capacity;) {
      if(signal.WaitOne(0)) return false;
      int length=(int)Math.Min(buffer.Length,capacity-done);
      int count=disk.Read(buffer,0,length);
      if(count!=length) throw new IOException("Die USB-Testkopie konnte nicht vollstaendig gelesen werden.");
      copy.Write(buffer,0,count);
      hash.TransformBlock(buffer,0,count,null,0);
      done+=count;
      int percent=(int)(100.0*done/capacity);
      if(percent/5!=last) { Console.WriteLine("USB-Testkopie: "+percent+" %");last=percent/5; }
     }
     copy.Flush();
     hash.TransformFinalBlock(new byte[0],0,0);
     Console.WriteLine("STICKPASS_SNAPSHOT_SHA256 "+BitConverter.ToString(hash.Hash).Replace("-",""));
    }
    return true;
   } finally { foreach(var h in handles) h.Dispose(); }
  }
 }
 static void ReportCapacity(Action<string> progress, string phase, long done, long capacity, Stopwatch clock) {
  if(progress!=null) progress(string.Format(CultureInfo.InvariantCulture,"CAPACITY_PROGRESS {0} {1} {2} {3:F3}",phase,done,capacity,clock.Elapsed.TotalSeconds));
 }
 public static bool TestCapacity(Stream disk, long capacity, int sector, Action<string> log, Func<bool> cancel=null, Action<string> progress=null) {
  const int blockSize=4*1024*1024;
  if((sector!=512 && sector!=4096) || capacity<=0 || capacity%sector!=0) throw new IOException("Ungueltige Datentraegergroesse oder Sektorgroesse.");
  var buffer=new byte[blockSize];
  var expected=new List<byte[]>();
  using(var random=RandomNumberGenerator.Create())
  using(var hash=SHA256.Create()) {
   disk.Position=0;
   int last=-1;
   var clock=Stopwatch.StartNew();
   long reported=0;
   bool stopped=false;
   ReportCapacity(progress,"write",0,capacity,clock);
   for(long offset=0;offset<capacity;offset+=blockSize) {
    if(cancel!=null && cancel()) { stopped=true; break; }
    int count=(int)Math.Min(blockSize,capacity-offset);
    random.GetBytes(buffer);
    expected.Add(hash.ComputeHash(buffer,0,count));
    disk.Write(buffer,0,count);
    int percent=(int)((offset+count)*100/capacity);
    if(percent/5!=last) { log("Testdaten schreiben: "+percent+" %");last=percent/5; }
    if(offset+count<capacity && clock.ElapsedMilliseconds-reported>=1000) {
     ReportCapacity(progress,"write",offset+count,capacity,clock); reported=clock.ElapsedMilliseconds;
    }
   }
   var file=disk as FileStream;
   if(file!=null) file.Flush(true); else disk.Flush();
   if(stopped || (cancel!=null && cancel())) return false;
   ReportCapacity(progress,"write",capacity,capacity,clock);
   log("Testdaten werden zurueckgelesen ...");
   disk.Position=0;
   last=-1;
   clock.Restart();
   reported=0;
   ReportCapacity(progress,"read",0,capacity,clock);
   int index=0;
   for(long offset=0;offset<capacity;offset+=blockSize,index++) {
    if(cancel!=null && cancel()) return false;
    int count=(int)Math.Min(blockSize,capacity-offset);
    int received=0;
    while(received<count) {
     int read=disk.Read(buffer,received,count-received);
     if(read==0) throw new EndOfStreamException("Datentraeger endet vor der angegebenen Kapazitaet.");
     received+=read;
    }
    byte[] actual=hash.ComputeHash(buffer,0,count);
    for(int n=0;n<actual.Length;n++) {
     if(actual[n]!=expected[index][n]) throw new IOException("Datenfehler ab Byte "+offset+". Moegliche falsche Kapazitaet oder defekter Speicher.");
    }
    int percent=(int)((offset+count)*100/capacity);
    if(percent/5!=last) { log("Testdaten pruefen: "+percent+" %");last=percent/5; }
    if(clock.ElapsedMilliseconds-reported>=1000 || offset+count==capacity) {
     ReportCapacity(progress,"read",offset+count,capacity,clock); reported=clock.ElapsedMilliseconds;
    }
   }
  }
  return true;
 }
 public static bool TestUsb(int number, long capacity, int sector, string[] volumes, string cancelEvent) {
  using(var signal=string.IsNullOrEmpty(cancelEvent)?null:EventWaitHandle.OpenExisting(cancelEvent)) {
   Func<bool> cancel=()=>signal!=null && signal.WaitOne(0);
   if(cancel()) return false;
   var handles=Lock(volumes);
   try {
    if(cancel()) return false;
    // A buffered read can extend past the last physical sector on the final short block.
    using(var disk=new FileStream(@"\\.\PhysicalDrive"+number,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite,1,FileOptions.WriteThrough))
     return TestCapacity(disk,capacity,sector,Console.WriteLine,cancel,signal==null?(Action<string>)null:Console.WriteLine);
   } finally { foreach(var handle in handles) handle.Dispose(); }
  }
 }
 public static void ValidateImage(string path, long capacity, int sector) {
  if(sector!=512 && sector!=4096) throw new IOException("Nicht unterstuetzte Sektorgroesse.");
  using(var src=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
   if(src.Length<512 || src.Length>capacity || ((src.Length+sector-1)/sector)*sector>capacity) throw new IOException("Abbild leer, ungueltig oder groesser als das Ziel.");
   var head=new byte[512]; if(src.Read(head,0,head.Length)!=512) throw new IOException("Abbildkopf unvollstaendig.");
   bool partition=false; for(int i=0;i<4;i++) if(head[450+i*16]!=0 && BitConverter.ToUInt32(head,458+i*16)>0) partition=true;
   if(head[510]!=0x55 || head[511]!=0xAA || !partition) throw new IOException("Kein partitioniertes USB-Abbild erkannt. Bitte eine Hybrid-ISO oder ein vollstaendiges Datentraeger-IMG verwenden.");
   if(sector!=512 && head[450]==12 && BitConverter.ToUInt32(head,454)==2048 && head[451]==254)
    throw new IOException("UEFI-FAT32-Abbilder mit 512-Byte-Sektoren brauchen einen passenden Stick.");
   if(sector!=512 && head[450]==7 && head[466]==0xEF && BitConverter.ToUInt32(head,454)==2048 && BitConverter.ToUInt32(head,474)==65536)
    throw new IOException("Dieses Multi-Boot-Abbild braucht einen Stick mit 512-Byte-Logiksektoren.");
   // Windows installation ISOs need file extraction rather than raw writing.
  }
 }
 public static bool WriteRaw(string path, int number, long capacity, int sector, string[] volumes, bool verify, string cancelEvent, bool exact) {
  if (!exact) ValidateImage(path,capacity,sector);
  else if (!verify || new FileInfo(path).Length != capacity || (sector!=512 && sector!=4096) || capacity%sector!=0) throw new IOException("Ungültige Kopie");
  using(var signal=EventWaitHandle.OpenExisting(cancelEvent))
  using(var src=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
   if(signal.WaitOne(0))return false;
   var handles=Lock(volumes);
   try {
    using(var disk=new FileStream(@"\\.\PhysicalDrive"+number,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite,1,FileOptions.WriteThrough)) {
     return TransferRaw(src,disk,sector,verify,signal);
    }
   } finally { foreach(var h in handles) h.Dispose(); }
  }
 }
 public static bool TestRaw(int sector) {
  byte[] input=new byte[4*1024*1024+sector];
  new Random(7).NextBytes(input);
  using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset))
  using(var src=new MemoryStream(input))
  using(var disk=new MemoryStream()) {
   if(!TransferRaw(src,disk,sector,true,signal) || disk.Length!=input.Length) return false;
   byte[] output=disk.ToArray();
   for(int i=0;i<output.Length;i++) if(output[i]!=input[i]) return false;
   return true;
  }
 }
 static bool TransferRaw(Stream src,Stream disk,int sector,bool verify,EventWaitHandle signal) {
     var b=new byte[4*1024*1024]; long remaining=src.Length; long done=0; int last=-1;
     var clock=Stopwatch.StartNew(); long reported=0;
     while(remaining>0) {
      if(signal.WaitOne(0))return false;
      int n=(int)Math.Min(b.Length,remaining); int got=0;
      while(got<n) {int r=src.Read(b,got,n-got); if(r==0) throw new EndOfStreamException(); got+=r;}
      int padded=((n+sector-1)/sector)*sector; Array.Clear(b,n,padded-n); disk.Write(b,0,padded); remaining-=n; done+=n;
      int percent=(int)(done*100/src.Length); if(percent/5!=last) { Console.WriteLine("Schreiben: "+percent+" %"); last=percent/5; }
      if(clock.ElapsedMilliseconds-reported>=1000 && remaining>0) { ReportCapacity(Console.WriteLine,"write",done,src.Length,clock);reported=clock.ElapsedMilliseconds; }
     }
     if(disk is FileStream)((FileStream)disk).Flush(true);else disk.Flush();
     ReportCapacity(Console.WriteLine,"write",done,src.Length,clock);
     if(verify) {
      Console.WriteLine("USB-Abbild wird zurueckgelesen und verglichen ...");
      disk.Position=0; src.Position=0; remaining=src.Length; var check=new byte[b.Length];
      clock.Restart(); reported=0;
      while(remaining>0) {
      if(signal.WaitOne(0))return false;
       int n=(int)Math.Min(b.Length,remaining); int aligned=((n+sector-1)/sector)*sector;
       int got=0; while(got<aligned) {int r=disk.Read(check,got,aligned-got); if(r==0) throw new EndOfStreamException(); got+=r;}
       got=0; while(got<n) {int r=src.Read(b,got,n-got); if(r==0) throw new EndOfStreamException(); got+=r;}
       for(int i=0;i<n;i++) if(b[i]!=check[i]) throw new IOException("Datenpruefung fehlgeschlagen: Abbild und USB unterscheiden sich.");
       remaining-=n;
       if(clock.ElapsedMilliseconds-reported>=1000 || remaining==0) { ReportCapacity(Console.WriteLine,"read",src.Length-remaining,src.Length,clock);reported=clock.ElapsedMilliseconds; }
      }
     }
    return true;
 }
}
'@

if ($SelfTest) {
    foreach($sector in 512,4096){
        if(![StartwerkNative]::TestRaw($sector)){throw 'Sektorkopie fehlgeschlagen'}
        Write-Output "PASS: raw memory copy and verification $sector"
    }
    foreach ($name in @('Get-FileHash','Get-WindowsImage','Get-Disk')) { if (-not (Get-Command $name -ErrorAction Stop)) { throw "Windows-Modul fehlt: $name" } }
    $bootChecks = 0
    foreach ($efi in @($false,$true)) {
        foreach ($bios in @($false,$true)) {
            foreach ($mode in @('UEFI','BIOS','Both','Invalid')) {
                $facts = [pscustomobject]@{Efi=$efi; Bios=$bios}
                $expected = ($mode -eq 'UEFI' -and $efi) -or ($mode -eq 'BIOS' -and $bios) -or ($mode -eq 'Both' -and $efi -and $bios)
                $allowed = $true
                try { Assert-BootMode $mode $facts } catch { $allowed=$false }
                if ($allowed -ne $expected) { throw "Boot-Schutztest fehlgeschlagen: $mode / $efi / $bios" }
                $bootChecks++
            }
        }
    }
    Write-Output "PASS: $bootChecks Windows boot capability/selection combinations validated before device writes."
    foreach ($case in @(@('Client','10.0.22000.1',9,$true),@('Client','10.0.26100.1',12,$true),@('Client','10.0.19045.1',9,$false),@('Server','10.0.26100.1',9,$false),@('Client','10.0.26100.1',0,$false))) {
        $facts=Get-CompatibilityFacts ([pscustomobject]@{InstallationType=$case[0];Version=$case[1];Architecture=$case[2]})
        if ($facts.Windows11 -ne $case[3]) { throw 'Windows-11-Metadaten falsch erkannt.' }
    }
    foreach ($arch in @('amd64','arm64')) {
        [xml]$answer=New-CompatibilityAnswer $arch
        $mgr=New-Object System.Xml.XmlNamespaceManager($answer.NameTable); $mgr.AddNamespace('u','urn:schemas-microsoft-com:unattend')
        $component=$answer.SelectSingleNode('/u:unattend/u:settings[@pass="windowsPE"]/u:component',$mgr)
        $commands=@($component.SelectNodes('u:RunSynchronous/u:RunSynchronousCommand',$mgr))
        if ($component.processorArchitecture -ne $arch -or $commands.Count -ne 3) { throw 'Antwortdatei-Struktur fehlerhaft.' }
        $i=0
        foreach ($key in @('BypassTPMCheck','BypassSecureBootCheck','BypassRAMCheck')) {
            $cmd=$commands[$i]; $i++
            if ($cmd.Order -ne [string]$i -or $cmd.Path -cne ('reg.exe ADD HKLM\SYSTEM\Setup\LabConfig /v '+$key+' /t REG_DWORD /d 1 /f')) { throw 'Antwortdatei-Befehle fehlerhaft.' }
        }
        if ($answer.OuterXml -match 'DiskConfiguration|ProductKey|AcceptEula|UserAccounts|oobeSystem|MoSetup|BypassStorageCheck') { throw 'Antwortdatei enthaelt unerwartete Einstellungen.' }
    }
    $rejected=$false; try { New-CompatibilityAnswer 'x86' | Out-Null } catch { $rejected=$true }; if (-not $rejected) { throw 'x86-Kompatibilitaet akzeptiert.' }
    $compatFolder=Join-Path ([IO.Path]::GetTempPath()) ('Startwerk-compat-'+[guid]::NewGuid())
    [void][IO.Directory]::CreateDirectory($compatFolder)
    try {
        $facts=[pscustomobject]@{WindowsInstall=$true;Windows11=$true;Architecture='amd64'}
        Assert-CompatibilitySource $compatFolder $facts
        $facts.Windows11=$false; $rejected=$false; try { Assert-CompatibilitySource $compatFolder $facts } catch { $rejected=$true }; if (-not $rejected) { throw 'Windows-10-/Server-Abbild akzeptiert.' }
        $facts.Windows11=$true
        $xml=New-CompatibilityAnswer 'amd64'; Write-CompatibilityAnswer $compatFolder $xml
        if ([IO.File]::ReadAllText((Join-Path $compatFolder 'autounattend.xml')) -cne $xml) { throw 'Antwortdatei wurde nicht korrekt gespeichert.' }
        $rejected=$false; try { Write-CompatibilityAnswer $compatFolder 'replacement' } catch { $rejected=$true }; if (-not $rejected) { throw 'Antwortdatei wurde ersetzt.' }
        if ([IO.File]::ReadAllText((Join-Path $compatFolder 'autounattend.xml')) -cne $xml) { throw 'Vorhandene Antwortdatei veraendert.' }
        $rejected=$false; try { Assert-CompatibilitySource $compatFolder $facts } catch { $rejected=$true }; if (-not $rejected) { throw 'Vorhandene Antwortdatei ueberschrieben.' }
    } finally { Remove-Item -LiteralPath (Join-Path $compatFolder 'autounattend.xml') -ErrorAction SilentlyContinue; [IO.Directory]::Delete($compatFolder) }
    Write-Output 'PASS: Windows 11 answer file for amd64/arm64, three scoped WinPE checks, invalid architecture/non-client and answer-file collision rejected. Host registry unchanged.'
    $request = [pscustomobject]@{Number=8; UniqueId='TEST-USB'; Size=16000000000; Serial='123'}
    $good = @{Number=8; UniqueId='TEST-USB'; Size=16000000000; SerialNumber='123'; BusType='USB'; IsBoot=$false; IsSystem=$false; IsReadOnly=$false; IsOffline=$false}
    Assert-Target ([pscustomobject]$good) $request
    $cases = @{BusType='SATA'; IsBoot=$true; IsSystem=$true; IsReadOnly=$true; IsOffline=$true; UniqueId='OTHER'; Size=1; SerialNumber='OTHER'; Number=7}
    foreach ($key in $cases.Keys) {
        $bad = $good.Clone(); $bad[$key] = $cases[$key]; $rejected = $false
        try { Assert-Target ([pscustomobject]$bad) $request } catch { $rejected = $true }
        if (-not $rejected) { throw "Schutztest fehlgeschlagen: $key" }
    }
    $testFile = Join-Path ([IO.Path]::GetTempPath()) ('Startwerk-test-' + [guid]::NewGuid() + '.img')
    try {
        $data = New-Object byte[] 4096; [IO.File]::WriteAllBytes($testFile,$data)
        $rejected=$false; try { [StartwerkNative]::ValidateImage($testFile,8192,512) } catch { $rejected=$true }
        if (-not $rejected) { throw 'Leeres Abbild akzeptiert' }
        $data[510]=0x55; $data[511]=0xAA; $data[450]=0x83; $data[454]=1; $data[458]=1; [IO.File]::WriteAllBytes($testFile,$data)
        [StartwerkNative]::ValidateImage($testFile,8192,512)
        $rejected=$false; try { [StartwerkNative]::ValidateImage($testFile,1024,512) } catch { $rejected=$true }
        if (-not $rejected) { throw 'Zu kleines Ziel akzeptiert' }
        $rejected=$false; try { [StartwerkNative]::ValidateImage($testFile,8192,123) } catch { $rejected=$true }
        if (-not $rejected) { throw 'Sektorgroesse nicht validiert' }
        $data[450]=7; $data[466]=239; $data[454]=0; $data[455]=8; $data[476]=1
        [IO.File]::WriteAllBytes($testFile,$data)
        $rejected=$false; try { [StartwerkNative]::ValidateImage($testFile,8192,4096) } catch { $rejected=$true }
        if (-not $rejected) { throw 'Multi-Boot auf 4Kn akzeptiert' }
        [StartwerkNative]::ValidateImage($testFile,8192,512)
        Write-Output 'PASS: Multi-Boot layout restricted to 512-byte logical sectors.'
        $eventName='Local\Startwerk-Test-'+[guid]::NewGuid().ToString('N')
        $signal=[Threading.EventWaitHandle]::new($true,[Threading.EventResetMode]::ManualReset,$eventName)
        try {
            if ([StartwerkNative]::WriteRaw($testFile,-1,8192,512,[string[]]@(),$true,$eventName,$false)) {throw 'Abbruch des IMG-Auftrags ignoriert'}
            $clock=[Diagnostics.Stopwatch]::StartNew()
            if ([StartwerkNative]::TransferFile($testFile,'',0,4096,$clock,$eventName)) {throw 'Abbruch der Dateipruefung ignoriert'}
            $signal.Reset() | Out-Null
            if ([StartwerkNative]::TransferFile($testFile,'',0,4096,$clock,$eventName) -ne (Get-FileHash $testFile).Hash) {throw 'Lesetest fehlgeschlagen'}
            Write-Output 'PASS: raw cancellation before device access, file cancellation and readback.'
        } finally { $signal.Dispose() }
        $final=[StartwerkNative]::FinalPath($testFile)
        if ($final -notmatch '^\\\\\?\\[A-Za-z]:\\') { throw "Ungueltige Pfadaufloesung: $final" }
        $copy=$testFile+'.copy'
        try {
            $clock=[Diagnostics.Stopwatch]::StartNew()
            $expected=(Get-FileHash -LiteralPath $testFile).Hash
            $digest=[StartwerkNative]::TransferFile($testFile,$copy,0,$data.Length,$clock)
            if ($digest -cne $expected -or (Get-FileHash -LiteralPath $copy).Hash -cne $expected) { throw 'Dateitransfer oder Pruefsumme falsch.' }
            $read=[StartwerkNative]::TransferFile($copy,'',0,$data.Length,$clock)
            if ($read -cne $expected) { throw 'Ruecklese-Pruefsumme falsch.' }
        } finally { Remove-Item -LiteralPath $copy -ErrorAction SilentlyContinue }
    } finally { Remove-Item -LiteralPath $testFile -ErrorAction SilentlyContinue }
    Write-Output 'PASS: USB guard (9 rejection cases), image validation (4 cases), final source path. No device writes.'
    $layout=[pscustomobject]@{PartitionStyle='MBR';Size=16MB}
    $pseudoPartition=[pscustomobject]@{Offset=0;Size=16MB;DriveLetter=[char]0}
    if (!(Test-UnformattedRemovableLayout $layout @($pseudoPartition))) { throw 'Unformatierte Gesamtpartition nicht erkannt.' }
    foreach ($different in @(
        @(@{Offset=512;Size=16MB;DriveLetter=[char]0}),
        @(@{Offset=0;Size=15MB;DriveLetter=[char]0}),
        @(@{Offset=0;Size=16MB;DriveLetter='H'}),
        @($pseudoPartition,$pseudoPartition)
    )) {
        if (Test-UnformattedRemovableLayout $layout @($different)) { throw 'Normales Partitionslayout als Gesamtpartition erkannt.' }
    }
    $layout.PartitionStyle='GPT'
    if (Test-UnformattedRemovableLayout $layout @($pseudoPartition)) { throw 'GPT als unformatierte Gesamtpartition erkannt.' }
    if (Test-ClearedRemovableLayout $layout @()) { throw 'GPT als leerer MBR erkannt.' }
    $layout.PartitionStyle='MBR'
    if (!(Test-ClearedRemovableLayout $layout @())) { throw 'Leerer MBR nach Clear-Disk nicht erkannt.' }
    if (!(Test-ClearedRemovableLayout $layout @($pseudoPartition))) { throw 'Gesamtpartition nach Clear-Disk nicht erkannt.' }
    if (Test-ClearedRemovableLayout $layout @([pscustomobject]@{Offset=1MB;Size=15MB;DriveLetter='H'})) { throw 'Echte Partition als geleerter Datentraeger erkannt.' }
    Write-Output 'PASS: empty removable MBR after Clear-Disk accepted; GPT and real partitions excluded.'
    Write-Output 'PASS: removable whole-disk layout recognized and ordinary partitions excluded.'
    $memory=New-Object IO.MemoryStream
    try {
        $null=[StartwerkNative]::TestCapacity($memory,(4MB+512),512,[Action[string]]{param($message)})
        $rejected=$false
        try {
            $null=[StartwerkNative]::TestCapacity($memory,(4MB+512),512,[Action[string]]{
                param($message)
                if ($message.StartsWith('Testdaten werden')) {
                    $memory.Position=0
                    $first=$memory.ReadByte()
                    $memory.Position=0
                    $memory.WriteByte([byte]($first -bxor 255))
                }
            })
        } catch {
            if ($_.Exception.ToString() -notmatch 'Datenfehler ab Byte 0') { throw }
            $rejected=$true
        }
        if (!$rejected) { throw 'Kapazitaetstest hat eine manipulierte Testdatei akzeptiert.' }
    } finally { $memory.Dispose() }
    Write-Output 'PASS: full-capacity pattern with partial last block; altered readback rejected. No device writes.'
    foreach ($phase in @('before-write','write','read')) {
        $memory=New-Object IO.MemoryStream
        $state=[pscustomobject]@{Cancel=($phase -eq 'before-write');ReadStarted=$false;ReadBlock=$false}
        try {
            $complete=[StartwerkNative]::TestCapacity($memory,(8MB+512),512,[Action[string]]{
                param($message)
                if ($message.StartsWith('Testdaten schreiben:') -and $phase -eq 'write') { $state.Cancel=$true }
                if ($message.StartsWith('Testdaten werden')) { $state.ReadStarted=$true }
                if ($message.StartsWith('Testdaten pruefen:')) { $state.ReadBlock=$true; $state.Cancel=$true }
            },[Func[bool]]{return $state.Cancel})
            $expectedLength=switch ($phase) { 'before-write' {0} 'write' {4MB} 'read' {8MB+512} }
            if ($complete -or $memory.Length -ne $expectedLength -or
                $state.ReadStarted -ne ($phase -eq 'read') -or $state.ReadBlock -ne ($phase -eq 'read')) { throw "Sicherer Abbruch fehlgeschlagen: $phase" }
            if ($phase -eq 'read' -and $memory.Position -ne 4MB) { throw 'Nach dem Abbruch wurden weitere Bloecke gelesen.' }
        } finally { $memory.Dispose() }
    }
    Write-Output 'PASS: capacity cancellation before first write, between writes and between reads. No device writes.'
    exit 0
}

$mountedHere = $false; $imagePath = $null; $sourceLock = $null; $splitFolder = $null
try {
    if (!$PSBoundParameters.ContainsKey('RequestJson')) { $RequestJson=[Console]::ReadLine() }
    $request = $RequestJson | ConvertFrom-Json
    if ($null -eq $request) { throw 'Auftrag fehlt.' }
    if ($request.NativeSplit) {
        $work=[IO.Path]::GetFullPath([string]$request.Work)
        $file=Get-Item -LiteralPath ([string]$request.Path) -ErrorAction Stop
        if ($file.FullName -notmatch '^[A-Za-z]:\\sources\\install\.(esd|wim)$' -or
            [IO.Path]::GetDirectoryName($work) -ine [IO.Path]::GetTempPath().TrimEnd('\') -or
            [IO.Path]::GetFileName($work) -notmatch '^Startwerk-Uefi-[a-f0-9]{32}$' -or
            ((Get-Item -LiteralPath $work -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            @(Get-ChildItem -LiteralPath $work -Force).Count) { throw 'Ungueltiger Arbeitsordner oder Quelle.' }
        $parts=@(Split-WindowsInstallImage $file $work)
        Write-Output "FAT32: $($parts.Count) Windows-Teile erstellt."
        return
    }
    if ($request.InspectOnly) {
        $imagePath = [IO.Path]::GetFullPath([string]$request.Path)
        if ([IO.Path]::GetExtension($imagePath) -ine '.iso') { throw 'Nur ISO-Abbilder koennen schreibgeschuetzt eingebunden werden.' }
        $sourceLock = [IO.File]::Open($imagePath, 'Open', 'Read', 'Read')
        $image = Get-DiskImage -ImagePath $imagePath -ErrorAction Stop
        if (-not $image.Attached) { $image = Mount-DiskImage -ImagePath $imagePath -Access ReadOnly -PassThru; $mountedHere=$true }
        $volume = @($image | Get-Volume)
        if ($volume.Count -ne 1 -or -not $volume[0].DriveLetter) { throw 'ISO-Dateisystem konnte nicht gelesen werden.' }
        Get-ImageFacts "$($volume[0].DriveLetter):\" | ConvertTo-Json -Compress
        return
    }
    if ($request.Windows11Compatibility -and -not $request.Windows) { throw 'Kompatibilitaet ist nur im Windows-USB-Modus moeglich.' }
    $disk = Get-CheckedDisk $request
    $applicationSource = if ($ApplicationPath) { $ApplicationPath } else { $PSCommandPath }
    if ([string]::IsNullOrWhiteSpace($applicationSource)) { throw 'Anwendungspfad fehlt.' }
    Assert-LocalSource $applicationSource $disk.Number
    if ($request.Recheck) {
        $evidence=$request.Recheck
        $volumes=[string[]]@(Get-Volumes $disk.Number)
        if ($evidence.RawSha256) {
            $length=[long]$evidence.RawBytes
            if ($length -le 0 -or $length -gt $disk.Size -or [string]$evidence.RawSha256 -notmatch '^[a-fA-F0-9]{64}$') { throw 'Ungueltige Vergleichsdaten.' }
            $actual=[StartwerkNative]::HashRaw($disk.Number,$length,[int]$disk.LogicalSectorSize,$volumes,[string]$request.CancelEvent)
            if (!$actual) { exit 2 }
            if ($actual -ine $evidence.RawSha256) { throw 'Das geschriebene Abbild hat sich seit der Erstellung veraendert.' }
        } else {
            $entries=@($evidence.Files)
            if (!$entries.Count -or $entries.Count -gt 20000) { throw 'Im Stickpass fehlen Dateipruefsummen.' }
            $dataVolumes=@(Get-Partition -DiskNumber $disk.Number | Where-Object DriveLetter | Get-Volume)
            if ($dataVolumes.Count -ne 1) { throw 'Der Stick muss genau ein lesbares Datenvolume haben.' }
            $root="$($dataVolumes[0].DriveLetter):\"
            $total=[long](($entries | Measure-Object Bytes -Sum).Sum)
            if ($total -le 0) { throw 'Ungueltige Vergleichsgroesse.' }
            $clock=[Diagnostics.Stopwatch]::StartNew()
            $done=0L
            foreach ($entry in $entries) {
                if ([string]$entry.Path -match '(^[\\/]|:|(^|[\\/])\.\.([\\/]|$))' -or
                    [string]::IsNullOrWhiteSpace($entry.Path) -or [string]$entry.Sha256 -notmatch '^[a-fA-F0-9]{64}$' -or [long]$entry.Bytes -lt 0) { throw 'Ungueltiger Dateieintrag im Stickpass.' }
                $file=[IO.Path]::GetFullPath((Join-Path $root $entry.Path))
                if (!$file.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)) { throw 'Dateieintrag liegt ausserhalb des Sticks.' }
                $final=[StartwerkNative]::FinalPath($file)
                if (!$final.StartsWith('\\?\'+$root,[StringComparison]::OrdinalIgnoreCase)) { throw 'Umgeleitete Dateien werden nicht verglichen.' }
                if ((Get-Item -LiteralPath $file).Length -ne [long]$entry.Bytes) { throw "Dateigroesse geaendert: $($entry.Path)" }
                $actual=[StartwerkNative]::TransferFile($file,'',$done,$total,$clock,[string]$request.CancelEvent)
                if (!$actual) { exit 2 }
                if ($actual -ine $entry.Sha256) { throw "Datei geaendert: $($entry.Path)" }
                $done+=[long]$entry.Bytes
            }
        }
        $null=Get-CheckedDisk $request
        Write-Output 'Gespeicherte Daten stimmen mit dem Stickpass ueberein.'
        exit 0
    }
    if ($request.SnapshotPath) {
        $destination=[IO.Path]::GetFullPath([string]$request.SnapshotPath)
        Assert-LocalSource $destination $disk.Number
        $volumes=[string[]]@(Get-Volumes $disk.Number)
        $disk=Get-CheckedDisk $request
        $complete=[StartwerkNative]::CopyForProbe($disk.Number,[long]$disk.Size,[int]$disk.LogicalSectorSize,$volumes,$destination,[string]$request.CancelEvent)
        if (!$complete) { exit 2 }
        exit 0
    }
    if ($request.DeviceAction) {
        if ($request.DeviceAction -notin @('Restore','Test')) { throw 'Unbekannte USB-Aktion.' }
        $volumes=[string[]]@(Get-Volumes $disk.Number)
        $disk=Get-CheckedDisk $request
        if ($request.DeviceAction -eq 'Test') {
            $complete=[StartwerkNative]::TestUsb($disk.Number,[long]$disk.Size,[int]$disk.LogicalSectorSize,$volumes,[string]$request.CancelEvent)
            Update-HostStorageCache
            if (!$complete) { exit 2 }
            Write-Output 'Kapazitaetstest bestanden. Mit Stick wiederherstellen kann der Datenspeicher eingerichtet werden.'
        } else {
            [StartwerkNative]::CheckAvailable($volumes)
            Initialize-RestoredUsb $request
            $disk=Get-CheckedDisk $request
            if ($disk.PartitionStyle -ne 'GPT' -or @(Get-Partition | Where-Object { $_.DiskNumber -eq $disk.Number -and $_.Type -ne 'Reserved' }).Count -ne 0) { throw 'USB-Partitionslayout wurde nicht vollstaendig neu eingerichtet.' }
            $partition=New-Partition -DiskNumber $disk.Number -UseMaximumSize -AssignDriveLetter
            if (!$partition) {
                # The storage provider can finish creating the partition before returning its object.
                Update-HostStorageCache
                $disk=Get-CheckedDisk $request
                $created=@(Get-Partition | Where-Object { $_.DiskNumber -eq $disk.Number -and $_.GptType -eq '{ebd0a0a2-b9e5-4433-87c0-68b6b72699c7}' })
                if ($created.Count -ne 1 -or $created[0].Size -lt $disk.Size - 32MB) { throw 'Die neue USB-Datenpartition konnte nicht eindeutig ermittelt werden.' }
                $partition=$created[0]
            }
            $volume=$partition | Format-Volume -FileSystem exFAT -NewFileSystemLabel 'USB' -Force -Confirm:$false
            if (!$volume.DriveLetter -or $volume.FileSystem -ine 'exFAT' -or $partition.Size -lt $disk.Size - 32MB) { throw 'Datenspeicher konnte nicht vollstaendig eingerichtet werden.' }
            Write-Output "Datenspeicher wiederhergestellt: $($volume.DriveLetter):, exFAT, $([Math]::Round($volume.Size/1GB,2)) GiB."
        }
        exit 0
    }
    $imagePath = [IO.Path]::GetFullPath([string]$request.Path)
    Assert-LocalSource $imagePath $disk.Number
    if ($request.SourceOrigin) { Assert-LocalSource ([IO.Path]::GetFullPath([string]$request.SourceOrigin)) $disk.Number }
    # Keep source immutable throughout all preflight checks and writes.
    $sourceLock = [IO.File]::Open($imagePath, 'Open', 'Read', 'Read')
    if ($sourceLock.Length -eq 0) { throw 'Das Abbild ist leer.' }
    $volumes = [string[]]@(Get-Volumes $disk.Number)
    if (-not $request.Windows) {
        $exact=[bool]$request.ExactHash
        if ($exact) {
            if (!$request.Verify -or $sourceLock.Length -ne $disk.Size -or $disk.LogicalSectorSize -ne $request.ExactSector) {throw 'Zielgeometrie stimmt nicht überein.'}
        } else { [StartwerkNative]::ValidateImage($imagePath,[long]$disk.Size,[int]$disk.LogicalSectorSize) }
        $rawDigest=(Get-FileHash -LiteralPath $imagePath -Algorithm SHA256).Hash
        if ($exact -and $rawDigest -ne $request.ExactHash) {throw 'Kopie hat sich verändert.'}
        Write-Output ('STICKPASS_RAW '+(@{RawBytes=$sourceLock.Length;RawSha256=$rawDigest;Files=@()} | ConvertTo-Json -Compress))
        $disk = Get-CheckedDisk $request
        Write-Output 'USB-Ziel geprueft. Volumes werden gesperrt.'
        $complete=[StartwerkNative]::WriteRaw($imagePath,$disk.Number,[long]$disk.Size,[int]$disk.LogicalSectorSize,$volumes,[bool]$request.Verify,[string]$request.CancelEvent,$exact)
        if (!$complete) { exit 2 }
        Write-Output 'Fertig. Stick vor dem Booten sicher entfernen und neu verbinden.'
    } else {
        if ([IO.Path]::GetExtension($imagePath) -ine '.iso') { throw 'Windows-Modus benoetigt eine Installations-ISO.' }
        $image = Get-DiskImage -ImagePath $imagePath -ErrorAction Stop
        if (-not $image.Attached) { $image = Mount-DiskImage -ImagePath $imagePath -Access ReadOnly -PassThru; $mountedHere=$true }
        $volume = @($image | Get-Volume)
        if ($volume.Count -ne 1 -or -not $volume[0].DriveLetter) { throw 'ISO konnte keinem Laufwerk zugeordnet werden.' }
        $source = "$($volume[0].DriveLetter):\"
        $facts = Get-ImageFacts $source
        if (-not $facts.WindowsInstall) { throw 'Keine unterstuetzte Windows-Installations-ISO erkannt.' }
        $compatibilityXml=$null
        if ($request.Windows11Compatibility) {
            Assert-CompatibilitySource $source $facts
            $compatibilityXml=New-CompatibilityAnswer $facts.Architecture
        }
        $bootMode = [string]$request.BootMode
        Assert-BootMode $bootMode $facts
        $bios = $bootMode -in @('BIOS','Both')
        # Use the Windows-supplied tool, never an executable from the selected ISO.
        $bootsect = Join-Path $env:SystemRoot 'System32\bootsect.exe'
        if ($bios -and -not (Test-Path -LiteralPath $bootsect)) { throw 'Windows bootsect.exe fehlt; BIOS-Erstellung ist auf diesem PC nicht verfuegbar.' }
        $files = @(Get-ChildItem -LiteralPath $source -File -Recurse -Force)
        if ($files.Count -eq 0) { throw 'ISO enthaelt keine Dateien.' }
        $large = @($files | Where-Object { $_.Length -gt 4294967295 })
        $wim = Join-Path $source 'sources\install.wim'
        $esd = Join-Path $source 'sources\install.esd'
        foreach ($file in $large) { if ($file.FullName -notin @($wim,$esd)) { throw "Datei zu gross fuer FAT32: $($file.Name). Nur install.wim und install.esd koennen aufgeteilt werden." } }
        if ($large.Count -gt 0 -and @($files | Where-Object { $_.DirectoryName -ieq (Join-Path $source 'sources') -and $_.Name -match '^install(?:\.wim|\.esd|\d*\.swm)$' }).Count -ne 1) {
            throw 'Mehrere Windows-Installationsabbilder gefunden. Eine ISO mit genau einer install.wim oder install.esd verwenden.'
        }
        $partitionSize = [long]([Math]::Min(31GB, [long]$disk.Size - 32MB))
        $total = [long](($files | Measure-Object Length -Sum).Sum)
        $unchangedSize = $total - [long](($large | Measure-Object Length -Sum).Sum)
        if ($partitionSize -lt 1GB -or $unchangedSize + 512MB -gt $partitionSize) { throw 'Zu wenig Platz. Die FAT32-Partition ist maximal 31 GiB gross; 512 MiB Reserve sind erforderlich.' }
        if ($large.Count -gt 0) {
            $splitFolder = Join-Path ([IO.Path]::GetTempPath()) ('Startwerk-split-' + [guid]::NewGuid())
            [IO.Directory]::CreateDirectory($splitFolder) | Out-Null
            $marker = Join-Path $splitFolder 'source-check.tmp'
            [IO.File]::WriteAllText($marker,'preflight'); Assert-LocalSource $marker $disk.Number
            Remove-Item -LiteralPath $marker
            $free = (Get-PSDrive -Name ([IO.Path]::GetPathRoot($splitFolder).Substring(0,1))).Free
            if ($free -lt ($large[0].Length + 1GB)) { throw 'Zu wenig temporaerer Speicher zum Vorbereiten der Windows-Installation.' }
            $splitFiles = @(Split-WindowsInstallImage $large[0] $splitFolder)
            $splitSize = [long](($splitFiles | Measure-Object Length -Sum).Sum)
            if ($unchangedSize + $splitSize + 512MB -gt $partitionSize) { throw 'Die geteilte Windows-Installation passt nicht auf das Ziel.' }
        }
        [StartwerkNative]::CheckAvailable($volumes)
        Write-Output "USB $($disk.Number): Partitionstabelle wird neu erstellt ..."
        $style = if ($bootMode -eq 'UEFI') { 'GPT' } else { 'MBR' }
        $stopSignal=[Threading.EventWaitHandle]::OpenExisting([string]$request.CancelEvent)
        try { if ($stopSignal.WaitOne(0)) { exit 2 } } finally { $stopSignal.Dispose() }
        Initialize-RestoredUsb $request $style
        $disk = Get-CheckedDisk $request
        if ($disk.PartitionStyle -ne $style) { throw 'USB-Partitionsstil stimmt nicht mit dem gewaehlten Startmodus ueberein.' }
        if ($style -eq 'GPT') {
            $partition = New-Partition -DiskNumber $request.Number -Size $partitionSize -AssignDriveLetter -GptType '{c12a7328-f81f-11d2-ba4b-00a0c93ec93b}'
        } else {
            $partition = New-Partition -DiskNumber $request.Number -Size $partitionSize -AssignDriveLetter -IsActive
        }
        $formatted = $partition | Format-Volume -FileSystem FAT32 -NewFileSystemLabel 'STARTWERK' -Force -Confirm:$false
        $destination = "$($formatted.DriveLetter):\"
        if (-not $formatted.DriveLetter) { throw 'USB-Ziel hat keinen Laufwerksbuchstaben erhalten.' }
        if ($bios) {
            $current = Get-CheckedDisk $request
            $assigned = @(Get-Partition -DriveLetter $formatted.DriveLetter -ErrorAction Stop)
            if ($assigned.Count -ne 1 -or $assigned[0].DiskNumber -ne $current.Number) { throw 'USB-Laufwerksbuchstabe hat sich geaendert.' }
            Write-Output 'BIOS-Bootcode wird auf das ausgewaehlte USB-Ziel geschrieben ...'
            & $bootsect /nt60 "$($formatted.DriveLetter):" /mbr
            if ($LASTEXITCODE -ne 0) { throw "BIOS-Bootcode konnte nicht geschrieben werden (Code $LASTEXITCODE)." }
        }
        Write-Output 'Windows-Dateien werden kopiert ...'
        $copied = 0
        $evidence=New-Object 'Collections.Generic.List[object]'
        $transferTotal=$unchangedSize
        if ($large.Count -gt 0) { $transferTotal+=$splitSize }
        $transferDone=0L
        $transferClock=[Diagnostics.Stopwatch]::StartNew()
        foreach ($file in $files) {
            if ($file.Length -gt 4294967295) { continue }
            $relative = $file.FullName.Substring($source.Length)
            $target = Join-Path $destination $relative
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
            $digest=[StartwerkNative]::TransferFile($file.FullName,$target,$transferDone,$transferTotal,$transferClock,[string]$request.CancelEvent)
            if (!$digest) { exit 2 }
            $evidence.Add([pscustomobject]@{Path=$relative;Bytes=$file.Length;Sha256=$digest})
            $transferDone+=$file.Length
            $copied++
            if ($copied % 100 -eq 0) { Write-Output "$copied / $($files.Count) Dateien kopiert" }
        }
        if ($large.Count -gt 0) {
            foreach ($file in $splitFiles) {
                $relative='sources\'+$file.Name
                $digest=[StartwerkNative]::TransferFile($file.FullName,(Join-Path $destination $relative),$transferDone,$transferTotal,$transferClock,[string]$request.CancelEvent)
            if (!$digest) { exit 2 }
                $evidence.Add([pscustomobject]@{Path=$relative;Bytes=$file.Length;Sha256=$digest})
                $transferDone+=$file.Length
            }
        }
        if ($compatibilityXml) {
            Write-CompatibilityAnswer $destination $compatibilityXml
            $answerPath=Join-Path $destination 'autounattend.xml'
            $evidence.Add([pscustomobject]@{Path='autounattend.xml';Bytes=(Get-Item -LiteralPath $answerPath).Length;Sha256=(Get-FileHash -LiteralPath $answerPath).Hash})
            Write-Output 'Windows-11-Kompatibilitaet vorbereitet: TPM/Secure Boot/RAM beim USB-Start; keine CPU-Emulation, keine Update-Garantie.'
        }
        if ($request.Verify) {
            Write-Output 'Dateien werden mit SHA-256 verglichen ...'
            $transferDone=0L
            $transferTotal=[long](($evidence | Measure-Object Bytes -Sum).Sum)
            $transferClock.Restart()
            foreach ($entry in $evidence) {
                $actual=[StartwerkNative]::TransferFile((Join-Path $destination $entry.Path),'',$transferDone,$transferTotal,$transferClock,[string]$request.CancelEvent)
            if (!$actual) { exit 2 }
                if ($actual -cne $entry.Sha256) { throw "Datenpruefung fehlgeschlagen: $($entry.Path)" }
                $transferDone+=$entry.Bytes
            }
        }
        foreach ($entry in $evidence) { Write-Output ('STICKPASS_FILE '+($entry | ConvertTo-Json -Compress)) }
        if ($bootMode -in @('UEFI','Both')) {
            $hasX64Efi=Test-Path -LiteralPath (Join-Path $destination 'efi\boot\bootx64.efi') -PathType Leaf
            Write-Output "STICKPASS_X64_EFI $hasX64Efi"
        }
        Write-Output "Windows-USB fertig: $bootMode / $style / FAT32. Restlicher Platz bleibt unpartitioniert."
    }
    exit 0
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
} finally {
    if ($mountedHere -and $imagePath) { Dismount-DiskImage -ImagePath $imagePath -ErrorAction SilentlyContinue | Out-Null }
    if ($null -ne $sourceLock) { $sourceLock.Dispose() }
    if ($splitFolder -and (Test-Path -LiteralPath $splitFolder)) {
        # This is the exact GUID directory created above, never an inferred disk path.
        $fullSplit = [IO.Path]::GetFullPath($splitFolder)
        $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
        if ($fullSplit.StartsWith($tempRoot,[StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($fullSplit) -match '^Startwerk-split-[0-9a-f-]{36}$') { Remove-Item -LiteralPath $fullSplit -Recurse -Force -ErrorAction SilentlyContinue }
    }
}
