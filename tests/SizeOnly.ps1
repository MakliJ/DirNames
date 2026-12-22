#requires -Version 5.1
<#
.SYNOPSIS
    Check that both matching modes preserve each target's extension, folder and bytes.
.EXAMPLE
    .\tests\SizeOnly.ps1
.EXAMPLE
    .\tests\SizeOnly.ps1 -Exe .\DirNames.exe
#>
param([string]$Exe = (Join-Path $PSScriptRoot '..\DirNames.exe'))

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Exe = (Get-Item -LiteralPath $Exe -ErrorAction Stop).FullName

$firstFiles = @{}
$secondFiles = @{}
$defaultFirst = @{}
$defaultSecond = @{}
$sizeFirst = @{}
$sizeSecond = @{}

function Add-SizeCase([int]$Bytes, [string]$Left, [string]$Right,
                      [string]$NormalLeft, [string]$NormalRight,
                      [string]$SizeLeft, [string]$SizeRight) {
    # Give every file distinct bytes to catch copies, overwrites and unexpected swaps.
    $a = [string][char](65 + $firstFiles.Count) * $Bytes
    $b = [string][char](97 + $secondFiles.Count) * $Bytes
    $firstFiles.Add($Left, $a)
    $secondFiles.Add($Right, $b)
    $defaultFirst.Add($NormalLeft, $a)
    $defaultSecond.Add($NormalRight, $b)
    $sizeFirst.Add($SizeLeft, $a)
    $sizeSecond.Add($SizeRight, $b)
}

# Each pair of columns gives the literal paths on the left and right.
#            Bytes  Original paths          Default after both     Size-only after both
Add-SizeCase  1 'Park.mpeg' 'Park.wmv'     'Park.mpeg' 'Park.wmv'  'Park.mpeg' 'Park.wmv'
Add-SizeCase  2 'README'    '001.txt'      'README'    '001.txt'   '001'       'README.txt'
Add-SizeCase  3 'Photo.jpg' '002'          'Photo.jpg' '002'       '002.jpg'   'Photo'
# Two names swap in place while each side retains its own extensions.
Add-SizeCase  4 'a.mpg'     'b.mov'        'a.mpg'     'b.mov'     'b.mpg'     'a.mov'
Add-SizeCase  5 'b.mpg'     'a.mov'        'b.mpg'     'a.mov'     'a.mpg'     'b.mov'
Add-SizeCase  6 'Notes.txt' '003.TXT'      '003.txt'   'Notes.TXT' '003.txt'   'Notes.TXT'
# The seven-byte MPG pair must cease to be unique when extensions are ignored.
Add-SizeCase  7 'Lake.mpg'  '004.MPG'      '004.mpg'   'Lake.MPG'  'Lake.mpg'  '004.MPG'
Add-SizeCase  7 'Bird.wav'  '005.gif'      'Bird.wav'  '005.gif'   'Bird.wav'  '005.gif'
# Taken.bin blocks the generated destination. The reverse is safe.
Add-SizeCase  8 'Taken.mp4' '006.bin'      'Taken.mp4' '006.bin'   '006.mp4'   '006.bin'
$secondFiles.Add('Taken.bin', '123456789')
$defaultSecond.Add('Taken.bin', '123456789')
$sizeSecond.Add('Taken.bin', '123456789')
# A duplicate on just one side must prevent a size-only match in either direction.
Add-SizeCase 10 'One.pdf'   '007.pdf'      '007.pdf'   'One.pdf'   'One.pdf'   '007.pdf'
$firstFiles.Add('Two.zip', '1234567890')
$defaultFirst.Add('Two.zip', '1234567890')
$sizeFirst.Add('Two.zip', '1234567890')
# Both right-side files would become Show.bin, ignoring case. Skip both.
Add-SizeCase 11 'Show.mp4'  '011.bin'      'Show.mp4'  '011.bin'   '011.mp4'   '011.bin'
Add-SizeCase 12 'Show.avi'  '012.BIN'      'Show.avi'  '012.BIN'   '012.avi'   '012.BIN'
# Preserve all dots in the stem, the target's mixed-case suffix and local subfolder.
Add-SizeCase 13 'clips\Trip.day2.mpeg' 'in\013.wMv' 'clips\Trip.day2.mpeg' 'in\013.wMv' 'clips\013.mpeg' 'in\Trip.day2.wMv'
# The same destination collision in the opposite direction.
Add-SizeCase 14 '014.webm'  'Gym.mp4'      '014.webm'  'Gym.mp4'   '014.webm'  '014.mp4'
Add-SizeCase 15 '015.WEBM'  'Gym.avi'      '015.WEBM'  'Gym.avi'   '015.WEBM'  '015.avi'
# A dotted stem would introduce a suffix on the right. Renaming on the left remains safe.
Add-SizeCase 16 'Day.two.mpg' '016' 'Day.two.mpg' '016' '016.mpg' '016'

