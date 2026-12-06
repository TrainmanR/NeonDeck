$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$queueTest = Join-Path $PSScriptRoot 'QueueTests.exe'
& $compiler /nologo ('/out:' + $queueTest) /r:System.Net.Http.dll /r:System.Security.dll /r:System.Web.dll /r:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'AssemblyInfo.cs') (Join-Path $PSScriptRoot 'SpotifyQueue.cs') (Join-Path $PSScriptRoot 'QueueTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Queue test compilation failed.' }
& $queueTest
if ($LASTEXITCODE -ne 0) { throw 'Queue tests failed.' }
$layoutTest = Join-Path $PSScriptRoot 'LayoutTests.exe'
& $compiler /nologo ('/out:' + $layoutTest) (Join-Path $PSScriptRoot 'Layout.cs') (Join-Path $PSScriptRoot 'LayoutTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Layout test compilation failed.' }
& $layoutTest
if ($LASTEXITCODE -ne 0) { throw 'Layout tests failed.' }
