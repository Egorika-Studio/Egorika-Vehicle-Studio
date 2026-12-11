$TutorialResourceSha256='873AE536CAB3526F6360A0B54B3CE2445B1F99D743CB5AC0A26ED8E203A16743'
$TutorialResourceSize=47128064
function Get-VerifiedTutorialDirectory([string]$Directory) {
    $archive=Join-Path $Directory 'comet6.rpf'
    if(!(Test-Path -LiteralPath $archive -PathType Leaf)){throw 'Comet6 is required in every package. Supply -TutorialDirectory with the prepared assets/tutorial folder.'}
    if((Get-Item -LiteralPath $archive).Length -ne $TutorialResourceSize -or (Get-FileHash -LiteralPath $archive).Hash -ne $TutorialResourceSha256){throw 'Comet6 tutorial archive does not match the reviewed SHA-256.'}
    return [IO.Path]::GetFullPath($Directory)
}
function Test-TutorialPackage([string]$PackageZip) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=[IO.Compression.ZipFile]::OpenRead($PackageZip)
    try {
        $entries=@($zip.Entries|Where-Object {$_.FullName.Replace('\','/') -ieq 'assets/tutorial/comet6.rpf'})
        if($entries.Count -ne 1 -or $entries[0].Length -ne $TutorialResourceSize){throw 'Installer package is missing the complete Comet6 example.'}
        $stream=$entries[0].Open();$sha=[Security.Cryptography.SHA256]::Create()
        try {
            $buffer=[byte[]]::new(81920);$total=0L
            while(($count=$stream.Read($buffer,0,$buffer.Length)) -gt 0){
                $total+=$count;if($total -gt $TutorialResourceSize){throw 'Installer Comet6 exceeds its expected size.'}
                $null=$sha.TransformBlock($buffer,0,$count,$buffer,0)
            }
            $null=$sha.TransformFinalBlock([byte[]]::new(0),0,0)
            if($total -ne $TutorialResourceSize -or [BitConverter]::ToString($sha.Hash).Replace('-','') -ne $TutorialResourceSha256){throw 'Installer Comet6 SHA-256 mismatch.'}
        }
        finally {$stream.Dispose();$sha.Dispose()}
    } finally {$zip.Dispose()}
}
