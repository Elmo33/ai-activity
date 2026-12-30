#requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param([switch]$DesktopShortcut)

$ErrorActionPreference = 'Stop'
$programs = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs'
$target = Join-Path $programs 'AI Activity'
$exe = Join-Path $target 'AIActivity.exe'
$manifest = 'AIActivity.install.json'
$files = @('AIActivity.exe', 'AIActivity.exe.config', 'AITrack.exe',
           'LICENSE', 'README.md', 'tracking.md', 'Install.ps1', 'Uninstall.ps1')

function Assert-RegularPath([string]$Path) {
    if ([IO.File]::GetAttributes($Path) -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing to overwrite a link at $Path"
    }
}

if (![Environment]::Is64BitOperatingSystem) { throw 'AI Activity requires 64-bit Windows.' }
if ($PSScriptRoot -eq $target) { throw 'Run Install.ps1 from a newly extracted release.' }
$hashes = [ordered]@{}
foreach ($name in $files) {
    $src = Join-Path $PSScriptRoot $name
    if (!(Test-Path -LiteralPath $src -PathType Leaf)) { throw "Extract the complete release. Missing $name" }
    Assert-RegularPath $src
    $hashes[$name] = (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash
}

# An update may replace only files from a previous verified installation.
foreach ($dir in @($programs, $target)) {
    if (Test-Path -LiteralPath $dir) { Assert-RegularPath $dir }
}
$stamp = Join-Path $target $manifest
$upgrade = Test-Path -LiteralPath $stamp -PathType Leaf
if ($upgrade) {
    Assert-RegularPath $stamp
    $previous = Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json
    if ($previous.format -ne 'AIActivity-1') { throw 'Unrecognized installation record.' }
}
foreach ($name in $files) {
    $dest = Join-Path $target $name
    if (!(Test-Path -LiteralPath $dest)) { continue }
    Assert-RegularPath $dest
    if (!$upgrade -or (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $previous.files.$name) {
        throw "Existing file is unmanaged or has changed. Preserving $dest"
    }
}

$locations = @([Environment]::GetFolderPath('Programs'))
if ($DesktopShortcut) { $locations += [Environment]::GetFolderPath('DesktopDirectory') }
$shell = New-Object -ComObject WScript.Shell
$newLinks = @()
foreach ($dir in $locations) {
    $path = Join-Path $dir 'AI Activity.lnk'
    if (Test-Path -LiteralPath $path) {
        Assert-RegularPath $path
        if (!$upgrade -or $shell.CreateShortcut($path).TargetPath -ne $exe) {
            throw "A different shortcut already exists at $path"
        }
    } else {
        $newLinks += $path
    }
}
if (!$PSCmdlet.ShouldProcess($target, 'Install AI Activity for the current user')) { return }

$null = [IO.Directory]::CreateDirectory($target)
$staging = Join-Path $target ([Guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($staging)
$replaced = @()
$added = @()
$createdLinks = @()
$destinations = $files + $manifest
try {
    foreach ($name in $files) {
        $temp = Join-Path $staging $name
        [IO.File]::Copy((Join-Path $PSScriptRoot $name), $temp)
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $hashes[$name]) {
            throw "File changed while copying $name"
        }
    }
    $record = [ordered]@{format = 'AIActivity-1'; files = $hashes}
    $record | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $staging $manifest) -Encoding UTF8
    foreach ($name in $destinations) {
        $temp = Join-Path $staging $name
        $dest = Join-Path $target $name
        if ($upgrade -and [IO.File]::Exists($dest)) {
            [IO.File]::Replace($temp, $dest, "$temp.bak")
            $replaced += $name
        } else {
            [IO.File]::Move($temp, $dest)
            $added += $name
        }
    }
    foreach ($path in $newLinks) {
        $link = $shell.CreateShortcut($path)
        $link.TargetPath = $exe
        $link.WorkingDirectory = $target
        $link.IconLocation = "$exe,0"
        $link.Description = 'Monitor local AI applications and tasks'
        $link.Save()
        $createdLinks += $path
    }
} catch {
    foreach ($path in $createdLinks) { [IO.File]::Delete($path) }
    foreach ($name in $added) { [IO.File]::Delete((Join-Path $target $name)) }
    foreach ($name in $replaced) {
        $backup = Join-Path $staging "$name.bak"
        [IO.File]::Replace($backup, (Join-Path $target $name), (Join-Path $staging $name))
    }
    throw
} finally {
    foreach ($name in $destinations) { [IO.File]::Delete((Join-Path $staging $name)) }
    # Keep any backups if rollback failed.
    if (![IO.Directory]::GetFileSystemEntries($staging).Length) { [IO.Directory]::Delete($staging, $false) }
}
foreach ($name in $replaced) { [IO.File]::Delete((Join-Path $staging "$name.bak")) }
if ([IO.Directory]::Exists($staging)) { [IO.Directory]::Delete($staging, $false) }
Write-Output "Installed AI Activity in $target"
