using System.Runtime.InteropServices;
using System.Text.Json;

namespace Startwerk;

internal sealed record PcProfile(string Firmware,string Tpm,string Secure,long Memory,string Cpu,string Architecture)
{
    [DllImport("kernel32.dll")]
    static extern bool GetFirmwareType(out int type);
    [DllImport("tbs.dll")]
    static extern uint Tbsi_GetDeviceInfo(uint size,[Out] uint[] info);

    internal static PcProfile Read()
    {
        string mode=GetFirmwareType(out int type)?type switch{1=>"BIOS",2=>"UEFI",_=>"Unbekannt"}:"Unbekannt";
        const string script="""
            $ram=0; $cpu='Unbekannt'; $secure='Unbekannt'; $tpm='Unbekannt'
            try{$ram=(Get-CimInstance Win32_ComputerSystem -OperationTimeoutSec 8).TotalPhysicalMemory}catch{}
            try{$cpu=(Get-CimInstance Win32_Processor -OperationTimeoutSec 8 | Select-Object -First 1).Name}catch{}
            try{if(Confirm-SecureBootUEFI -ErrorAction Stop){$secure='Aktiv'}else{$secure='Inaktiv'}}catch{}
            if($secure -eq 'Unbekannt'){
                try{
                    $value=Get-ItemPropertyValue 'HKLM:\SYSTEM\CurrentControlSet\Control\SecureBoot\State' UEFISecureBootEnabled
                    if($value -eq 1){$secure='Aktiv'}elseif($value -eq 0){$secure='Inaktiv'}
                }catch{}
            }
            [pscustomobject]@{Memory=[long]$ram;Cpu=[string]$cpu;Secure=$secure;Tpm=$tpm}|ConvertTo-Json -Compress
            """;
        using var data=JsonDocument.Parse(Backend.RunPs(script));
        var row=data.RootElement;
        var info=new uint[4];string tpm="Unbekannt";
        try
        {
            if(Tbsi_GetDeviceInfo(16,info)==0)tpm=info[1] switch{2=>"2.0",1=>"1.2",_=>"Nicht erkannt"};
        }
        catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException){}
        return new(mode,tpm,row.GetProperty("Secure").GetString()!,row.GetProperty("Memory").GetInt64(),row.GetProperty("Cpu").GetString()!.Trim(),RuntimeInformation.OSArchitecture.ToString());
    }
    internal int? Preset=>Firmware switch{"UEFI"=>0,"BIOS"=>1,_=>null};
    internal string Report()
    {
        var ram=Memory>0?$"{Memory/1073741824d:F1} GiB":"Unbekannt";
        var text=$"{Cpu} · {Architecture}\nArbeitsspeicher   {ram}\nStartmodus   {Firmware}\nSecure Boot   {Secure}\nTPM-Version   {Tpm}\n\n";
        text+=Preset switch{0=>"Empfehlung für diesen PC: UEFI / GPT.",1=>"Aktueller Startmodus: BIOS / MBR. Prüfe für Windows 11, ob UEFI verfügbar ist.",_=>"Startmodus unbekannt. Bitte im Firmware-Menü prüfen."};
        if(Tpm!="2.0")text+="\nTPM 2.0 ist nicht bestätigt. Prüfe fTPM oder PTT in der Firmware.";
        if(Secure!="Aktiv")text+="\nSecure Boot ist nicht als aktiv bestätigt.";
        if(Memory is >0 and <4294967296)text+="\nWeniger als 4 GiB RAM erkannt.";
        return text+"\n\nDie Empfehlung gilt für diesen PC. CPU-Freigabe, Treiber und vollständige Windows-11-Eignung werden nicht geprüft.";
    }
}
