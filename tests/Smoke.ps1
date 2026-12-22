#requires -Version 5.1
<#
.SYNOPSIS
    Check both rename directions and independent undo using disposable files.
.EXAMPLE
    .\tests\Smoke.ps1
.EXAMPLE
    .\tests\Smoke.ps1 -Exe .\DirNames.exe
#>
param([string]$Exe = (Join-Path $PSScriptRoot '..\DirNames.exe'))

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$Exe = (Get-Item -LiteralPath $Exe -ErrorAction Stop).FullName

function New-SmokeTree([string]$Folder, [hashtable]$Files) {
    foreach ($name in $Files.Keys) {
        $path = Join-Path $Folder $name
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllBytes($path, [Text.Encoding]::ASCII.GetBytes($Files[$name]))
    }
}

function Assert-SmokeTree([string]$Folder, [hashtable]$Expected) {
    $files = @(Get-ChildItem -LiteralPath $Folder -File -Force -Recurse)
    if ($files.Count -ne $Expected.Count) { throw "Unexpected file count in $Folder" }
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

function Invoke-DirNamesStep([string[]]$Arguments, [int]$ExpectedExit = 0) {
    # Windows PowerShell may treat stderr from an expected rejection as a script error.
    $ErrorActionPreference = 'Continue'
    $output = & $Exe @Arguments 2>&1
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($code -ne $ExpectedExit) { throw "Unexpected exit $code for $Arguments. $output" }
    Assert-SmokeTree $first $expectedFirst
    Assert-SmokeTree $second $expectedSecond
    Assert-SmokeTree $third $initialFirst
}

function Remove-SmokeItem([string]$Path) {
    # Never follow links or remove a directory recursively by an unchecked path.
    $item = Get-Item -LiteralPath $Path -Force
    $real = (Resolve-Path -LiteralPath $Path).ProviderPath
    if (($real -cne $root -and !$real.StartsWith(($root + '\'), [StringComparison]::Ordinal)) -or
        ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unsafe cleanup path. Left the test directory in place: $root"
    }
    if ($item.PSIsContainer) {
        foreach ($child in $item.GetFileSystemInfos()) { Remove-SmokeItem $child.FullName }
    }
    $item.Delete()
}

$temp = (Get-Item -LiteralPath ([IO.Path]::GetTempPath()) -Force).FullName
$id = 'DirNames-Smoke-' + [Guid]::NewGuid().ToString('N')
$root = [IO.Path]::Combine($temp, $id)
[void](New-Item -ItemType Directory -Path $temp -Name $id)
try {
    $first = Join-Path $root 'First folder'
    $second = Join-Path $root 'Second folder'
    $third = Join-Path $root 'First folder copy'
    $csv = Join-Path $root 'pairs.csv'

    # Same size, different extensions. The ZIP files also have to swap names in place.
    $a = @{ 'sub\Notes.txt'='11111'; 'Data.bin'='abcde'; 'A.zip'='1'; 'B.zip'='22' }
    $b = @{ 'sub\001.TXT'='11111'; '002.bin'='abcde'; 'B.zip'='1'; 'A.zip'='22' }
    # The LOG groups are ambiguous and the other extensions are unmatched.
    $keepA = @{ 'a.log'='aa'; 'b.log'='bb'; 'only.png'='abc' }
    $keepB = @{ 'c.log'='cc'; 'd.log'='dd'; 'only.gif'='abc' }
    $initialFirst = $a + $keepA
    $initialSecond = $b + $keepB
    $expectedFirst = $initialFirst
    $expectedSecond = $initialSecond
    New-SmokeTree $first $initialFirst
    New-SmokeTree $second $initialSecond
    New-SmokeTree $third $initialFirst

    Invoke-DirNamesStep @('match', $first, $second, $csv)
    $pair = @(Import-Csv -LiteralPath $csv -Delimiter ';' -Encoding UTF8 | Where-Object {
        $fields = @($_.PSObject.Properties.Value)
        $fields[0] -ceq 'Notes.txt' -and $fields[1] -ceq '001.TXT' -and $fields[2] -eq '5'
    })
    if ($pair.Count -ne 1) { throw 'Expected one CSV row for the five-byte text files.' }
    Invoke-DirNamesStep @('rename', $csv, $third, '--apply') 1
    Invoke-DirNamesStep @('rename', $csv, $second)
    # Keep the target extension exactly, even if the reference uses a different case.
    $expectedSecond = @{ 'sub\Notes.TXT'='11111'; 'Data.bin'='abcde'; 'A.zip'='1'; 'B.zip'='22' } + $keepB
    Invoke-DirNamesStep @('rename', $csv, $second, '--apply')
    Invoke-DirNamesStep @('rename', $csv, $second, '--apply') 1

    # The first side must still use the original names recorded in the same CSV.
    Invoke-DirNamesStep @('rename', $csv, $first)
    $expectedFirst = @{ 'sub\001.txt'='11111'; '002.bin'='abcde'; 'B.zip'='1'; 'A.zip'='22' } + $keepA
    Invoke-DirNamesStep @('rename', $csv, $first, '--apply')
    Invoke-DirNamesStep @('undo', $csv, $third, '--apply') 1
    Invoke-DirNamesStep @('undo', $csv, $second)
    $expectedSecond = $initialSecond
    Invoke-DirNamesStep @('undo', $csv, $second, '--apply')
    $expectedFirst = $initialFirst
    Invoke-DirNamesStep @('undo', $csv, $first, '--apply')
}
finally {
    Remove-SmokeItem $root
}
Write-Output 'PASS: both directions, preview, duplicate handling, folder protection, names, contents and undo.'
