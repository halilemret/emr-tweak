$ErrorActionPreference = "Stop"

$RootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$SourceFile = Join-Path $RootDir "src\EmrTweak.cs"
$SetupSourceFile = Join-Path $RootDir "src\EmrTweakSetup.cs"
$OutputExe = Join-Path $RootDir "EmrTweak.exe"
$SetupExe = Join-Path $RootDir "EmrTweak-Setup.exe"
$DistDir = Join-Path $RootDir "dist"
$FxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$CscPath = Join-Path $FxDir "csc.exe"

if (-not (Test-Path $CscPath)) {
    Write-Error "csc.exe bulunamadi: $CscPath"
    exit 1
}

if (-not (Test-Path $SourceFile)) {
    Write-Error "Kaynak dosya bulunamadi: $SourceFile"
    exit 1
}

if (-not (Test-Path $SetupSourceFile)) {
    Write-Error "Setup kaynak dosyasi bulunamadi: $SetupSourceFile"
    exit 1
}

# Stop running instances so EXEs are not locked during build
Get-Process -Name "EmrTweak", "EmrTweak-Setup" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

$References = @(
    "$FxDir\System.dll",
    "$FxDir\System.Core.dll",
    "$FxDir\System.Xml.dll",
    "$FxDir\System.Xaml.dll",
    "$FxDir\System.Management.dll",
    "$FxDir\System.ServiceProcess.dll",
    "$FxDir\WPF\PresentationFramework.dll",
    "$FxDir\WPF\PresentationCore.dll",
    "$FxDir\WPF\WindowsBase.dll"
)

$CscArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/codepage:65001",
    "/out:$OutputExe"
)

foreach ($ref in $References) {
    $CscArgs += "/reference:$ref"
}

$CscArgs += $SourceFile

$ModulesDir = Join-Path $RootDir "src\Modules"
$ModuleFiles = @(Get-ChildItem -Path $ModulesDir -Filter "*.cs" -ErrorAction SilentlyContinue | Sort-Object FullName)
foreach ($modFile in $ModuleFiles) {
    $CscArgs += $modFile.FullName
}

Write-Host ("Derleniyor: {0} ({1} modul dosyasi dahil)" -f $OutputExe, $ModuleFiles.Count) -ForegroundColor Cyan
& $CscPath @CscArgs
if ($LASTEXITCODE -ne 0) {
    Write-Error "Derleme basarisiz oldu (ExitCode=$LASTEXITCODE)"
    exit $LASTEXITCODE
}

if (-not (Test-Path $OutputExe)) {
    Write-Error "Cikti dosyasi olusturulamadi: $OutputExe"
    exit 1
}

$FileInfo = Get-Item $OutputExe
Write-Host ("Derleme basarili: {0} ({1:N0} bayt)" -f $OutputExe, $FileInfo.Length) -ForegroundColor Green

# Compile standalone Setup EXE with embedded EmrTweak.exe resource
$SetupReferences = @(
    "$FxDir\System.dll",
    "$FxDir\System.Core.dll",
    "$FxDir\System.Xml.dll",
    "$FxDir\System.Xaml.dll",
    "$FxDir\WPF\PresentationFramework.dll",
    "$FxDir\WPF\PresentationCore.dll",
    "$FxDir\WPF\WindowsBase.dll"
)

$SetupArgs = @(
    "/nologo",
    "/target:winexe",
    "/platform:x64",
    "/optimize+",
    "/codepage:65001",
    "/resource:$OutputExe,EmrTweak.exe",
    "/out:$SetupExe"
)

foreach ($ref in $SetupReferences) {
    $SetupArgs += "/reference:$ref"
}

$SetupArgs += $SetupSourceFile

Write-Host "Derleniyor (Setup): $SetupExe" -ForegroundColor Cyan
& $CscPath @SetupArgs
if ($LASTEXITCODE -ne 0) {
    Write-Error "Setup derlemesi basarisiz oldu (ExitCode=$LASTEXITCODE)"
    exit $LASTEXITCODE
}

if (-not (Test-Path $SetupExe)) {
    Write-Error "Setup dosyasi olusturulamadi: $SetupExe"
    exit 1
}

$SetupInfo = Get-Item $SetupExe
Write-Host ("Setup derleme basarili: {0} ({1:N0} bayt)" -f $SetupExe, $SetupInfo.Length) -ForegroundColor Green

# Prepare dist/ release artifacts
if (-not (Test-Path $DistDir)) {
    New-Item -ItemType Directory -Path $DistDir -Force | Out-Null
}

$DistSetup = Join-Path $DistDir "EmrTweak-Setup.exe"
$DistPortable = Join-Path $DistDir "EmrTweak-Portable.exe"
$DistChecksums = Join-Path $DistDir "SHA256SUMS.txt"

Copy-Item -Path $SetupExe -Destination $DistSetup -Force
Copy-Item -Path $OutputExe -Destination $DistPortable -Force

$HashSetup = (Get-FileHash -Path $DistSetup -Algorithm SHA256).Hash.ToLowerInvariant()
$HashPortable = (Get-FileHash -Path $DistPortable -Algorithm SHA256).Hash.ToLowerInvariant()
$ChecksumLines = @(
    "$HashSetup  EmrTweak-Setup.exe",
    "$HashPortable  EmrTweak-Portable.exe"
)
Set-Content -Path $DistChecksums -Value $ChecksumLines -Encoding UTF8

Write-Host "Dagitim dosyalari hazir: $DistDir" -ForegroundColor Green
exit 0
