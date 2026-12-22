# Kinect Omni-Suite — World-Class Super-Resolution Installer (v1.2.0)
# Creates Python 3.12 .venv with DirectML GPU acceleration for GTX 1050 Ti
# and downloads Tier 2 (Fast Neural) + Tier 3 (World-Class FP16) ONNX models.
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$VenvDir = Join-Path $Root ".venv"
$ModelsDir = Join-Path $Root "models"
$ReqFile = Join-Path $Root "requirements.txt"

New-Item -ItemType Directory -Force -Path $ModelsDir | Out-Null

$UvCmd = Get-Command uv -ErrorAction SilentlyContinue
if ($UvCmd) {
    $UvExe = $UvCmd.Source
} elseif (Test-Path "G:\Program Files\Python313\Scripts\uv.exe") {
    $UvExe = "G:\Program Files\Python313\Scripts\uv.exe"
} else {
    throw "uv not found. Install uv or add it to PATH."
}

Write-Host "[1/3] Creating Python 3.12 virtual environment at $VenvDir..." -ForegroundColor Cyan
if (-not (Test-Path (Join-Path $VenvDir "Scripts\python.exe"))) {
    & $UvExe venv --python 3.12 $VenvDir
    if ($LASTEXITCODE -ne 0) { throw "uv venv failed" }
}

Write-Host "[2/3] Installing onnxruntime-directml, OpenCV, imageio-ffmpeg..." -ForegroundColor Cyan
& $UvExe pip install --python (Join-Path $VenvDir "Scripts\python.exe") -r $ReqFile
if ($LASTEXITCODE -ne 0) { throw "uv pip install failed" }

Write-Host "[3/3] Downloading ONNX Super-Resolution models into $ModelsDir..." -ForegroundColor Cyan

function Download-Model($TargetPath, $Urls) {
    if ((Test-Path $TargetPath) -and ((Get-Item $TargetPath).Length -gt 1000000)) {
        Write-Host "      $(Split-Path -Leaf $TargetPath) already present." -ForegroundColor DarkGray
        return $true
    }
    foreach ($u in $Urls) {
        Write-Host "      Trying $u ..." -ForegroundColor DarkCyan
        curl.exe -L --fail --retry 2 -o $TargetPath $u
        if ($LASTEXITCODE -eq 0 -and (Test-Path $TargetPath) -and ((Get-Item $TargetPath).Length -gt 1000000)) {
            $mb = [Math]::Round((Get-Item $TargetPath).Length / 1MB, 1)
            Write-Host "      Downloaded $(Split-Path -Leaf $TargetPath) ($mb MB)" -ForegroundColor Green
            return $true
        }
        Remove-Item -Force -ErrorAction SilentlyContinue $TargetPath
    }
    Write-Host "      WARN: Could not download $(Split-Path -Leaf $TargetPath)." -ForegroundColor Yellow
    return $false
}

$FastOk = Download-Model (Join-Path $ModelsDir "realesr-general-x4v3.onnx") @(
    "https://huggingface.co/Heliosoph/realesrgan-onnx/resolve/main/realesr-general-x4v3.onnx"
)

$MasterOk = Download-Model (Join-Path $ModelsDir "RealESRGANx4_fp16.onnx") @(
    "https://huggingface.co/FuryTMP/RealESRGANx4_fp16/resolve/main/RealESRGANx4_fp16.onnx",
    "https://huggingface.co/qualcomm/Real-ESRGAN-x4plus/resolve/83db0da6e1b4969f85fe60ee713bd2c2b3160c23/Real-ESRGAN-x4plus.onnx"
)

# Verify DirectML provider
Write-Host "`nVerifying DirectML GPU execution provider..." -ForegroundColor Cyan
& (Join-Path $VenvDir "Scripts\python.exe") -c "import onnxruntime as ort; p = ort.get_available_providers(); print('Providers:', p); assert 'DmlExecutionProvider' in p, 'DirectML missing'"

Write-Host "`nDONE! Super-Resolution Studio ready (Fast=$FastOk, Master=$MasterOk)." -ForegroundColor Green
Write-Host "Drop any extra .onnx super-res models (SPAN, HAT-L, DAT, SwinIR, 4x-UltraSharp) directly into $ModelsDir" -ForegroundColor Yellow
