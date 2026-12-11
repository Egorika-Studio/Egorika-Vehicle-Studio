param([Parameter(Mandatory=$true)][string]$InputArchive, [Parameter(Mandatory=$true)][string]$OutputArchive,
      [Parameter(Mandatory=$true)][string]$ClientExecutable, [Parameter(Mandatory=$true)][string]$RuntimeDirectory)
# Explicit local developer preparation. No installed game/client is read or changed.
# Extract the actual Comet6 door-bone exterior mirror triangles and localize them to their own bones.
$ErrorActionPreference = 'Stop'
foreach ($dll in Get-ChildItem -LiteralPath $RuntimeDirectory -Filter 'SharpDX*.dll') { [void][Reflection.Assembly]::LoadFrom($dll.FullName) }
[void][Reflection.Assembly]::LoadFrom((Join-Path $RuntimeDirectory 'CodeWalker.Core.dll'))
$assembly = [Reflection.Assembly]::LoadFrom([IO.Path]::GetFullPath($ClientExecutable))
$flags = [Reflection.BindingFlags]'Static,Instance,Public,NonPublic'
$type = $assembly.GetType('SentinelViewer.GameTextures')
$source = $type.GetMethod('OpenRpf',$flags).Invoke($null,@([IO.Path]::GetFullPath($InputArchive)))
$model = $type.GetMethod('ReadModel',$flags).Invoke($source,@('comet6'))
$folder = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($OutputArchive))
[void][IO.Directory]::CreateDirectory($folder)
$xml = [xml][CodeWalker.GameFiles.YftXml]::GetXml($model,$folder)
$bones = @($xml.SelectNodes('/Fragment/Drawable/Skeleton/Bones/Item'))
function FindMirrorRoot($map,[int]$value){while($map[$value] -ne $value){$value=$map[$value]};return $value}
function GetExteriorMirrorTriangles($geometry,$bones,[int]$boneIndex){
 $layout=@($geometry.SelectSingleNode('VertexBuffer/Layout').ChildNodes|ForEach-Object{$_.Name});$wi=[Array]::IndexOf($layout,'BlendWeights');$bi=[Array]::IndexOf($layout,'BlendIndices');if($wi -lt 0){return}
 $mapping=@($geometry.BoneIDs -split '[,\s]+'|Where-Object{$_}|ForEach-Object{[int]$_});$points=[Collections.Generic.List[double[]]]::new();$match=[Collections.Generic.List[bool]]::new()
 foreach($line in ($geometry.SelectSingleNode('VertexBuffer/Data').InnerText -split '\r?\n'|Where-Object{$_.Trim()})){
  $v=[regex]::Split($line.Trim(),'\s{2,}');$w=@($v[$wi] -split '\s+'|ForEach-Object{[int]$_});$ids=@($v[$bi] -split '\s+'|ForEach-Object{[int]$_});$best=0;for($j=1;$j -lt 4;$j++){if($w[$j] -gt $w[$best]){$best=$j}};$id=$ids[$best];if($mapping.Count -ne $bones.Count -and $id -lt $mapping.Count){$id=$mapping[$id]};$points.Add([double[]]@($v[0] -split '\s+'|ForEach-Object{[double]$_}));$match.Add($id -eq $boneIndex)
 }
 $indices=@($geometry.SelectSingleNode('IndexBuffer/Data').InnerText -split '\s+'|Where-Object{$_}|ForEach-Object{[int]$_});$parents=@{};$starts=[Collections.Generic.List[int]]::new()
 for($n=0;$n -lt $indices.Count;$n+=3){$a=$indices[$n];$b=$indices[$n+1];$c=$indices[$n+2];if(!$match[$a] -or !$match[$b] -or !$match[$c]){continue};foreach($k in @($a,$b,$c)){if(!$parents.ContainsKey($k)){$parents[$k]=$k}};$ra=FindMirrorRoot $parents $a;$parents[(FindMirrorRoot $parents $b)]=$ra;$parents[(FindMirrorRoot $parents $c)]=$ra;$starts.Add($n)}
 $groups=@{};foreach($n in $starts){$r=FindMirrorRoot $parents $indices[$n];if(!$groups.ContainsKey($r)){$groups[$r]=[Collections.Generic.List[int]]::new()};$groups[$r].Add($n)}
 foreach($group in $groups.Values){$min=@(999.,999.,999.);$max=@(-999.,-999.,-999.);foreach($n in $group){foreach($v in @($indices[$n],$indices[$n+1],$indices[$n+2])){for($j=0;$j -lt 3;$j++){$min[$j]=[Math]::Min($min[$j],$points[$v][$j]);$max[$j]=[Math]::Max($max[$j],$points[$v][$j])}}};if($min[1] -gt .4 -and $min[2] -gt .38 -and $max[1] -lt .7 -and [Math]::Max([Math]::Abs($min[0]),[Math]::Abs($max[0])) -gt .93){foreach($n in $group){Write-Output $n}}}
}

