param([string]$Version=(Get-Content (Join-Path $PSScriptRoot 'VERSION') -Raw).Trim())
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'packaging/TutorialResources.ps1')
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'Expected MAJOR.MINOR.PATCH.'}
$stage=Join-Path $PSScriptRoot ('dist/v'+$Version)
$exe=Join-Path $stage 'EgorikaVehicleStudio.exe'
Test-TutorialPackage (Join-Path $stage 'EgorikaVehicleStudio-Windows-x64.zip')
Get-VerifiedTutorialDirectory $stage | Out-Null
if([Reflection.AssemblyName]::GetAssemblyName($exe).Version -ne [Version]($Version+'.0')){throw 'Application version mismatch.'}
$engine=Join-Path $stage 'VehicleStudioInstallEngine.exe'
$info=[Diagnostics.FileVersionInfo]::GetVersionInfo($engine)
if($info.ProductName.Trim() -ne 'Egorika Vehicle Studio' -or ([Version]($info.ProductVersion.Trim())).ToString(3) -ne $Version){throw 'Expected the production native engine, not the verification engine.'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead((Join-Path $stage 'EgorikaVehicleStudio-Windows-x64.zip'))
try{
    $entry=$zip.GetEntry('runtime/support-version.txt');if(!$entry){throw 'Resource version marker missing.'}
    $reader=[IO.StreamReader]::new($entry.Open());try{if($reader.ReadToEnd().Trim() -ne $Version){throw 'Resource marker version mismatch.'}}finally{$reader.Dispose()}
    $stream=$zip.GetEntry('EgorikaVehicleStudio.exe').Open();$sha=[Security.Cryptography.SHA256]::Create()
    try{$hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','');if($hash -ne (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash){throw 'ZIP application differs from the release EXE.'}}finally{$sha.Dispose();$stream.Dispose()}
    if(@($zip.Entries | Where-Object {$_.FullName -match '^(settings|projects|verification|logs)/'}).Count){throw 'Private/test data found in the portable package.'}
}finally{$zip.Dispose()}
function Asset($path,$name){$file=Get-Item -LiteralPath $path;[ordered]@{name=$name;file=$file.FullName;size=$file.Length;sha256=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()}}
$payload=@((Asset $exe 'EgorikaVehicleStudio.exe'),(Asset (Join-Path $stage 'EgorikaVehicleStudio-Windows-x64.zip') 'EgorikaVehicleStudio-Windows-x64.zip'),(Asset $engine 'VehicleStudioInstallEngine.exe'))
$payload+=Asset (Join-Path $stage 'comet6.rpf') 'comet6.rpf'
$public=@((Asset (Join-Path $PSScriptRoot 'dist/universal/EgorikaVehicleStudio-UniversalSetup-Windows-x64.exe') 'EgorikaVehicleStudio-UniversalSetup-Windows-x64.exe'),(Asset (Join-Path $stage "EgorikaVehicleStudio-$Version-Setup-Windows-x64.exe") 'EgorikaVehicleStudio-Setup-Windows-x64.exe'))
$plan=[ordered]@{repository='Egorika-Studio/Egorika-Vehicle-Studio';version=$Version;published=$false;source_commit_required_before_publication=$true;upload_order=@([ordered]@{tag=('payload-v'+$Version);prerelease=$true;latest=$false;assets=$payload},[ordered]@{tag=('v'+$Version);prerelease=$false;latest=$true;assets=$public})}
$path=Join-Path $stage 'PUBLICATION-PLAN.json'
[IO.File]::WriteAllText($path,($plan | ConvertTo-Json -Depth 8),[Text.UTF8Encoding]::new($false))
Write-Output ('Validated local release plan; no GitHub changes: '+$path)
