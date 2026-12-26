param([Parameter(Mandatory)][string]$OutputFolder)
$ErrorActionPreference='Stop'
$src=(Resolve-Path "$PSScriptRoot/../..").Path
$out=(New-Item -ItemType Directory -Force $OutputFolder).FullName
$temp=(New-Item -ItemType Directory (Join-Path $out ("UI-"+[guid]::NewGuid().ToString("N")))).FullName
Get-ChildItem -LiteralPath $src -File | Where-Object Extension -In '.cs','.xaml','.csproj','.png','.manifest','.ps1','.pem','.txt' | Copy-Item -Destination $temp
Copy-Item "$PSScriptRoot/Dialogs.cs" $temp
function Set-TestFixture([string]$File,[string]$From,[string]$To){
    $path=Join-Path $temp $File
    $s=[IO.File]::ReadAllText($path)
    if(!$s.Contains($From)){throw "Fixture missing in $File"}
    [IO.File]::WriteAllText($path,$s.Replace($From,$To))
}
# Offline fixtures in a separate build. Never start discovery, log in or write to a device.
Set-TestFixture 'App.xaml.cs' 'if(e.Args.Length>=2&&e.Args[0]=="--iso-page-test")' 'if(e.Args.Length==2&&e.Args[0]=="--dialogs"){ShutdownMode=ShutdownMode.OnExplicitShutdown;base.OnStartup(e);try{new MainWindow().TestDialogs(e.Args[1]);Shutdown(0);}catch(Exception ex){File.WriteAllText(Path.Combine(e.Args[1],"Error.txt"),ex.ToString());Shutdown(1);}return;}if(e.Args.Length>=2&&e.Args[0]=="--iso-page-test")'
Set-TestFixture 'MainWindow.Assistant.cs' 'dialog.Loaded+=async(_,_)=>await Run(async token=>{Accounts();await Catalog(token);});' ''
Set-TestFixture 'MainWindow.StickPass.cs' 'history=passHistory.Load();' 'history=[];'
Set-TestFixture 'IsoDownloadWindow.xaml.cs' 'if(windows)await EnsureMicrosoft();else await FindLinux();' 'await Task.CompletedTask;'
Set-TestFixture 'WebsiteWindow.xaml.cs' 'Loaded+=async(_,_)=>await Refresh(false);' ''
Set-TestFixture 'MainWindow.Extras.cs' 'Reset();dialog.ShowDialog();' 'Reset();for(int i=0;i<128;i++)Draw(new UsbRate(i>=64,(i>=64?110:52)+9*Math.Sin(i*.24),100));status.Text="Simulation · 64 MiB Vergleichsdaten";dialog.ShowDialog();'
dotnet build "$temp/Startwerk.csproj" -c Release
if($LASTEXITCODE){throw "Build failed"}
dotnet "$temp/bin/Release/net10.0-windows/Startwerk.dll" --dialogs $out
if($LASTEXITCODE){Get-Content "$out/Error.txt" -TotalCount 10;throw "Dialog test failed"}
Get-Content "$out/Dialoge.txt" -Tail 3
