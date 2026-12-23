param(
    [string]$Configuration = "Release",
    [string]$HostDirZwCad = "E:\zwcad\1",
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot "src\OcrCad.slnx"

$localDotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
$dotnetExe = if (Test-Path $localDotnet) { $localDotnet } else { $null }
if (-not $dotnetExe) {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    $dotnetExe = if ($dotnetCmd) { $dotnetCmd.Source } else { $null }
    if (-not $dotnetExe -and $dotnetCmd) { $dotnetExe = $dotnetCmd.Path }
}
if (-not $dotnetExe -or -not (Test-Path $dotnetExe)) { throw "dotnet SDK not found." }
$sdks = & $dotnetExe --list-sdks
if (-not $sdks) { throw "No .NET SDK available at $dotnetExe" }

Push-Location $repoRoot
try {
    & $dotnetExe build $solution -c $Configuration -p:HostDirZwCad=$HostDirZwCad -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE" }

    if (-not $SkipTests) {
        $testDll = Join-Path $repoRoot "tests\Core.Tests\bin\$Configuration\net8.0\OcrCad.Core.Tests.dll"
        $workerTestDll = Join-Path $repoRoot "tests\Worker.Tests\bin\$Configuration\net8.0-windows\OcrCad.Worker.Tests.dll"
        $env:DOTNET_ROLL_FORWARD = "Major"
        & $dotnetExe vstest $testDll --logger:"console;verbosity=minimal"
        if ($LASTEXITCODE -ne 0) { throw "Core unit tests failed with exit code $LASTEXITCODE" }
        & $dotnetExe vstest $workerTestDll --logger:"console;verbosity=minimal"
        if ($LASTEXITCODE -ne 0) { throw "Worker unit tests failed with exit code $LASTEXITCODE" }

        $fakeHost = Join-Path $repoRoot "tests\FakeHost\bin\$Configuration\net8.0\OcrCad.FakeHost.exe"
        $worker = Join-Path $repoRoot "src\Worker\OcrCad.Worker\bin\$Configuration\net8.0-windows\OcrCad.Worker.exe"
        & $fakeHost --worker $worker
        if ($LASTEXITCODE -ne 0) { throw "FakeHost check failed with exit code $LASTEXITCODE" }
    }
} finally {
    Pop-Location
}
