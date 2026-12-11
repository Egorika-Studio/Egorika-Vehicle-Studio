param(
    [Parameter(Mandatory)][string]$CodeWalkerDirectory,
    [Parameter(Mandatory)][string]$ValidatedExecutable,
    [string]$TutorialDirectory,
    [Parameter(Mandatory)][string]$InnoSetupCompiler,
    [string]$ThumbnailDirectory = (Join-Path $PSScriptRoot 'dist/thumbnails'),
    [ValidateSet('stable','beta')][string]$Channel = 'stable',
    [int]$BetaNumber = 0,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VERSION') -Raw).Trim()
. (Join-Path $PSScriptRoot 'packaging/ClientProfile.ps1')
$clientProfile = Get-VehicleClientProfile $version $Channel $BetaNumber
$output = if($OutputDirectory){[IO.Path]::GetFullPath($OutputDirectory)}elseif($clientProfile.IsBeta){Join-Path $PSScriptRoot 'dist/beta'}else{Join-Path $PSScriptRoot 'dist'}
$stage = Join-Path $output ('v' + $clientProfile.PackageVersion)
New-Item -ItemType Directory -Path $stage -Force | Out-Null
& (Join-Path $PSScriptRoot 'package-local.ps1') -CodeWalkerDirectory $CodeWalkerDirectory `
    -ValidatedExecutable $ValidatedExecutable -TutorialDirectory $TutorialDirectory -ThumbnailDirectory $ThumbnailDirectory -ReadmePath (Join-Path $PSScriptRoot 'README.md') -Channel $Channel -BetaNumber $BetaNumber -OutputDirectory $output
$zip = Join-Path $stage 'EgorikaVehicleStudio-Windows-x64.zip'
Copy-Item -LiteralPath (Join-Path $output ("EgorikaVehicleStudio-"+$clientProfile.PackageVersion+"-local-Windows-x64.zip")) -Destination $zip -Force
Copy-Item -LiteralPath $ValidatedExecutable -Destination (Join-Path $stage 'EgorikaVehicleStudio.exe') -Force
$files = Join-Path $stage ('install-files-' + [guid]::NewGuid().ToString('N'))
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($zip, $files)
Copy-Item -LiteralPath (Join-Path $files 'assets/tutorial/comet6.rpf') -Destination (Join-Path $stage 'comet6.rpf')
$include = Join-Path $stage 'package-files.iss'
$lines = foreach ($file in Get-ChildItem -LiteralPath $files -File -Recurse | Sort-Object FullName) {
    $relative = $file.FullName.Substring($files.Length + 1)
    if ($relative -eq 'START-HERE.md') { continue }
    if ($relative -match '["\r\n]' -or $relative -match '(^|[\\/])\.\.([\\/]|$)') { throw 'Invalid package filename.' }
    $destination = Split-Path $relative -Parent
    $destination = if ($destination) { '{app}\' + $destination } else { '{app}' }
    '#ifdef OfflinePackageDirectory'
    ('Source: "{#FileSource}\' + $relative + '"; DestDir: "' + $destination + '"; Flags: ignoreversion')
    '#else'
    ('Source: "{#FileSource}\' + $relative + '"; DestDir: "' + $destination + '"; Flags: external ignoreversion; ExternalSize: ' + $file.Length)
    '#endif'
}
[IO.File]::WriteAllLines($include, $lines, [Text.UTF8Encoding]::new($true))
if(!$clientProfile.IsBeta){ & (Join-Path $PSScriptRoot 'package-online-setup.ps1') -PackageZip $zip -Version $version -InnoSetupCompiler $InnoSetupCompiler -PackageFilesInclude $include }
& (Join-Path $PSScriptRoot 'package-online-setup.ps1') -PackageZip $zip -Version $version -InnoSetupCompiler $InnoSetupCompiler -PackageFilesInclude $include -OfflinePackageDirectory $files -Channel $Channel -BetaNumber $BetaNumber
$verification = Join-Path $stage 'verification-engine'
New-Item -ItemType Directory -Path $verification -Force | Out-Null
$verifyArgs=@('/Qp',"/O$verification",("/DAppVersion="+$clientProfile.AssemblyVersion),"/DPackageFilesInclude=$include","/DOfflinePackageDirectory=$files",'/DVerificationInstall=1')
$verifyArgs+=("/DClientVersionMS="+$clientProfile.VersionMS),("/DClientVersionLS="+$clientProfile.VersionLS)
if($clientProfile.IsBeta){$verifyArgs+='/DBetaInstall=1'}
& $InnoSetupCompiler @verifyArgs (Join-Path $PSScriptRoot 'packaging/vehicle-studio.iss')
if ($LASTEXITCODE -ne 0) { throw 'Verification installer compilation failed.' }
Get-ChildItem -LiteralPath $stage -File | Select-Object Name, Length
