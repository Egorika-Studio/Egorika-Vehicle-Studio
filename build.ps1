param(
    [string]$CodeWalkerDirectory,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'),
    [string]$ExecutableName = 'YftViewer.exe',
    [string]$Version = (Get-Content (Join-Path $PSScriptRoot 'VERSION') -Raw).Trim(),
    [ValidateSet('stable','beta')][string]$Channel = 'stable',
    [int]$BetaNumber = 0,
    [string]$TutorialExampleArchive
)
$ErrorActionPreference = 'Stop'
$translationKeys = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($translationLine in [IO.File]::ReadLines((Join-Path $PSScriptRoot 'Translations.txt'))) {
    if ([string]::IsNullOrWhiteSpace($translationLine)) { continue }
    $translationKey = $translationLine.Split([char]0x00A6)[0]
    if (!$translationKeys.Add($translationKey)) { throw ('Duplicate translation key: ' + $translationKey) }
}
$moreKeys = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($translationLine in [IO.File]::ReadLines((Join-Path $PSScriptRoot 'Translations.more.txt'))) {
    if ([string]::IsNullOrWhiteSpace($translationLine)) { continue }
    $fields = $translationLine.Split([char]0x00A6)
    if ($fields.Count -ne 3 -or !$moreKeys.Add($fields[0]) -or @($fields | Where-Object { [string]::IsNullOrWhiteSpace($_) }).Count) { throw ('Invalid additional translation: ' + $translationLine) }
    $placeholders = [regex]::Matches($fields[0], '\{\d+[^}]*\}').Value -join '|'
    foreach ($value in $fields[1..2]) { if (([regex]::Matches($value, '\{\d+[^}]*\}').Value -join '|') -ne $placeholders) { throw ('Translation placeholders differ: ' + $fields[0]) } }
}
if (!$CodeWalkerDirectory) {
    $running = Get-Process '*CodeWalker*' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($running.Path) { $CodeWalkerDirectory = Split-Path $running.Path }
}
if (!$CodeWalkerDirectory -or !(Test-Path (Join-Path $CodeWalkerDirectory 'CodeWalker.Core.dll'))) {
    throw 'Pass -CodeWalkerDirectory with the folder containing CodeWalker.Core.dll.'
}
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$out = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $out | Out-Null
foreach ($assetFolder in @('fonts', 'ui-icons')) {
    $assetTarget = Join-Path $out ('assets/' + $assetFolder)
    New-Item -ItemType Directory -Force $assetTarget | Out-Null
    Copy-Item -Path (Join-Path $PSScriptRoot ('assets/' + $assetFolder + '/*')) -Destination $assetTarget -Force
}
if ($TutorialExampleArchive -and (Test-Path -LiteralPath $TutorialExampleArchive)) {
    $tutorialAssets = Join-Path $out 'assets/tutorial'
    New-Item -ItemType Directory -Force $tutorialAssets | Out-Null
    Copy-Item -LiteralPath $TutorialExampleArchive -Destination (Join-Path $tutorialAssets 'comet6.rpf') -Force
}
$dependencies = Get-ChildItem $CodeWalkerDirectory -File | Where-Object { $_.Name -eq 'CodeWalker.Core.dll' -or $_.Name -like 'SharpDX*.dll' }
foreach ($dependency in $dependencies) {
    $existing = Get-Item (Join-Path $out $dependency.Name) -ErrorAction SilentlyContinue
    if (!$existing -or $existing.Length -ne $dependency.Length -or
        $existing.LastWriteTimeUtc -ne $dependency.LastWriteTimeUtc) {
        Copy-Item -LiteralPath $dependency.FullName -Destination $out
    }
}
Copy-Item (Join-Path $CodeWalkerDirectory 'Notice.txt') $out
$references = @('WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll') | ForEach-Object { '/r:' + (Join-Path $framework "WPF\$_") }
$references += "/r:$framework\System.IO.Compression.dll", "/r:$framework\System.IO.Compression.FileSystem.dll", "/r:$framework\System.Windows.Forms.dll", "/r:$framework\System.Drawing.dll", "/r:$framework\System.Xml.Linq.dll", "/r:$framework\System.Xaml.dll", "/r:$framework\System.Security.dll", "/r:$framework\System.Web.Extensions.dll", "/r:$framework\netstandard.dll"
$references += $dependencies | ForEach-Object { '/r:' + $_.FullName }
if ($Version -notmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') { throw 'Version must be MAJOR.MINOR.PATCH.' }
if (($Channel -eq 'stable' -and $BetaNumber -ne 0) -or ($Channel -eq 'beta' -and ($BetaNumber -lt 1 -or $BetaNumber -ge 65535))) { throw 'Stable builds use revision 0; beta builds require -BetaNumber 1..65534.' }
$assemblyVersion = "$Version.$BetaNumber"
. (Join-Path $PSScriptRoot 'packaging/ClientProfile.ps1')
$clientBuild=Get-VehicleClientProfile $Version $Channel $BetaNumber
$channelDefine = if ($Channel -eq 'beta') { '/define:BETA_CLIENT' } else { '/define:STABLE_CLIENT' }
$versionSource = Join-Path $out ('AssemblyVersion-' + [guid]::NewGuid() + '.cs')
try {
    Set-Content -LiteralPath $versionSource -Encoding ascii "[assembly: System.Reflection.AssemblyVersion(""$assemblyVersion"")][assembly: System.Reflection.AssemblyFileVersion(""$assemblyVersion"")][assembly: System.Reflection.AssemblyMetadata(""VehicleStudioResources"",""$($clientBuild.ResourceVersion)"")][assembly: System.Reflection.AssemblyMetadata(""VehicleStudioCompatibleResources"",""$($clientBuild.CompatibleResources)"")]"
& (Join-Path $framework 'csc.exe') /nologo /target:winexe /platform:x64 $channelDefine "/win32icon:$PSScriptRoot\Egorika.ico" "/resource:$PSScriptRoot\Egorika.png,Egorika.png" "/out:$out\$ExecutableName" "/resource:$PSScriptRoot\PaintPalette.tsv,PaintPalette.tsv" "/resource:$PSScriptRoot\Translations.txt,Translations.txt" "/resource:$PSScriptRoot\Translations.more.txt,Translations.more.txt" "/resource:$PSScriptRoot\LICENSE,LICENSE" "/resource:$PSScriptRoot\TutorialTranslations.txt,TutorialTranslations.txt" @references (Join-Path $PSScriptRoot 'Tutorial.cs') (Join-Path $PSScriptRoot 'TutorialDemo.cs') (Join-Path $PSScriptRoot 'TutorialPractice.cs') (Join-Path $PSScriptRoot 'TutorialLessons.cs') (Join-Path $PSScriptRoot 'TutorialExample.cs') (Join-Path $PSScriptRoot 'TutorialResources.cs') (Join-Path $PSScriptRoot 'TutorialChecks.cs') (Join-Path $PSScriptRoot 'ReleaseFeatures.cs') (Join-Path $PSScriptRoot 'EditHistory.cs') (Join-Path $PSScriptRoot 'Release311Checks.cs') (Join-Path $PSScriptRoot 'Audit311Checks.cs') (Join-Path $PSScriptRoot 'WorkflowChecks.cs') (Join-Path $PSScriptRoot 'MaterialRegressionChecks.cs') (Join-Path $PSScriptRoot 'PaintFinishes.cs') (Join-Path $PSScriptRoot 'XmlNavigation.cs') (Join-Path $PSScriptRoot 'StudioDiagnostics.cs') (Join-Path $PSScriptRoot 'VariationPalette.cs') (Join-Path $PSScriptRoot 'EditorSelector.cs') (Join-Path $PSScriptRoot 'UvPreview.cs') (Join-Path $PSScriptRoot 'LiveryTemplates.cs') (Join-Path $PSScriptRoot 'MetadataHelp.cs') (Join-Path $PSScriptRoot 'MetadataImport.cs') (Join-Path $PSScriptRoot 'MetadataConflicts.cs') (Join-Path $PSScriptRoot 'VariationsEditor.cs') (Join-Path $PSScriptRoot 'MetaExport.cs') (Join-Path $PSScriptRoot 'MetadataChecks.cs') (Join-Path $PSScriptRoot 'VehicleMetadata.cs') (Join-Path $PSScriptRoot 'MetadataWorkspace.cs') (Join-Path $PSScriptRoot 'WheelImports.cs') (Join-Path $PSScriptRoot 'WheelPackEditor.cs') (Join-Path $PSScriptRoot 'WheelPreviewViewport.cs') (Join-Path $PSScriptRoot 'WheelMetaPreview.cs') (Join-Path $PSScriptRoot 'WheelTextures.cs') (Join-Path $PSScriptRoot 'WheelPackChecks.cs') (Join-Path $PSScriptRoot 'WheelPresentation.cs') (Join-Path $PSScriptRoot 'WheelRasterizer.cs') (Join-Path $PSScriptRoot 'WheelRenderChecks.cs') (Join-Path $PSScriptRoot 'WheelMaterialMaps.cs') (Join-Path $PSScriptRoot 'WheelPairEditing.cs') (Join-Path $PSScriptRoot 'DragFeedback.cs') (Join-Path $PSScriptRoot 'DragVisual.cs') (Join-Path $PSScriptRoot 'VehiclePack.cs') (Join-Path $PSScriptRoot 'VehiclePackExport.cs') (Join-Path $PSScriptRoot 'VehiclePackConflicts.cs') (Join-Path $PSScriptRoot 'VehiclePackValidation.cs') (Join-Path $PSScriptRoot 'VehiclePackValidationChecks.cs') (Join-Path $PSScriptRoot 'VehiclePackChecking.cs') (Join-Path $PSScriptRoot 'VehiclePackMetadata.cs') (Join-Path $PSScriptRoot 'SharedVehicleTextures.cs') (Join-Path $PSScriptRoot 'InteractionChecks.cs') (Join-Path $PSScriptRoot 'SeatingPreview.cs') (Join-Path $PSScriptRoot 'GamePedPreview.cs') (Join-Path $PSScriptRoot 'GameSeatingData.cs') (Join-Path $PSScriptRoot 'GamePedModel.cs') (Join-Path $PSScriptRoot 'GamePedFit.cs') (Join-Path $PSScriptRoot 'SeatingLoading.cs') (Join-Path $PSScriptRoot 'GamePedChecks.cs') (Join-Path $PSScriptRoot 'InteractionUi.cs') (Join-Path $PSScriptRoot 'WheelGpuRenderer.cs') (Join-Path $PSScriptRoot 'TuningDragDrop.cs') (Join-Path $PSScriptRoot 'StanceWorkspace.cs') (Join-Path $PSScriptRoot 'LabelGenerator.cs') (Join-Path $PSScriptRoot 'StudioIcons.cs') (Join-Path $PSScriptRoot 'WorkspaceTabs.cs') (Join-Path $PSScriptRoot 'WorkspacePresets.cs') (Join-Path $PSScriptRoot 'AreaWorkspace.cs') (Join-Path $PSScriptRoot 'AreaEditors.cs') (Join-Path $PSScriptRoot 'StudioFeatureChecks.cs') (Join-Path $PSScriptRoot 'CatalogChecks.cs') (Join-Path $PSScriptRoot 'WheelCatalog.cs') (Join-Path $PSScriptRoot 'VehicleWheels.cs') (Join-Path $PSScriptRoot 'TyreDeformation.cs') (Join-Path $PSScriptRoot 'WheelWorkspace.cs') (Join-Path $PSScriptRoot 'WheelAutosave.cs') (Join-Path $PSScriptRoot 'WheelSessionChecks.cs') (Join-Path $PSScriptRoot 'WheelOverrides.cs') (Join-Path $PSScriptRoot 'WheelPicker.cs') (Join-Path $PSScriptRoot 'SourceBrowser.cs') (Join-Path $PSScriptRoot 'LicensePlates.cs') (Join-Path $PSScriptRoot 'PlateWorkspace.cs') (Join-Path $PSScriptRoot 'Vehicle.cs') (Join-Path $PSScriptRoot 'Viewer.cs') (Join-Path $PSScriptRoot 'GameTextures.cs') (Join-Path $PSScriptRoot 'GameMetadataBrowser.cs') (Join-Path $PSScriptRoot 'GameMetadataSearch.cs') (Join-Path $PSScriptRoot 'GameMetadataBrowserWindow.cs') (Join-Path $PSScriptRoot 'EnvironmentScene.cs') (Join-Path $PSScriptRoot 'AmbientOcclusion.cs') (Join-Path $PSScriptRoot 'TuningEditor.cs') (Join-Path $PSScriptRoot 'TuningAdvanced.cs') (Join-Path $PSScriptRoot 'TuningWorkspace.cs') (Join-Path $PSScriptRoot 'TuningCollision.cs') (Join-Path $PSScriptRoot 'StudioTheme.cs') (Join-Path $PSScriptRoot 'Ui.cs') (Join-Path $PSScriptRoot 'VehicleCatalog.cs') (Join-Path $PSScriptRoot 'ResourceLoading.cs') (Join-Path $PSScriptRoot 'WireGpuRenderer.cs') (Join-Path $PSScriptRoot 'StudioWorkspace.cs') (Join-Path $PSScriptRoot 'StudioProjects.cs') (Join-Path $PSScriptRoot 'ProjectStorage.cs') (Join-Path $PSScriptRoot 'ProjectArchive.cs') (Join-Path $PSScriptRoot 'ProjectTransactions.cs') (Join-Path $PSScriptRoot 'ProjectSafetyChecks.cs') (Join-Path $PSScriptRoot 'VehicleCatalogRow.cs') (Join-Path $PSScriptRoot 'StudioChannel.cs') (Join-Path $PSScriptRoot 'BetaAccess.cs') (Join-Path $PSScriptRoot 'StudioUpdate.cs') (Join-Path $PSScriptRoot 'StudioDependencies.cs') (Join-Path $PSScriptRoot 'StudioPaths.cs') (Join-Path $PSScriptRoot 'GameConnection.cs') (Join-Path $PSScriptRoot 'GameConnectionChecks.cs') (Join-Path $PSScriptRoot 'MaterialDiagnostics.cs') (Join-Path $PSScriptRoot 'MetadataReview.cs') (Join-Path $PSScriptRoot 'PackOverview.cs') (Join-Path $PSScriptRoot 'ReviewWorkflowChecks.cs') (Join-Path $PSScriptRoot 'WheelEditorQuality.cs') (Join-Path $PSScriptRoot 'SupportReport.cs') (Join-Path $PSScriptRoot 'ReliableDownload.cs') (Join-Path $PSScriptRoot 'ResourceRepair.cs') (Join-Path $PSScriptRoot 'UpdateRecovery.cs') (Join-Path $PSScriptRoot 'MaintenanceChecks.cs') $versionSource
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
$buildInfo=[ordered]@{channel=$Channel;assemblyVersion=$assemblyVersion;resourceVersion=$clientBuild.ResourceVersion;compatibleResources=$clientBuild.CompatibleResources;sha256=(Get-FileHash -LiteralPath (Join-Path $out $ExecutableName)).Hash}
[IO.File]::WriteAllText((Join-Path $out 'studio-build.json'),($buildInfo|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
}
finally {
    Remove-Item -LiteralPath $versionSource -ErrorAction SilentlyContinue
}
