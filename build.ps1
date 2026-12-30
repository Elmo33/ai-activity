[CmdletBinding()]
param([switch]$Test, [switch]$Package)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $csc)) {throw 'This build requires Windows x64 with .NET Framework 4.8.'}
$references = @('WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\WindowsBase.dll',
    'System.Xaml.dll','System.dll','System.Core.dll','System.Web.Extensions.dll','System.Management.dll',
    'System.Drawing.dll','System.Xml.dll','System.Runtime.Serialization.dll') |
    ForEach-Object { '/r:' + (Join-Path $framework $_) }
$flags = @('/nologo','/platform:x64','/optimize+','/warn:4','/warnaserror+','/codepage:65001')
$null = New-Item -ItemType Directory -Force -Path 'out'
function Invoke-Compile([string[]]$Options) {
    & $csc $flags $references $Options
    if ($LASTEXITCODE -ne 0) {throw 'Compilation failed'}
}
$ui = @(Get-ChildItem -LiteralPath 'src' -Filter '*.cs' | Where-Object Name -ne 'Track.cs' | ForEach-Object FullName)
Invoke-Compile (@('/target:winexe','/main:ActivityHistory.Desktop','/out:out\AIActivity.exe','/win32icon:src\AIActivity.ico','/resource:src\Shell.xaml,Shell.xaml') + $ui)
Copy-Item -LiteralPath 'src\AIActivity.exe.config' -Destination 'out' -Force
Invoke-Compile @('/target:exe','/main:ActivityHistory.Track','/out:out\AITrack.exe','src\Track.cs')
if ($Test -or $Package) {
    $tests = @(Get-ChildItem -LiteralPath 'tests' -Filter '*.cs' | ForEach-Object FullName)
    Invoke-Compile (@('/target:exe','/main:ActivityHistory.Tests','/out:out\Tests.exe','/resource:src\Shell.xaml,Shell.xaml','src\Track.cs') + $ui + $tests)
    & '.\out\Tests.exe'
    if ($LASTEXITCODE -ne 0) {throw 'Tests failed'}
}
if ($Package) {
    $null = New-Item -ItemType Directory -Force -Path 'dist'
    $files = @('out\AIActivity.exe','out\AIActivity.exe.config','out\AITrack.exe',
        'scripts\Install.ps1','scripts\Uninstall.ps1','LICENSE','README.md','docs\tracking.md')
    $zip = Join-Path $PSScriptRoot 'dist\AI-Activity-windows-x64.zip'
    Compress-Archive -LiteralPath $files -DestinationPath $zip -Force
    $digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath "$zip.sha256" -Value "$digest  AI-Activity-windows-x64.zip" -Encoding ASCII
    Write-Output "Built $zip ($digest)"
}