function New-SizeTree([string]$Folder, [hashtable]$Files) {
    foreach ($name in $Files.Keys) {
        $path = Join-Path $Folder $name
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllBytes($path, [Text.Encoding]::ASCII.GetBytes($Files[$name]))
    }
}

function Assert-SizeTree([string]$Folder, [hashtable]$Expected) {
    $files = @(Get-ChildItem -LiteralPath $Folder -Force -File -Recurse)
    if ($files.Count -ne $Expected.Count) { throw "Unexpected number of files in $Folder" }
    foreach ($file in $files) {
        $name = $file.FullName.Substring($Folder.Length + 1)
        if ($Expected.Keys -cnotcontains $name) { throw "Unexpected name in $Folder - $name" }
        $actual = [IO.File]::ReadAllBytes($file.FullName)
        $wanted = [Text.Encoding]::ASCII.GetBytes($Expected[$name])
        if ([Convert]::ToBase64String($actual) -cne [Convert]::ToBase64String($wanted)) {
            throw "File contents changed in $Folder - $name"
        }
    }
}

function Invoke-SizeStep([string[]]$Arguments, [hashtable]$Left, [hashtable]$Right) {
    $output = & $Exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Unexpected exit $LASTEXITCODE for $Arguments. $output" }
    Assert-SizeTree $first $Left
    Assert-SizeTree $second $Right
}

function Assert-SizePair([string]$Csv, [string]$Left, [string]$Right, [int]$Expected) {
    $pairs = @(Import-Csv -LiteralPath $Csv -Delimiter ';' -Encoding UTF8 | Where-Object {
        $fields = @($_.PSObject.Properties.Value)
        $fields[0] -ceq $Left -and $fields[1] -ceq $Right
    })
    if ($pairs.Count -ne $Expected) { throw "Unexpected CSV pair count for $Left and $Right" }
}

function Remove-SizeItem([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    $real = (Resolve-Path -LiteralPath $Path).ProviderPath
    if (($real -cne $root -and !$real.StartsWith(($root + '\'), [StringComparison]::Ordinal)) -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unsafe cleanup path. Left the test directory in place: $root"
    }
    if ($item.PSIsContainer) {
        foreach ($child in $item.GetFileSystemInfos()) { Remove-SizeItem $child.FullName }
    }
    $item.Delete()
}

$temp = (Get-Item -LiteralPath ([IO.Path]::GetTempPath()) -Force).FullName
$id = 'DirNames-SizeOnly-' + [Guid]::NewGuid().ToString('N')
$root = [IO.Path]::Combine($temp, $id)
[void](New-Item -ItemType Directory -Path $temp -Name $id)
try {
    $first = Join-Path $root 'Original files'
    $second = Join-Path $root 'Recovered files'
    $normal = Join-Path $root 'default.csv'
    $size = Join-Path $root 'size.csv'
    New-SizeTree $first $firstFiles
    New-SizeTree $second $secondFiles

    Invoke-SizeStep @('match', $first, $second, $normal) $firstFiles $secondFiles
    Assert-SizePair $normal 'Park.mpeg' 'Park.wmv' 0
    Assert-SizePair $normal 'Lake.mpg' '004.MPG' 1
    Invoke-SizeStep @('rename', $normal, $second, '--apply') $firstFiles $defaultSecond
    Invoke-SizeStep @('rename', $normal, $first, '--apply') $defaultFirst $defaultSecond
    Invoke-SizeStep @('undo', $normal, $second, '--apply') $defaultFirst $secondFiles
    Invoke-SizeStep @('undo', $normal, $first, '--apply') $firstFiles $secondFiles

    Invoke-SizeStep @('match', $first, $second, $size, '--ignore-extension') $firstFiles $secondFiles
    Assert-SizePair $size 'Park.mpeg' 'Park.wmv' 1
    Assert-SizePair $size 'Lake.mpg' '004.MPG' 0
    Invoke-SizeStep @('rename', $size, $second) $firstFiles $secondFiles
    Invoke-SizeStep @('rename', $size, $second, '--apply') $firstFiles $sizeSecond
    Invoke-SizeStep @('rename', $size, $first) $firstFiles $sizeSecond
    Invoke-SizeStep @('rename', $size, $first, '--apply') $sizeFirst $sizeSecond
    Invoke-SizeStep @('undo', $size, $second) $sizeFirst $sizeSecond
    Invoke-SizeStep @('undo', $size, $second, '--apply') $sizeFirst $secondFiles
    Invoke-SizeStep @('undo', $size, $first, '--apply') $firstFiles $secondFiles
}
finally {
    Remove-SizeItem $root
}
Write-Output 'PASS: both matching modes and directions, exact extension preservation, conflicts, swaps, contents and undo.'
