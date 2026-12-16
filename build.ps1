[CmdletBinding()]
param(
    [switch]$SkipSelfTest,
    [switch]$SkipAdapterTest
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'src\JailbreakForge\JailbreakForge.csproj'
$dist = Join-Path $root 'dist'
$exe = Join-Path $dist 'JailbreakForge.exe'

Write-Host '[1/5] Cleaning dist...'
if (Test-Path -LiteralPath $dist) {
    Get-ChildItem -LiteralPath $dist -Force | Remove-Item -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $dist | Out-Null

Write-Host '[2/5] Publishing self-contained single-file exe (win-x64, Release)...'
& dotnet publish $project -p:PublishProfile=win-x64 -o $dist --nologo -v minimal
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}
if (-not (Test-Path -LiteralPath $exe)) {
    throw "Publish finished but executable was not found: $exe"
}

if ($SkipSelfTest) {
    Write-Host '[3/5] Built-in self-test skipped (-SkipSelfTest).'
}
else {
    Write-Host '[3/5] Running built-in self-test (91 checks)...'
    $report = Join-Path $root 'selftest-report.txt'
    $process = Start-Process -FilePath $exe -ArgumentList "--selftest `"$report`"" -Wait -PassThru
    if (-not (Test-Path -LiteralPath $report)) {
        throw "Self-test did not produce a report: $report"
    }
    $result = Select-String -LiteralPath $report -Pattern '^RESULT:' | Select-Object -Last 1
    if ($result) { Write-Host ('      ' + $result.Line) }
    if ($process.ExitCode -ne 0) {
        Write-Host '      Failed checks:'
        Select-String -LiteralPath $report -Pattern '^\[FAIL\]' | ForEach-Object { Write-Host ('      ' + $_.Line) }
        throw "Self-test failed with exit code $($process.ExitCode). See $report"
    }
}

if ($SkipAdapterTest) {
    Write-Host '[4/5] Harness adapter integration test skipped (-SkipAdapterTest).'
}
else {
    $nodeCommand = Get-Command node -ErrorAction SilentlyContinue
    if ($null -eq $nodeCommand) {
        Write-Host '[4/5] Node.js not found - harness adapter test skipped (optional, Node.js 18+ required).'
    }
    else {
        Write-Host '[4/5] Running harness adapter integration test (10 checks)...'
        & node (Join-Path $root 'tools\harness-adapter\test.js')
        if ($LASTEXITCODE -ne 0) {
            throw "Harness adapter integration test failed with exit code $LASTEXITCODE"
        }
    }
}

$sizeMb = [math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 2)
$hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host "[5/5] Done: $exe ($sizeMb MB)"
Write-Host "      SHA256: $hash"
