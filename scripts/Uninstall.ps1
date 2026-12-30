#requires -Version 5.1
[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
$programs = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs'
$target = Join-Path $programs 'AI Activity'
$exe = Join-Path $target 'AIActivity.exe'
$stamp = Join-Path $target 'AIActivity.install.json'
$files = @('AIActivity.exe', 'AIActivity.exe.config', 'AITrack.exe',
           'LICENSE', 'README.md', 'tracking.md', 'Install.ps1', 'Uninstall.ps1')
if (!(Test-Path -LiteralPath $stamp -PathType Leaf)) { throw 'No managed AI Activity installation was found.' }
foreach ($path in @($programs, $target, $stamp)) {
    if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing to uninstall via a link at $path"
    }
}
$previous = Get-Content -LiteralPath $stamp -Raw | ConvertFrom-Json
if ($previous.format -ne 'AIActivity-1') { throw 'Unrecognized installation record.' }

# Never accept destination paths from the manifest. Preserve any extra files.
$paths = @()
foreach ($name in $files) {
    $dest = Join-Path $target $name
    if (!(Test-Path -LiteralPath $dest)) { continue }
    if (([IO.File]::GetAttributes($dest) -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $previous.files.$name) {
        throw "File has changed. Preserving $dest"
    }
    $paths += $dest
}
if (!$PSCmdlet.ShouldProcess($target, 'Remove AI Activity for the current user')) { return }

foreach ($file in $paths) {
    try {
        $probe = [IO.File]::Open($file, 'Open', 'ReadWrite', 'None')
        $probe.Dispose()
    } catch { throw 'Close AI Activity, AITrack and any open installation files before uninstalling.' }
}

$shell = New-Object -ComObject WScript.Shell
foreach ($folder in @('Programs', 'DesktopDirectory')) {
    $path = Join-Path ([Environment]::GetFolderPath($folder)) 'AI Activity.lnk'
    if ((Test-Path -LiteralPath $path -PathType Leaf) -and
        !([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) -and
        $shell.CreateShortcut($path).TargetPath -eq $exe) {
        [IO.File]::Delete($path)
    }
}
$key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run', $true)
if ($null -ne $key) {
    try {
        if ($key.GetValue('AI Activity') -eq ('"' + $exe + '" --minimized')) {
            $key.DeleteValue('AI Activity', $false)
        }
    } finally { $key.Dispose() }
}
foreach ($path in $paths) { [IO.File]::Delete($path) }
[IO.File]::Delete($stamp)
if (![IO.Directory]::GetFileSystemEntries($target).Length) { [IO.Directory]::Delete($target, $false) }
Write-Output 'Uninstalled AI Activity. Any extra files and user configuration are preserved.'