$parts = @{}
foreach ($pair in @(@('l','door_dside_f'),@('r','door_pside_f'))) {
    $side = $pair[0]; $bone = @($bones | Where-Object { $_.Name -eq $pair[1] })[0]
    if (!$bone) { throw ('Missing real mirror bone '+$pair[1]) }
    $index = [int]$bone.Index.value; $origin = [double[]]@(0,0,0); $cursor = $bone
    while ($cursor) {
        $origin[0] += [double]$cursor.Translation.x; $origin[1] += [double]$cursor.Translation.y; $origin[2] += [double]$cursor.Translation.z
        $parent = [int]$cursor.ParentIndex.value; $cursor = if ($parent -ge 0) { $bones[$parent] } else { $null }
    }
    $part = [xml]$xml.OuterXml; $root = $part.DocumentElement; $drawable = $part.SelectSingleNode('/Fragment/Drawable')
    foreach ($node in @($root.ChildNodes)) { if ($node.LocalName -notin @('Name','Drawable','BoundingSphereCenter','BoundingSphereRadius')) { [void]$root.RemoveChild($node) } }
    $root.Name = 'pack:/comet6_tutorial_mirror_'+$side
    foreach ($name in @('Skeleton','Joints')) { $node=$drawable.SelectSingleNode($name); if($node) { [void]$drawable.RemoveChild($node) } }
    $models = $drawable.SelectSingleNode('DrawableModelsHigh'); $triangles = 0
    foreach ($item in @($models.SelectNodes('Item'))) {
        $item.HasSkin.value = '0'; $item.BoneIndex.value = '0'
        foreach ($geometry in @($item.SelectNodes('Geometries/Item'))) {
            $mirrorTriangles = @(GetExteriorMirrorTriangles $geometry $bones $index)
            $layout = @($geometry.SelectSingleNode('VertexBuffer/Layout').ChildNodes | ForEach-Object { $_.Name })
            $wi = [Array]::IndexOf($layout,'BlendWeights'); $bi = [Array]::IndexOf($layout,'BlendIndices')
            if ($wi -lt 0 -or $bi -lt 0) { [void]$geometry.ParentNode.RemoveChild($geometry); continue }
            $lines = @($geometry.SelectSingleNode('VertexBuffer/Data').InnerText -split '\r?\n' | Where-Object { $_.Trim() })
            $vertices = @(); $matches = @(); $mapping = @($geometry.BoneIDs -split '[,\s]+' | Where-Object { $_ })
            foreach ($line in $lines) {
                $groups = [regex]::Split($line.Trim(),'\s{2,}'); $weights=$groups[$wi] -split '\s+'; $indices=$groups[$bi] -split '\s+'
                $best=0; for($n=1;$n -lt 4;$n++) { if([int]$weights[$n] -gt [int]$weights[$best]) { $best=$n } }
                $id=[int]$indices[$best]; if($mapping.Count -ne $bones.Count -and $id -lt $mapping.Count) { $id=[int]$mapping[$id] }
                $position = @($groups[0] -split '\s+' | ForEach-Object { [double]$_ }); $vertices += ,$groups; $matches += ($id -eq $index -and [Math]::Abs($position[0]) -gt 0.79 -and $position[1] -gt 0.32 -and $position[2] -gt 0.25)
            }
            $oldIndices = @($geometry.SelectSingleNode('IndexBuffer/Data').InnerText -split '\s+' | Where-Object { $_ } | ForEach-Object { [int]$_ })
            $used=@{}; $newLines=[Collections.Generic.List[string]]::new(); $newIndices=[Collections.Generic.List[int]]::new()
            for($n=0;$n -lt $oldIndices.Count;$n+=3) {
                $a=$oldIndices[$n]; $b=$oldIndices[$n+1]; $c=$oldIndices[$n+2]
                if($n -notin $mirrorTriangles) { continue }
                foreach($old in @($a,$b,$c)) {
                    if(!$used.ContainsKey($old)) {
                        $groups=[string[]]$vertices[$old].Clone(); $position=$groups[0] -split '\s+'
                        $groups[0]=(@(0..2 | ForEach-Object { ([double]$position[$_]-$origin[$_]).ToString('R',[Globalization.CultureInfo]::InvariantCulture) }) -join ' ')
                        $groups[$wi]='255 0 0 0'; $groups[$bi]='0 0 0 0'; $used[$old]=$newLines.Count; $newLines.Add(($groups -join '   '))
                    }
                    $newIndices.Add($used[$old])
                }
                $triangles++
            }
            if(!$newIndices.Count) { [void]$geometry.ParentNode.RemoveChild($geometry); continue }
            $geometry.SelectSingleNode('VertexBuffer/Data').InnerText="`n"+($newLines -join "`n")+"`n"
            $geometry.SelectSingleNode('IndexBuffer/Data').InnerText=($newIndices -join ' ')
            $geometry.BoneIDs='0'
        }
        if(!$item.SelectNodes('Geometries/Item').Count) { [void]$item.ParentNode.RemoveChild($item) }
    }
    if($triangles -lt 10) { throw 'Mirror geometry extraction was empty' }
    foreach($name in @('DrawableModelsMedium','DrawableModelsLow','DrawableModelsVeryLow')) {
        $old=$drawable.SelectSingleNode($name); if($old) { [void]$drawable.RemoveChild($old) }
        $lod=$part.CreateElement($name); foreach($item in $models.ChildNodes) { [void]$lod.AppendChild($item.CloneNode($true)) }; [void]$drawable.AppendChild($lod)
    }
    $part.Save((Join-Path $folder ('mirror-'+$side+'.xml')))
    $yft=[CodeWalker.GameFiles.XmlYft]::GetYft($part,$folder); $parts[$side]=$yft.Save()
    Write-Output ($side+': '+$triangles+' real mirror triangles, bone='+$pair[1])
}
if([IO.Path]::GetFullPath($InputArchive) -eq [IO.Path]::GetFullPath($OutputArchive)) { throw 'Use a separate output archive' }
Copy-Item -LiteralPath $InputArchive -Destination $OutputArchive -Force
$rpf=[CodeWalker.GameFiles.RpfFile]::new([IO.Path]::GetFullPath($OutputArchive),[IO.Path]::GetFileName($OutputArchive)); $rpf.ScanStructure($null,$null)
$mods=@($rpf.Root.Directories | Where-Object { $_.Name -eq 'vehiclemods' })[0]
foreach($side in @('l','r')) { [void][CodeWalker.GameFiles.RpfFile]::CreateFile($mods,('comet6_tutorial_mirror_'+$side+'.yft'),$parts[$side],$true) }
$entry=@($rpf.Root.Files | Where-Object { $_.Name -eq 'carcols.meta' })[0]
$cols=[xml]([Text.Encoding]::UTF8.GetString($rpf.ExtractFile($entry)).TrimStart([char]0xFEFF)); $kit=$cols.SelectSingleNode('/CVehicleModelInfoVarGlobal/Kits/Item')
$visible=$kit.SelectSingleNode('visibleMods'); $left=$visible.SelectSingleNode('Item').CloneNode($true)
$left.modelName='comet6_tutorial_mirror_l'; $left.modShopLabel='EVS_MIRRORS_EXT'; $left.type='VMT_WING_L'; $left.bone='door_dside_f'; $left.collisionBone='chassis'
foreach($name in @('linkedModels','turnOffBones')) { $list=$left.SelectSingleNode($name); $list.RemoveAll(); foreach($value in $(if($name -eq 'linkedModels') { @('comet6_tutorial_mirror_r') } else { @() })) { $child=$cols.CreateElement('Item'); $child.InnerText=$value; [void]$list.AppendChild($child) } }
[void]$visible.AppendChild($left)
$links=$kit.SelectSingleNode('linkMods'); $link=$cols.CreateElement('Item'); $name=$cols.CreateElement('modelName'); $name.InnerText='comet6_tutorial_mirror_r'; [void]$link.AppendChild($name); $bone=$cols.CreateElement('bone'); $bone.InnerText='door_pside_f'; [void]$link.AppendChild($bone); [void]$links.AppendChild($link)
[void][CodeWalker.GameFiles.RpfFile]::CreateFile($rpf.Root,'carcols.meta',[Text.Encoding]::UTF8.GetBytes($cols.OuterXml),$true)
Write-Output 'Prepared local mirror example. Source archive unchanged.'

