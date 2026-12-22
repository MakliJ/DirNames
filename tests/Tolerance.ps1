#requires -Version 5.1
<#
.SYNOPSIS
    Check minimum size, percentage tolerance, mutual matching and reversible renames.
.EXAMPLE
    .\tests\Tolerance.ps1
.EXAMPLE
    .\tests\Tolerance.ps1 -Exe .\DirNames.exe
#>
param([string]$Exe = (Join-Path $PSScriptRoot '..\DirNames.exe'))

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Exe = (Get-Item -LiteralPath $Exe -ErrorAction Stop).FullName

function New-ToleranceTree([string]$Folder, [hashtable]$Sizes, [int]$Seed) {
    foreach ($name in $Sizes.Keys) {
        $path = Join-Path $Folder $name
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        $file = [IO.File]::Open($path, [IO.FileMode]::CreateNew)
        try {
            # Distinct contents even for files of the same size.
            $file.SetLength($Sizes[$name])
            if ($file.Length) { $file.WriteByte($Seed++) }
        } finally { $file.Dispose() }
    }
}

function Get-ToleranceSnapshot([string]$Folder) {
    $snapshot = @{}
    foreach ($file in Get-ChildItem -LiteralPath $Folder -Force -File -Recurse) {
        $relative = $file.FullName.Substring($Folder.Length + 1)
        $digest = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        $snapshot.Add($relative, "$($file.Length) $digest")
    }
    return $snapshot
}

function Assert-ToleranceTree([string]$Folder, [hashtable]$Initial, [hashtable]$Changes) {
    $actual = Get-ToleranceSnapshot $Folder
    if ($actual.Count -ne $Initial.Count) { throw "File count changed in $Folder" }
    foreach ($old in $Initial.Keys) {
        $name = if ($Changes.ContainsKey($old)) { $Changes[$old] } else { $old }
        if ($actual.Keys -cnotcontains $name -or $actual[$name] -cne $Initial[$old]) {
            throw "Wrong name, size or content in $Folder. Expected $old as $name"
        }
    }
}

function Invoke-ToleranceStep([string[]]$Arguments, [hashtable]$Left = @{}, [hashtable]$Right = @{}) {
    $output = & $Exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Unexpected exit $LASTEXITCODE for $Arguments. $output" }
    Assert-ToleranceTree $first $initialFirst $Left
    Assert-ToleranceTree $second $initialSecond $Right
}

function Assert-TolerancePairs([string]$Csv, [string[]]$Pairs) {
    # A row with only one name is an unmatched or ambiguous candidate.
    $actual = foreach ($row in Import-Csv -LiteralPath $Csv -Delimiter ';' -Encoding UTF8) {
        $fields = @($row.PSObject.Properties.Value)
        if ($fields[0] -and $fields[1]) { $fields[0] + '|' + $fields[1] }
    }
    if (($actual | Sort-Object) -join ',' -cne (($Pairs | Sort-Object) -join ',')) {
        throw "Unexpected pairs in $Csv. Expected [$Pairs], found [$actual]"
    }
}

function Assert-RejectedOption([string]$Option, [string]$Value) {
    $csv = Join-Path $root 'invalid.csv'
    # Windows PowerShell may treat stderr from an expected rejection as a script error.
    $ErrorActionPreference = 'Continue'
    $null = & $Exe match $first $second $csv $Option $Value 2>&1
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($code -eq 0 -or (Test-Path -LiteralPath $csv) -or (Test-Path -LiteralPath "$csv.plan")) {
        throw "Invalid option created a report or succeeded: $Option $Value"
    }
}

