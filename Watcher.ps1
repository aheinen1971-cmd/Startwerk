param([string]$Folder=(Join-Path $env:LOCALAPPDATA 'Startwerk'),[switch]$Sample)
$ErrorActionPreference='Stop'
[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
$sites=@{
 'Windows 11'=@('https://www.microsoft.com/de-de/software-download/windows11','(?i)\b2\dH[12]\b')
 'Debian'=@('https://cdimage.debian.org/debian-cd/current/amd64/iso-cd/','debian-[0-9.]+-amd64-netinst.iso')
 'Ubuntu'=@('https://releases.ubuntu.com/','\d{2}\.\d{2}(\.\d+)?/')
 'Linux Mint'=@('https://linuxmint.com/download.php','Linux Mint \d+(\.\d+)?')
 'Startwerk'=@('https://api.github.com/repos/aheinen1971-cmd/Startwerk/releases/latest','"tag_name"\s*:\s*"v?[0-9.]+')
 'Sicherheit'=@('https://api.github.com/advisories?per_page=1','GHSA-[a-z0-9-]+')
}
$rows=@()
foreach($key in $sites.Keys){
 try{
    $url=$sites[$key][0]
    $response=Invoke-WebRequest -UseBasicParsing -Uri $url -TimeoutSec 20 -MaximumRedirection 0 -Headers @{'User-Agent'='Startwerk/1.0'}
    $body=$response.Content
    if($body -is [byte[]]){$body=[Text.Encoding]::UTF8.GetString($body)}
    $value=[regex]::Match($body,$sites[$key][1]).Value
    if($key -eq 'Ubuntu'){$value=([regex]::Matches($body,$sites[$key][1])|ForEach-Object {$_.Value.TrimEnd('/')}|Sort-Object {[version]$_} -Descending|Select-Object -First 1)}
    if(!$value){$value='erreichbar, Version offen'}
    if($key -eq 'Startwerk'){$value=($body|ConvertFrom-Json).tag_name}
    $rows+="$key - $value"
 }catch{$rows+="$key - Abruf fehlgeschlagen"}
}
if(!$Sample){
 foreach($url in @(
 #CATALOG
 )){
   try{Invoke-WebRequest -UseBasicParsing -Method Head -Uri $url -TimeoutSec 10 -MaximumRedirection 0 | Out-Null}
   catch{
     try{
       $current=[uri]$url
       for($i=0;$i -lt 5;$i++){
         $req=[Net.HttpWebRequest]::Create($current)
         $req.Timeout=10000
         $req.AllowAutoRedirect=$false
         $req.UserAgent='Mozilla/5.0 (Windows NT 10.0; Win64; x64) Startwerk/1.0'
         $resp=$req.GetResponse()
         try{
           if([int]$resp.StatusCode -eq 200){break}
           if(!$resp.Headers['Location']){throw 'Status'}
           $next=[uri]::new($current,$resp.Headers['Location'])
           if($next.Scheme -ne 'https' -or !$next.IsDefaultPort -or $next.UserInfo -or ($next.Host -replace '^www\.','') -ne (([uri]$url).Host -replace '^www\.','')){throw 'Domain'}
           $current=$next
         }finally{$resp.Dispose()}
       }
       if($i -eq 5){throw 'Redirect'}
     }catch{$rows+="Abruf nicht bestaetigt - $url"}
   }
 }
}
$stale=0
foreach($dir in @("$env:USERPROFILE\Downloads","$Folder\Updates")){
 if(Test-Path -LiteralPath $dir){
   $stale+=@(Get-ChildItem -LiteralPath $dir -File -Filter '*.partial' -Depth 1 -ErrorAction SilentlyContinue | Where-Object LastWriteTime -lt (Get-Date).AddDays(-1)).Count
 }
}
$rows+="Teil-Downloads aelter als 24 Stunden - $stale"
$report=Join-Path $Folder 'watch.txt'
$old=@()
if(Test-Path -LiteralPath $report){$old=@(Get-Content -LiteralPath $report)}
$changes=@($rows|Where-Object {$old.Count -and $_ -notin $old})
$lines=@((Get-Date -Format 'dd.MM.yyyy HH:mm'))+$rows
if($changes.Count){$lines+=@('Geaendert seit letzter Kontrolle')+$changes}
$tmp=$report+'.'+[guid]::NewGuid()
[IO.File]::WriteAllLines($tmp,[string[]]$lines,[Text.Encoding]::UTF8)
Move-Item -LiteralPath $tmp -Destination $report -Force
