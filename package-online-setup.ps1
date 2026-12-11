param(
    [Parameter(Mandatory)][string]$PackageZip,
    [string]$Version = (Get-Content (Join-Path $PSScriptRoot 'VERSION') -Raw).Trim(),
    [Parameter(Mandatory)][string]$InnoSetupCompiler,
    [Parameter(Mandatory)][string]$PackageFilesInclude,
    [string]$OfflinePackageDirectory,
    [ValidateSet('stable','beta')][string]$Channel = 'stable',
    [int]$BetaNumber = 0
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'packaging/TutorialResources.ps1')
Test-TutorialPackage ([IO.Path]::GetFullPath($PackageZip))
. (Join-Path $PSScriptRoot 'packaging/ClientProfile.ps1')
$clientProfile=Get-VehicleClientProfile $Version $Channel $BetaNumber
if($clientProfile.IsBeta -and !$OfflinePackageDirectory){throw 'Private beta installation requires a complete offline package.'}
$package = Get-Item -LiteralPath $PackageZip
$hash = (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash
$url = 'https://github.com/'+$clientProfile.Repository+'/releases/download/payload-v'+$clientProfile.PackageVersion+'/EgorikaVehicleStudio-Windows-x64.zip'
$packaging = Join-Path $PSScriptRoot 'packaging'
$assets = Join-Path $packaging 'setup-assets'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$scratch = Join-Path $package.DirectoryName ('setup-build-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
$engine = Join-Path $scratch 'VehicleStudioInstallEngine.exe'
$outputName = if($clientProfile.IsBeta){'EgorikaVehicleStudio-'+$clientProfile.PackageVersion+'-Beta-Setup-Windows-x64.exe'}elseif ($OfflinePackageDirectory) { "EgorikaVehicleStudio-$Version-Setup-Windows-x64.exe" } else { 'EgorikaVehicleStudio-OnlineSetup-Windows-x64.exe' }
$bootstrap = Join-Path $scratch $outputName
try {
    $compilerArgs = @('/Qp', "/O$scratch", ("/DAppVersion="+$clientProfile.AssemblyVersion), "/DPackageFilesInclude=$PackageFilesInclude")
    $compilerArgs+=("/DClientVersionMS="+$clientProfile.VersionMS),("/DClientVersionLS="+$clientProfile.VersionLS)
    if($clientProfile.IsBeta){$compilerArgs+='/DBetaInstall=1'}
    if ($OfflinePackageDirectory) { $compilerArgs += "/DOfflinePackageDirectory=$OfflinePackageDirectory" }
    else { $compilerArgs += "/DOnlinePackageUrl=$url", "/DOnlinePackageHash=$hash" }
    & $InnoSetupCompiler @compilerArgs (Join-Path $packaging 'vehicle-studio.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Installation engine compilation failed.' }
    if ($OfflinePackageDirectory) {
        Copy-Item -LiteralPath $engine -Destination (Join-Path $package.DirectoryName 'VehicleStudioInstallEngine.exe') -Force
    }
    $wpfReferences = @('WindowsBase.dll', 'PresentationCore.dll', 'PresentationFramework.dll') | ForEach-Object { '/r:' + (Join-Path $framework "WPF/$_") }
    $versionSource = Join-Path $scratch 'Version.cs'
    [IO.File]::WriteAllText($versionSource, "[assembly: System.Reflection.AssemblyVersion(""$($clientProfile.AssemblyVersion)"")][assembly: System.Reflection.AssemblyFileVersion(""$($clientProfile.AssemblyVersion)"")]")
    $defines = if ($OfflinePackageDirectory) { '/define:OFFLINE_SETUP' } else { '/define:ONLINE_SETUP' }
    if($clientProfile.IsBeta){$defines='/define:OFFLINE_SETUP,BETA_SETUP'}
    & (Join-Path $framework 'csc.exe') /nologo /target:winexe /platform:x64 $defines "/out:$bootstrap" `
        "/win32icon:$PSScriptRoot/Egorika.ico" @wpfReferences "/r:$framework/System.Xaml.dll" `
        "/r:$framework/System.Windows.Forms.dll" "/resource:$engine,engine" `
        "/resource:$packaging/OnlineSetup.xaml,layout" "/resource:$assets/egorika-setup-wordmark.png,wordmark" `
        "/resource:$assets/SourceSans3-Regular.ttf,regular" "/resource:$assets/SourceSans3-Light.ttf,light" `
        "/resource:$assets/LICENSE.md,SourceSans3-License.md" $versionSource (Join-Path $packaging 'OnlineSetup.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Installer interface compilation failed.' }
    Copy-Item -LiteralPath $bootstrap -Destination $package.DirectoryName -Force
}
finally {
    $safeScratch = [IO.Path]::GetFullPath($scratch)
    $safeStage = [IO.Path]::GetFullPath($package.DirectoryName).TrimEnd('\') + '\'
    if (!$safeScratch.StartsWith($safeStage, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe installer build directory.' }
    if (Test-Path -LiteralPath $safeScratch) { Remove-Item -LiteralPath $safeScratch -Recurse -Force }
}
Get-Item -LiteralPath (Join-Path $package.DirectoryName $outputName)
