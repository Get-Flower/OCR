param(
    [string]$Configuration = "Release",
    [string]$HostDirZwCad = "E:\zwcad\1",
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$deployRoot = Join-Path $repoRoot "deploy"
$hostDeploy = Join-Path $deployRoot "ZwCad2026"
$workerDeploy = Join-Path $deployRoot "Worker"

$localDotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
$dotnetExe = if (Test-Path $localDotnet) { $localDotnet } else { $null }
if (-not $dotnetExe) {
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    $dotnetExe = if ($dotnetCmd) { $dotnetCmd.Source } else { $null }
    if (-not $dotnetExe -and $dotnetCmd) { $dotnetExe = $dotnetCmd.Path }
}
if (-not $dotnetExe -or -not (Test-Path $dotnetExe)) { throw "dotnet SDK not found." }

& (Join-Path $PSScriptRoot "build.ps1") -Configuration $Configuration -HostDirZwCad $HostDirZwCad
if ($LASTEXITCODE -ne 0) { throw "Build step failed." }

New-Item -ItemType Directory -Force -Path $hostDeploy | Out-Null

$hostBin = Join-Path $repoRoot "src\Hosts\OcrCad.Host.ZwCad\bin\$Configuration"
Copy-Item (Join-Path $hostBin "OcrCad.Host.ZwCad.dll") $hostDeploy -Force
Copy-Item (Join-Path $hostBin "OcrCad.Core.dll") $hostDeploy -Force

$workerProj = Join-Path $repoRoot "src\Worker\OcrCad.Worker\OcrCad.Worker.csproj"
if (Test-Path $workerDeploy) { Remove-Item -Recurse -Force $workerDeploy }
Push-Location $repoRoot
try {
    if ($FrameworkDependent) {
        & $dotnetExe publish $workerProj -c $Configuration -o $workerDeploy -v minimal
    } else {
        & $dotnetExe publish $workerProj -c $Configuration -r win-x64 --self-contained true -p:PublishReadyToRun=true -o $workerDeploy -v minimal
    }
    if ($LASTEXITCODE -ne 0) { throw "Worker publish failed with exit code $LASTEXITCODE" }
} finally {
    Pop-Location
}

$pythonExe = $env:OCRCAD_PYTHON
if (-not $pythonExe) {
    $directCandidates = @(
        (Join-Path $env:USERPROFILE ".workbuddy\binaries\python\envs\default\Scripts\python.exe"),
        (Join-Path $env:USERPROFILE ".workbuddy\binaries\python\versions\3.13.12\python.exe"),
        (Join-Path $env:LOCALAPPDATA "Programs\Python\Python313\python.exe"),
        (Join-Path $env:LOCALAPPDATA "Programs\Python\Python312\python.exe")
    )
    foreach ($candidate in $directCandidates) {
        if (Test-Path $candidate) { $pythonExe = $candidate; break }
    }
}
if (-not $pythonExe) {
    $searchRoots = @(
        (Join-Path $env:LOCALAPPDATA "Programs\Python"),
        (Join-Path $env:USERPROFILE ".workbuddy\binaries\python\envs")
    )
    foreach ($root in $searchRoots) {
        if (Test-Path $root) {
            $found = Get-ChildItem -Path $root -Filter "python.exe" -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($found) { $pythonExe = $found.FullName; break }
        }
    }
}
if (-not $pythonExe) {
    foreach ($candidate in (Get-Command python -All -ErrorAction SilentlyContinue)) {
        $path = $candidate.Source
        if ($path -and $path -notlike "*\WindowsApps\*") { $pythonExe = $path; break }
    }
}
if ($pythonExe) {
    & $pythonExe (Join-Path $repoRoot "tools\check_commands.py")
    if ($LASTEXITCODE -ne 0) { throw "Command parity check failed." }
    & $pythonExe (Join-Path $repoRoot "tools\verify_deploy.py") --deploy $deployRoot
    if ($LASTEXITCODE -ne 0) { throw "Deployment verification failed." }
}

Write-Output "Package ready: $hostDeploy"
Write-Output "Worker ready:  $workerDeploy"
