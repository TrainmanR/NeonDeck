$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$metadata = Join-Path $env:WINDIR 'System32\WinMetadata'
$gac = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL'
$references = @(
 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'Microsoft.CSharp.dll', 'System.Security.dll', 'System.Net.Http.dll', 'System.Web.dll', 'System.Web.Extensions.dll',
 (Join-Path $framework 'System.Runtime.WindowsRuntime.dll'),
 (Join-Path $framework 'WPF\UIAutomationClient.dll'),
 (Join-Path $framework 'WPF\UIAutomationTypes.dll'),
 (Join-Path $framework 'WPF\WindowsBase.dll'),
 (Get-ChildItem (Join-Path $gac 'System.Runtime') -Filter System.Runtime.dll -Recurse | Select-Object -First 1 -ExpandProperty FullName),
 (Get-ChildItem (Join-Path $gac 'System.Threading.Tasks') -Filter System.Threading.Tasks.dll -Recurse | Select-Object -First 1 -ExpandProperty FullName),
 (Get-ChildItem (Join-Path $gac 'System.Runtime.InteropServices.WindowsRuntime') -Filter System.Runtime.InteropServices.WindowsRuntime.dll -Recurse | Select-Object -First 1 -ExpandProperty FullName),
 (Join-Path $metadata 'Windows.Foundation.winmd'),
 (Join-Path $metadata 'Windows.Media.winmd'),
 (Join-Path $metadata 'Windows.Storage.winmd')
)
$compilerArgs = @('/nologo','/target:winexe','/platform:x64','/optimize+',('/out:' + (Join-Path $PSScriptRoot 'NeonDeck.exe')))
$compilerArgs += $references | ForEach-Object { '/r:' + $_ }
$compilerArgs += Join-Path $PSScriptRoot 'NeonDeck.cs'
$compilerArgs += Join-Path $PSScriptRoot 'Layout.cs'
$compilerArgs += Join-Path $PSScriptRoot 'SpotifyQueue.cs'
$compilerArgs += Join-Path $PSScriptRoot 'QueueWindows.cs'
$compilerArgs += Join-Path $PSScriptRoot 'WindowsAppearance.cs'
$compilerArgs += Join-Path $PSScriptRoot 'AssemblyInfo.cs'
$compilerArgs += Join-Path $PSScriptRoot 'WindowLayer.cs'
& (Join-Path $framework 'csc.exe') @compilerArgs
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Write-Output 'Built NeonDeck.exe'
