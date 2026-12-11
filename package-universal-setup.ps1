param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist/universal'),
    [string]$BootstrapVersion = '1.0.0.1',
    [string]$ValidatedExecutable
)
$ErrorActionPreference='Stop'
if($BootstrapVersion -notmatch '^\d+\.\d+\.\d+\.\d+$'){throw 'BootstrapVersion must have four numeric components.'}
$output=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$framework=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$packaging=Join-Path $PSScriptRoot 'packaging'
$assets=Join-Path $packaging 'setup-assets'
$versionSource=Join-Path $output ('UniversalVersion-'+[guid]::NewGuid().ToString('N')+'.cs')
$target=Join-Path $output 'EgorikaVehicleStudio-UniversalSetup-Windows-x64.exe'
$stage=Join-Path $output ('universal-package-'+[guid]::NewGuid().ToString('N'))
try{
    if($ValidatedExecutable){
        $validated=(Resolve-Path -LiteralPath $ValidatedExecutable).Path
        $identity=[Reflection.AssemblyName]::GetAssemblyName($validated)
        if($identity.Name -ne 'EgorikaVehicleStudio-UniversalSetup-Windows-x64' -or $identity.Version -ne [Version]$BootstrapVersion){throw 'Validated universal installer identity mismatch.'}
        if(![string]::Equals($validated,$target,[StringComparison]::OrdinalIgnoreCase)){Copy-Item -LiteralPath $validated -Destination $target -Force}
    }else{
    [IO.File]::WriteAllText($versionSource,'[assembly:System.Reflection.AssemblyVersion("'+$BootstrapVersion+'")]'+[Environment]::NewLine+'[assembly:System.Reflection.AssemblyFileVersion("'+$BootstrapVersion+'")]')
    $references=@('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll') | ForEach-Object {'/r:'+(Join-Path $framework ('WPF/'+$_))}
    & (Join-Path $framework 'csc.exe') /nologo /target:winexe /platform:x64 /define:UNIVERSAL_SETUP "/out:$target" `
        "/win32icon:$PSScriptRoot/Egorika.ico" @references "/r:$framework/System.Xaml.dll" `
        "/r:$framework/System.Windows.Forms.dll" "/r:$framework/System.Web.Extensions.dll" `
        "/resource:$packaging/OnlineSetup.xaml,layout" "/resource:$assets/egorika-setup-wordmark.png,wordmark" `
        "/resource:$assets/SourceSans3-Regular.ttf,regular" "/resource:$assets/SourceSans3-Light.ttf,light" `
        "/resource:$assets/LICENSE.md,SourceSans3-License.md" $versionSource (Join-Path $packaging 'OnlineSetup.cs') (Join-Path $packaging 'UniversalRelease.cs') (Join-Path $PSScriptRoot 'ReliableDownload.cs')
    if($LASTEXITCODE -ne 0){throw 'Universal installer compilation failed.'}
    }
    New-Item -ItemType Directory -Path $stage | Out-Null
    Copy-Item -LiteralPath $target,(Join-Path $PSScriptRoot 'LICENSE') -Destination $stage
    Copy-Item -LiteralPath (Join-Path $packaging 'UNIVERSAL-INSTALL.txt') -Destination (Join-Path $stage 'INSTALL.txt')
    Copy-Item -LiteralPath (Join-Path $assets 'LICENSE.md') -Destination (Join-Path $stage 'SourceSans3-LICENSE.md')
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive=Join-Path $output 'EgorikaVehicleStudio-UniversalInstaller-GTA5-Mods.zip'
    if(Test-Path -LiteralPath $archive){Remove-Item -LiteralPath $archive}
    [IO.Compression.ZipFile]::CreateFromDirectory($stage,$archive,[IO.Compression.CompressionLevel]::Optimal,$false)
    Get-Item -LiteralPath $target
    Get-Item -LiteralPath $archive
}finally{
    if(Test-Path -LiteralPath $versionSource){Remove-Item -LiteralPath $versionSource}
    $fullStage=[IO.Path]::GetFullPath($stage);$fullOutput=$output.TrimEnd('\')+'\'
    if(!$fullStage.StartsWith($fullOutput,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe universal package stage.'}
    if(Test-Path -LiteralPath $fullStage){Remove-Item -LiteralPath $fullStage -Recurse -Force}
}
