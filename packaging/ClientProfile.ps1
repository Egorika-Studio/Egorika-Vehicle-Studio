function Get-VehicleClientProfile {
    param([string]$Version,[ValidateSet('stable','beta')][string]$Channel='stable',[int]$BetaNumber=0)
    if($Version -notmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$'){throw 'Version must be MAJOR.MINOR.PATCH.'}
    if(($Channel -eq 'beta' -and ($BetaNumber -lt 1 -or $BetaNumber -ge 65535)) -or ($Channel -eq 'stable' -and $BetaNumber -ne 0)){throw 'Use beta build 1..65534, or stable revision 0.'}
    $isBeta=$Channel -eq 'beta'
    $assemblyVersion=[version]("$Version.$BetaNumber")
    $resourceVersion=$Version
    $compatible=''
    if($isBeta){
        $root=Split-Path $PSScriptRoot
        $resourceVersion=(Get-Content -LiteralPath (Join-Path $root 'BETA-RESOURCES') -Raw).Trim()
        $match=[regex]::Match($resourceVersion,'^(\d+\.\d+\.\d+)b([1-9]\d*)$')
        if(!$match.Success -or $match.Groups[1].Value -ne $Version -or [int]$match.Groups[2].Value -gt $BetaNumber){throw 'BETA-RESOURCES must name a compatible resource release for this base version, no newer than the client.'}
        $compatible=@(Get-Content -LiteralPath (Join-Path $root 'BETA-RESOURCES-COMPATIBLE') | Where-Object {$_}) -join ';'
        foreach($item in ($compatible -split ';' | Where-Object {$_})){if($item -notmatch ('^'+[regex]::Escape($Version)+'b[1-9]\d*$')){throw 'Invalid compatible beta resource marker.'}}
    }
    [pscustomobject]@{
        Channel=$Channel; IsBeta=$isBeta; AssemblyVersion=$assemblyVersion
        VersionMS=([uint64]$assemblyVersion.Major*65536+$assemblyVersion.Minor)
        VersionLS=([uint64]$assemblyVersion.Build*65536+$assemblyVersion.Revision)
        ResourceVersion=$resourceVersion; CompatibleResources=$compatible
        PackageVersion=$(if($isBeta){"${Version}b$BetaNumber"}else{$Version})
        DisplayVersion=$(if($isBeta){"${Version}beta"}else{$Version})
        Repository=$(if($isBeta){'Egorika-Studio/Egorika-Vehicle-Studio-Beta'}else{'Egorika-Studio/Egorika-Vehicle-Studio'})
    }
}
