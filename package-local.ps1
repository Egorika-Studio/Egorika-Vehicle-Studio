param(
    [Parameter(Mandatory)][string]$CodeWalkerDirectory,
    [string]$ValidatedExecutable,
    [string]$TutorialDirectory,
    [string]$RuntimeDirectory = (Join-Path $PSScriptRoot 'dist/runtime'),
    [string]$SharedTextureDirectory = (Join-Path $PSScriptRoot 'dist/assets/shared'),
    [string]$ThumbnailDirectory = (Join-Path $PSScriptRoot 'dist/thumbnails'),
    [string]$ReadmePath = (Join-Path $PSScriptRoot 'LOCAL-BUILD.md'),
    [ValidateSet('stable','beta')][string]$Channel = 'stable',
    [int]$BetaNumber = 0,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VERSION') -Raw).Trim()
. (Join-Path $PSScriptRoot 'packaging/ClientProfile.ps1')
. (Join-Path $PSScriptRoot 'packaging/TutorialResources.ps1')
$clientProfile = Get-VehicleClientProfile $version $Channel $BetaNumber
$output = if($OutputDirectory){[IO.Path]::GetFullPath($OutputDirectory)}elseif($clientProfile.IsBeta){Join-Path $PSScriptRoot 'dist/beta'}else{Join-Path $PSScriptRoot 'dist'}
$stage = Join-Path $output ('local-build-' + [guid]::NewGuid().ToString('N'))
$build = Join-Path $stage 'compile'
$portable = Join-Path $stage 'portable'
$zip = Join-Path $output ("EgorikaVehicleStudio-"+$clientProfile.PackageVersion+"-local-Windows-x64.zip")
try {
    New-Item -ItemType Directory -Path $portable -Force | Out-Null
    if ($ValidatedExecutable) {
        $ValidatedExecutable = (Resolve-Path -LiteralPath $ValidatedExecutable).Path
        if ([Reflection.AssemblyName]::GetAssemblyName($ValidatedExecutable).Version -ne $clientProfile.AssemblyVersion) { throw 'The validated executable has a different client version.' }
        $buildInfoPath=Join-Path (Split-Path $ValidatedExecutable) 'studio-build.json'
        if(Test-Path -LiteralPath $buildInfoPath){$compiled=Get-Content -LiteralPath $buildInfoPath -Raw|ConvertFrom-Json;if($compiled.channel -ne $Channel -or $compiled.resourceVersion -ne $clientProfile.ResourceVersion -or $compiled.sha256 -ne (Get-FileHash -LiteralPath $ValidatedExecutable).Hash){throw 'The compiled client/resource profile does not match this package.'}}elseif($clientProfile.IsBeta){throw 'Rebuild the beta client with the current build script before packaging.'}
        $assetSource = Join-Path (Split-Path $ValidatedExecutable) 'assets'
    } else {
        & (Join-Path $PSScriptRoot 'build.ps1') -CodeWalkerDirectory $CodeWalkerDirectory -OutputDirectory $build -ExecutableName 'EgorikaVehicleStudio.exe' -Channel $Channel -BetaNumber $BetaNumber
        $ValidatedExecutable = Join-Path $build 'EgorikaVehicleStudio.exe'
        $assetSource = Join-Path $build 'assets'
    }
    $tutorialSource=Get-VerifiedTutorialDirectory $(if($TutorialDirectory){$TutorialDirectory}else{Join-Path $assetSource 'tutorial'})
    Copy-Item -LiteralPath $ValidatedExecutable -Destination (Join-Path $portable 'EgorikaVehicleStudio.exe')
    $runtime = New-Item -ItemType Directory -Path (Join-Path $portable 'runtime')
    foreach ($name in 'CodeWalker.Core.dll', 'SharpDX.dll', 'SharpDX.Mathematics.dll', 'SharpDX.Direct3D11.dll', 'SharpDX.DXGI.dll') {
        $inputPath = Join-Path $RuntimeDirectory $name
        if (!(Test-Path -LiteralPath $inputPath)) { $inputPath = Join-Path $CodeWalkerDirectory $name }
        Copy-Item -LiteralPath $inputPath -Destination $runtime.FullName
    }
    $hash = (Get-FileHash -LiteralPath (Join-Path $runtime 'CodeWalker.Core.dll') -Algorithm SHA256).Hash
    if ($hash -ne '3D2BB91B35CF0D1888C12772A9AF25441ADEA3CCC8510A149FCF0D47C8E71CA8') { throw 'The local package requires the pinned CodeWalker 30 dev46 runtime.' }
    $licenses = New-Item -ItemType Directory -Path (Join-Path $runtime 'licenses')
    [IO.File]::WriteAllText((Join-Path $runtime 'support-version.txt'), $clientProfile.ResourceVersion, [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText((Join-Path $runtime 'client-channel.txt'), $Channel, [Text.UTF8Encoding]::new($false))
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE'), (Join-Path $PSScriptRoot 'SharpDX-LICENSE.txt') -Destination $licenses.FullName
    Copy-Item -Path (Join-Path $RuntimeDirectory 'licenses/*') -Destination $licenses.FullName -Force
    New-Item -ItemType Directory -Path (Join-Path $portable 'assets') | Out-Null
    foreach ($folder in 'fonts', 'ui-icons') { Copy-Item -LiteralPath (Join-Path $assetSource $folder) -Destination (Join-Path $portable 'assets') -Recurse }
    New-Item -ItemType Directory -Path (Join-Path $portable 'assets/tutorial') | Out-Null
    Copy-Item -LiteralPath (Join-Path $tutorialSource 'comet6.rpf') -Destination (Join-Path $portable 'assets/tutorial/comet6.rpf')
    if (!(Get-ChildItem -LiteralPath $SharedTextureDirectory -Filter '*.ytd' -File)) { throw 'Prepare the shared texture library before packaging.' }
    Copy-Item -LiteralPath $SharedTextureDirectory -Destination (Join-Path $portable 'assets/shared') -Recurse
    New-Item -ItemType Directory -Path (Join-Path $portable 'thumbnails') | Out-Null
    Copy-Item -Path (Join-Path $ThumbnailDirectory '*.png') -Destination (Join-Path $portable 'thumbnails')
    Copy-Item -LiteralPath $ReadmePath -Destination (Join-Path $portable 'START-HERE.md')
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
    [IO.Compression.ZipFile]::CreateFromDirectory($portable, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    Test-TutorialPackage $zip
    Get-Item -LiteralPath $zip
}
finally {
    $fullStage = [IO.Path]::GetFullPath($stage)
    $fullOutput = [IO.Path]::GetFullPath($output).TrimEnd('\') + '\'
    if (!$fullStage.StartsWith($fullOutput, [StringComparison]::OrdinalIgnoreCase)) { throw 'Unsafe build directory.' }
    if (Test-Path -LiteralPath $fullStage) { Remove-Item -LiteralPath $fullStage -Recurse -Force }
}
