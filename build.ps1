# Windows PowerShell 5.1 or PowerShell 7. No elevation or network needed.
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw 'Missing x64 .NET Framework compiler.' }
$bin = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Force -Path $bin | Out-Null
Push-Location -LiteralPath (Join-Path $PSScriptRoot 'src')
try {
    $flags = '/nologo','/platform:x64','/codepage:65001','/optimize+','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/win32manifest:App.manifest'
    $common = 'Engine.cs','Windows.cs','Transaction.cs'
    $tests = Join-Path $bin 'Tests.exe'
    & $compiler @flags /target:exe /main:Tests "/out:$tests" @common Tests.cs
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    $app = Join-Path $bin 'eGPU-Fix-V3.exe'
    & $compiler @flags /target:winexe "/out:$app" @common App.cs
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    Get-FileHash -LiteralPath $app -Algorithm SHA256
} finally { Pop-Location }