# Remove only the same exterior mirror polygons from the private lesson car, at every LOD.
# Interior door-card bones and geometry are never hidden or edited.
foreach($modelName in @('comet6','comet6_hi')) {
 $vehicle=$type.GetMethod('ReadModel',$flags).Invoke($source,@($modelName));if(!$vehicle){continue}
 $doc=[xml][CodeWalker.GameFiles.YftXml]::GetXml($vehicle,$folder);$skeleton=@($doc.SelectNodes('/Fragment/Drawable/Skeleton/Bones/Item'));$removed=0
 foreach($g in @($doc.SelectNodes('/Fragment/Drawable/*[starts-with(name(),"DrawableModels")]/Item/Geometries/Item'))) {
  $remove=@();foreach($boneName in @('door_dside_f','door_pside_f')){$bn=@($skeleton|Where-Object{$_.SelectSingleNode('Name').InnerText -eq $boneName})[0];$remove+=@(GetExteriorMirrorTriangles $g $skeleton ([int]$bn.Index.value))}
  $indices=@($g.SelectSingleNode('IndexBuffer/Data').InnerText -split '\s+'|Where-Object{$_}|ForEach-Object{[int]$_});$kept=[Collections.Generic.List[int]]::new()
  for($j=0;$j -lt $indices.Count;$j+=3){if($j -in $remove){$removed++;continue};$kept.Add($indices[$j]);$kept.Add($indices[$j+1]);$kept.Add($indices[$j+2])}
  if(!$kept.Count){[void]$g.ParentNode.RemoveChild($g)}else{$g.SelectSingleNode('IndexBuffer/Data').InnerText=$kept -join ' '}
 }
 $doc.Save((Join-Path $folder ($modelName+'-lesson.xml')));$new=[CodeWalker.GameFiles.XmlYft]::GetYft($doc,$folder);[void][CodeWalker.GameFiles.RpfFile]::CreateFile($rpf.Root,($modelName+'.yft'),$new.Save(),$true)
 Write-Output ($modelName+': removed '+$removed+' exterior mirror triangles; interior door cards unchanged')
}


