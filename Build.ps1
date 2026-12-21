param([switch]$RefreshCatalog,[switch]$CatalogOnly)
$ErrorActionPreference='Stop'
$ws=(Get-Item "$PSScriptRoot/../..").FullName
if(!(Test-Path "$ws/91-Development-Tools/Release-OBS.ps1")){$ws=$PSScriptRoot}
New-Item -ItemType Directory "$ws/90-Releases/Local" -Force|Out-Null
$work="$ws/.sj-stage/manager024"
$stage="$work/distribution"
New-Item -ItemType Directory $stage -Force|Out-Null
if($RefreshCatalog -or $CatalogOnly){
 $items=(Get-Content "$ws/VERSIONS.json" -Raw|ConvertFrom-Json).projects
 $legacy=@('','camera-mix-hybrid','obs-multiview-plus','','sunjoo-auto-chroma','scene-anchor','','sunjoo-media-cue-filter','','downstream-keyer')
 $rows=foreach($r in Import-Csv "$ws/90-Releases/GitHub.csv"){
  $i=[int]$r.id
  if($i -notin 0,1,2,4,5,6,7,8,9 -or $r.private -ne 'false' -or $r.asset -notlike 'SJ-*.zip'){continue}
  $m=if($i -eq 0){'sj-audio-router'}else{[string]$items[$i].module}
  $file="$ws/$($r.local)"
  if((Get-FileHash $file).Hash -ne $r.sha256){throw $file}
  $dh='';$stamp=0;$required=@()
  if($m){
   $zip=[IO.Compression.ZipFile]::OpenRead($file)
   try{
    $prefix="plugins/$m/"
    $entry=$zip.GetEntry("$prefix$m.dll")
    $required=@($zip.Entries|Where-Object {$_.FullName.StartsWith($prefix) -and $_.Name -and $_ -ne $entry}|ForEach-Object {$_.FullName.Substring($prefix.Length)})
    $s=$entry.Open();$mem=[IO.MemoryStream]::new()
    try{
     $s.CopyTo($mem);$dh=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($mem.ToArray()))
     $mem.Position=0;$reader=[Reflection.PortableExecutable.PEReader]::new($mem)
     try{$stamp=$reader.PEHeaders.CoffHeader.TimeDateStamp}finally{$reader.Dispose()}
    }finally{$s.Dispose();$mem.Dispose()}
   }finally{$zip.Dispose()}
  }
  [ordered]@{Name=$r.product;Module=$m;Legacy=$legacy[$i];Repo=$r.repo;Tag=$r.tag;Version=$r.version;Asset=$r.asset;Hash=$r.sha256;Dll=$dh;Stamp=$stamp;Required=$required}
 }
 $pro=Get-Content "$ws/90-Releases/Controller-Pro.json" -Raw|ConvertFrom-Json
 $rows+=[ordered]@{Name='SJ-Controller Pro';Module='';Legacy='';Repo=$pro.repo;Tag=$pro.tag;Version=$pro.version;Asset=$pro.file;Hash=$pro.sha256;Dll=''}
 if($rows.Count -ne 10){throw 'catalog count'}
 $rows+=@((Get-Content "$PSScriptRoot/catalog.json" -Raw|ConvertFrom-Json)|Where-Object Name -eq 'SJ-Tally Hub')
 if($CatalogOnly){return $rows}
 $rows|ConvertTo-Json|Set-Content "$PSScriptRoot/catalog.json" -Encoding utf8
}
if($env:OBS_SDK -and $env:OBS_IMPORTS){$opts=@("-DOBS_SDK=$env:OBS_SDK","-DOBS_IMPORTS=$env:OBS_IMPORTS")}else{
$cache=Get-Content "$ws/05-Independent/Media-Cue/build33/CMakeCache.txt"
$opts=$cache|Where-Object {$_ -match '^OBS_(SDK|IMPORTS):PATH='}|ForEach-Object {"-D$_"}
}
cmake -S "$PSScriptRoot/native" -B "$work/native" -G 'Visual Studio 17 2022' -A x64 @opts
if($LASTEXITCODE){throw 'configure'}
cmake --build "$work/native" --config Release
if($LASTEXITCODE){throw 'compile'}

dotnet publish "$PSScriptRoot/SJ-Manager.csproj" -c Release -o "$work/out" -p:NuGetAudit=false "-p:LauncherPath=$work/native/Release/sj-manager.dll"
if($LASTEXITCODE){throw 'publish'}
Copy-Item "$work/out/SJ-Manager.exe" $stage -Force
Copy-Item "$PSScriptRoot/README.md" $stage -Force
$files=Get-ChildItem $stage -Recurse -File|Where-Object Name -ne 'SHA256SUMS.txt'
$files|ForEach-Object {"$((Get-FileHash $_.FullName).Hash)  $([IO.Path]::GetRelativePath($stage,$_.FullName))"}|Set-Content "$stage/SHA256SUMS.txt" -Encoding ascii
$dist="$ws/90-Releases/Local/SJ-Manager-v0.2.10-OBS33-win64.zip"
Compress-Archive "$stage/*" $dist -Force
Get-FileHash $dist
