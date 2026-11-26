$ErrorActionPreference = "Stop"

$RootDir = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$BuildScript = Join-Path $RootDir "build.ps1"
$ExePath = Join-Path $RootDir "EmrTweak.exe"
$SetupExePath = Join-Path $RootDir "EmrTweak-Setup.exe"
$DistSetupPath = Join-Path $RootDir "dist\EmrTweak-Setup.exe"
$DistPortablePath = Join-Path $RootDir "dist\EmrTweak-Portable.exe"
$DistChecksumsPath = Join-Path $RootDir "dist\SHA256SUMS.txt"

Write-Host "=== EMR Tweak Doğrulama Paketi ===" -ForegroundColor Cyan

# 1. Build Verification
& powershell -NoProfile -ExecutionPolicy Bypass -File $BuildScript
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $ExePath) -or -not (Test-Path $SetupExePath)) {
    Write-Host "[FAIL] BUILD_OK" -ForegroundColor Red
    exit 1
}
Write-Host "[PASS] BUILD_OK" -ForegroundColor Green

foreach ($DistFile in @($DistSetupPath, $DistPortablePath, $DistChecksumsPath)) {
    if (-not (Test-Path $DistFile)) {
        Write-Host "[FAIL] DIST_ARTIFACT_MISSING: $DistFile" -ForegroundColor Red
        exit 1
    }
}
Write-Host "[PASS] DIST_ARTIFACTS_OK" -ForegroundColor Green

function Invoke-WinExeCapture {
    param(
        [string]$FilePath,
        [string]$Arguments
    )
    $outFile = Join-Path $env:TEMP ("emrtweak_out_" + [Guid]::NewGuid().ToString("N") + ".txt")
    $errFile = Join-Path $env:TEMP ("emrtweak_err_" + [Guid]::NewGuid().ToString("N") + ".txt")
    try {
        $proc = Start-Process -FilePath $FilePath -ArgumentList $Arguments -Wait -PassThru -NoNewWindow -RedirectStandardOutput $outFile -RedirectStandardError $errFile
        $stdout = if (Test-Path $outFile) { Get-Content -Path $outFile -Raw -Encoding UTF8 } else { "" }
        $stderr = if (Test-Path $errFile) { Get-Content -Path $errFile -Raw -Encoding UTF8 } else { "" }
        return [PSCustomObject]@{
            ExitCode = $proc.ExitCode
            Output = ($stdout + "`n" + $stderr).Trim()
        }
    } finally {
        Remove-Item $outFile -Force -ErrorAction SilentlyContinue
        Remove-Item $errFile -Force -ErrorAction SilentlyContinue
    }
}

# 2. Run --self-test and capture output
$SelfRes = Invoke-WinExeCapture -FilePath $ExePath -Arguments "--self-test"
Write-Host $SelfRes.Output

if ($SelfRes.ExitCode -ne 0) {
    Write-Host "[FAIL] SELF_TEST_EXIT=$($SelfRes.ExitCode)" -ForegroundColor Red
    exit 1
}

if ($SelfRes.Output -match "CATALOG_COUNT=(\d+)") {
    $Count = [int]$Matches[1]
    if ($Count -ge 60) {
        Write-Host "[PASS] CATALOG_COUNT=$Count (>= 60)" -ForegroundColor Green
    } else {
        Write-Host "[FAIL] CATALOG_COUNT=$Count (< 60)" -ForegroundColor Red
        exit 1
    }
} else {
    Write-Host "[FAIL] CATALOG_COUNT çıktısı bulunamadı" -ForegroundColor Red
    exit 1
}

foreach ($Marker in @(
    "BILINGUAL_CHECK_OK",
    "NO_ATLAS_DEPENDENCY_OK",
    "LIVE_STATE_SCAN_OK",
    "REVERSIBLE_REGISTRY_TEST_OK",
    "SNAPSHOT_BACKUP_OK",
    "RUNPROCESS_ASYNC_OK",
    "METRICS_REPORT_OK",
    "CLEANER_SCAN_OK",
    "PROFILE_JSON_OK",
    "UI_INSTANTIATION_OK (Tabs=8, LangSwitch=True)",
    "SELF_TEST_RESULT=PASS"
)) {
    if ($SelfRes.Output -match [regex]::Escape($Marker)) {
        Write-Host "[PASS] $Marker" -ForegroundColor Green
    } else {
        Write-Host "[FAIL] $Marker bulunamadı" -ForegroundColor Red
        exit 1
    }
}

# 3. Verify --list-tweaks output
$ListRes = Invoke-WinExeCapture -FilePath $ExePath -Arguments "--list-tweaks"
if ($ListRes.ExitCode -ne 0) {
    Write-Host "[FAIL] --list-tweaks exit code $($ListRes.ExitCode)" -ForegroundColor Red
    exit 1
}
$TweakRows = ($ListRes.Output -split "`r?`n") | Where-Object { $_ -match "\t" }
if ($TweakRows.Count -ge 60) {
    Write-Host "[PASS] LIST_TWEAKS_COUNT=$($TweakRows.Count)" -ForegroundColor Green
} else {
    Write-Host "[FAIL] LIST_TWEAKS_COUNT=$($TweakRows.Count) (< 60)" -ForegroundColor Red
    exit 1
}

# 4. Verify Setup installer --self-test
$SetupRes = Invoke-WinExeCapture -FilePath $SetupExePath -Arguments "--self-test"
Write-Host $SetupRes.Output

if ($SetupRes.ExitCode -ne 0) {
    Write-Host "[FAIL] SETUP_SELF_TEST_EXIT=$($SetupRes.ExitCode)" -ForegroundColor Red
    exit 1
}

foreach ($SetupMarker in @(
    "SETUP_PAYLOAD_OK",
    "SETUP_INSTALL_TEST_OK",
    "SETUP_UI_OK (LangSwitch=True)",
    "SETUP_ESCAPING_OK",
    "SETUP_SELF_TEST_RESULT=PASS"
)) {
    if ($SetupRes.Output -match [regex]::Escape($SetupMarker)) {
        Write-Host "[PASS] $SetupMarker" -ForegroundColor Green
    } else {
        Write-Host "[FAIL] $SetupMarker bulunamadı" -ForegroundColor Red
        exit 1
    }
}

Write-Host "=== TÜM DOĞRULAMALAR BAŞARILI ===" -ForegroundColor Green
exit 0