function Remove-ToleranceItem([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    $real = (Resolve-Path -LiteralPath $Path).ProviderPath
    if (($real -cne $root -and !$real.StartsWith(($root + '\'), [StringComparison]::Ordinal)) -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unsafe cleanup path. Left the test directory in place: $root"
    }
    if ($item.PSIsContainer) {
        foreach ($child in $item.GetFileSystemInfos()) { Remove-ToleranceItem $child.FullName }
    }
    $item.Delete()
}

$temp = (Get-Item -LiteralPath ([IO.Path]::GetTempPath()) -Force).FullName
$id = 'DirNames-Tolerance-' + [Guid]::NewGuid().ToString('N')
$root = [IO.Path]::Combine($temp, $id)
[void](New-Item -ItemType Directory -Path $temp -Name $id)
try {
    $first = Join-Path $root 'First threshold'
    $second = Join-Path $root 'Second threshold'
    New-ToleranceTree $first @{
        'Zero.s'=0; 'Tiny.s'=1; 'Half.s'=524288; 'OverHalf.s'=524289
        'Below.s'=1048575; 'Limit.s'=1048576; 'Above.s'=1048577
        'Left.mp4'=1048576; 'Right.wav'=1048600; 'Large.raw'=1100000
    } 1
    New-ToleranceTree $second @{
        'a.s'=0; 'b.s'=1; 'c.s'=524288; 'd.s'=524289
        'e.s'=1048575; 'f.s'=1048576; 'g.s'=1048577
        'h.mp4'=1048600; 'i.wav'=1048576; 'j.raw'=1127500
    } 101
    $halfPairs = @('OverHalf.s|d.s', 'Below.s|e.s', 'Limit.s|f.s', 'Above.s|g.s')
    $allPairs = @('Zero.s|a.s', 'Tiny.s|b.s', 'Half.s|c.s') + $halfPairs
    $csv = Join-Path $root 'default.csv'
    & $Exe match $first $second $csv | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Default comparison failed' }
    Assert-TolerancePairs $csv $allPairs

    foreach ($value in @('0,5', '0.5')) {
        $csv = Join-Path $root "half-$value.csv"
        & $Exe match $first $second $csv --min-mb $value | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Minimum size $value failed" }
        Assert-TolerancePairs $csv $halfPairs
    }
    # A file exactly at the minimum on either side cannot qualify via tolerance.
    $csv = Join-Path $root 'threshold.csv'
    & $Exe match $first $second $csv --min-mb 1 --delta-percent '2.5' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Combined threshold and tolerance failed' }
    Assert-TolerancePairs $csv @('Above.s|g.s', 'Large.raw|j.raw')
    $valid = @(Import-Csv -LiteralPath $csv -Delimiter ';' -Encoding UTF8)
    if ($valid.Count -ne 4) { throw 'Files at or below the threshold leaked into the CSV' }
    foreach ($row in $valid) {
        $fields = @($row.PSObject.Properties.Value)
        if ($fields[0] -eq 'Large.raw' -and ($fields[-4] -ne '1100000' -or
            $fields[-3] -ne '1127500' -or $fields[-2] -ne '2,5')) { throw 'Incorrect sizes or delta in CSV' }
        if ($fields[0] -eq 'Above.s' -and $fields[-2] -ne '0') { throw 'Expected zero delta for exact match' }
    }

    # A same-side neighbour must not hide a second equally close size behind it.
    $first = Join-Path $root 'Tied references'
    $second = Join-Path $root 'Tied copies'
    New-ToleranceTree $first @{ 'one.mpg'=100; 'two.mpg'=100; 'three.mpg'=106 } 1
    New-ToleranceTree $second @{ 'first.mpg'=101; 'second.mpg'=103 } 101
    $csv = Join-Path $root 'ties.csv'
    & $Exe match $first $second $csv --delta-percent 10 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Ambiguous comparison failed' }
    Assert-TolerancePairs $csv @()

    $first = Join-Path $root 'Original files'
    $second = Join-Path $root 'Recovered files'
    New-ToleranceTree $first @{
        'Up.txt'=4000; 'Down.wav'=8000; 'High.log'=12000; 'Low.img'=16000
        'clips\Trip.day2.mpeg'=24000; 'Brief'=32000; 'Photo.jpg'=40000
        'Exact.mp4'=50000; 'Close.mp4'=50001
        'A.dat'=60000; 'B.dat'=60000; 'Other.dat'=60001
        'Mid.avi'=70000; 'Top.mov'=80000; 'Bottom.mov'=80000
        'Near.flac'=90000; 'Far.flac'=90020; 'Choice.tif'=100000
    } 1
    New-ToleranceTree $second @{
        # Exactly +2.5% and -2.5%, then a byte beyond each limit.
        '001.TXT'=4100; '002.wav'=7800; '003.log'=12301; '004.img'=15599
        'in\005.wMv'=23400; '006.bin'=32200; '007'=39500
        # Remove the exact pair before searching for the closest remaining pair.
        '008.MP4'=50000; '009.mp4'=50004
        # An ambiguous exact group stays reserved. Ties in either direction are skipped.
        '010.dat'=60000; '011.avi'=69990; '012.avi'=70010; '013.mov'=80010
        '014.FLAC'=90001; '015.tif'=100003; '016.tif'=100010
    } 101
    $initialFirst = Get-ToleranceSnapshot $first
    $initialSecond = Get-ToleranceSnapshot $second
    foreach ($option in @('--min-mb', '--delta-percent')) {
        foreach ($invalid in @('-1', 'NaN', '1.2,3', '5%', '2MB')) {
            Assert-RejectedOption $option $invalid
        }
    }
    $csv = Join-Path $root 'exact.csv'
    Invoke-ToleranceStep @('match', $first, $second, $csv, '--ignore-extension', '--delta-percent', '0')
    Assert-TolerancePairs $csv @('Exact.mp4|008.MP4')

    $same = @('Up.txt|001.TXT', 'Down.wav|002.wav', 'Exact.mp4|008.MP4',
              'Close.mp4|009.mp4', 'Near.flac|014.FLAC', 'Choice.tif|015.tif')
    $csv = Join-Path $root 'strict.csv'
    Invoke-ToleranceStep @('match', $first, $second, $csv, '--delta-percent', '2.5')
    Assert-TolerancePairs $csv $same
    $csv = Join-Path $root 'relaxed.csv'
    Invoke-ToleranceStep @('match', $first, $second, $csv, '--ignore-extension', '--min-mb', '0', '--delta-percent', '2,5')
    Assert-TolerancePairs $csv ($same + @('Trip.day2.mpeg|005.wMv', 'Brief|006.bin', 'Photo.jpg|007'))

    $left = @{
        'Up.txt'='001.txt'; 'Down.wav'='002.wav'; 'Exact.mp4'='008.mp4'
        'Close.mp4'='009.mp4'; 'Near.flac'='014.flac'; 'Choice.tif'='015.tif'
        'clips\Trip.day2.mpeg'='clips\005.mpeg'; 'Brief'='006'; 'Photo.jpg'='007.jpg'
    }
    $right = @{
        '001.TXT'='Up.TXT'; '002.wav'='Down.wav'; '008.MP4'='Exact.MP4'
        '009.mp4'='Close.mp4'; '014.FLAC'='Near.FLAC'; '015.tif'='Choice.tif'
        'in\005.wMv'='in\Trip.day2.wMv'; '006.bin'='Brief.bin'; '007'='Photo'
    }
    Invoke-ToleranceStep @('rename', $csv, $second)
    Invoke-ToleranceStep @('rename', $csv, $second, '--apply') @{} $right
    Invoke-ToleranceStep @('rename', $csv, $first) @{} $right
    Invoke-ToleranceStep @('rename', $csv, $first, '--apply') $left $right
    Invoke-ToleranceStep @('undo', $csv, $second) $left $right
    Invoke-ToleranceStep @('undo', $csv, $second, '--apply') $left
    Invoke-ToleranceStep @('undo', $csv, $first, '--apply')
} finally {
    Remove-ToleranceItem $root
}
Write-Output 'PASS: strict minimum, tolerance, closest unique pairs, stable extensions, bytes, both directions and undo.'
