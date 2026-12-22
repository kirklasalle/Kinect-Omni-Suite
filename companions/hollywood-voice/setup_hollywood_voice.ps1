# Kinect Omni-Suite — Hollywood Voice Stack Installer (Local Speed King Default)
# Creates Python 3.12 .venv via uv, installs ONNX audio deps, and downloads:
#   - Kokoro-82M v1.0 ONNX + voices-v1.0.bin (~350 MB)
#   - NVIDIA Parakeet TDT 0.6B v3 int8 ONNX (~640 MB)
$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$VenvDir = Join-Path $Root ".venv"
$ModelsDir = Join-Path $Root "models"
$ReqFile = Join-Path $Root "requirements.txt"

New-Item -ItemType Directory -Force -Path $ModelsDir | Out-Null

# Locate uv
$UvCmd = Get-Command uv -ErrorAction SilentlyContinue
if ($UvCmd) {
    $UvExe = $UvCmd.Source
} elseif (Test-Path "G:\Program Files\Python313\Scripts\uv.exe") {
    $UvExe = "G:\Program Files\Python313\Scripts\uv.exe"
} else {
    throw "uv not found. Install uv or add it to PATH."
}

Write-Host "[1/4] Creating Python 3.12 virtual environment at $VenvDir..." -ForegroundColor Cyan
if (-not (Test-Path (Join-Path $VenvDir "Scripts\python.exe"))) {
    & $UvExe venv --python 3.12 $VenvDir
    if ($LASTEXITCODE -ne 0) { throw "uv venv failed" }
} else {
    Write-Host "      Existing .venv found — reusing." -ForegroundColor DarkGray
}

Write-Host "[2/4] Installing dependencies from requirements.txt..." -ForegroundColor Cyan
& $UvExe pip install --python (Join-Path $VenvDir "Scripts\python.exe") -r $ReqFile
if ($LASTEXITCODE -ne 0) { throw "uv pip install failed" }

Write-Host "[3/4] Downloading Kokoro-82M v1.0 ONNX models..." -ForegroundColor Cyan
$KokoroOnnx = Join-Path $ModelsDir "kokoro-v1.0.onnx"
$KokoroVoices = Join-Path $ModelsDir "voices-v1.0.bin"

if (-not (Test-Path $KokoroOnnx)) {
    curl.exe -L --fail --retry 3 -o $KokoroOnnx "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/kokoro-v1.0.onnx"
    if ($LASTEXITCODE -ne 0) { throw "Failed to download kokoro-v1.0.onnx" }
} else {
    Write-Host "      kokoro-v1.0.onnx already present." -ForegroundColor DarkGray
}

if (-not (Test-Path $KokoroVoices)) {
    curl.exe -L --fail --retry 3 -o $KokoroVoices "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/voices-v1.0.bin"
    if ($LASTEXITCODE -ne 0) { throw "Failed to download voices-v1.0.bin" }
} else {
    Write-Host "      voices-v1.0.bin already present." -ForegroundColor DarkGray
}

Write-Host "[4/4] Downloading & extracting NVIDIA Parakeet TDT 0.6B v3 int8 ONNX..." -ForegroundColor Cyan
$ParakeetDir = Join-Path $ModelsDir "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8"
$ParakeetTar = Join-Path $ModelsDir "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2"

if (-not (Test-Path (Join-Path $ParakeetDir "tokens.txt"))) {
    if (-not (Test-Path $ParakeetTar)) {
        curl.exe -L --fail --retry 3 -o $ParakeetTar "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8.tar.bz2"
        if ($LASTEXITCODE -ne 0) { throw "Failed to download Parakeet TDT archive" }
    }
    Write-Host "      Extracting archive via Python tarfile..." -ForegroundColor DarkCyan
    & (Join-Path $VenvDir "Scripts\python.exe") -c "import tarfile; tf = tarfile.open(r'$ParakeetTar', 'r:bz2'); tf.extractall(r'$ModelsDir'); tf.close()"
    if ($LASTEXITCODE -ne 0) { throw "Failed to extract Parakeet archive" }
    Remove-Item -Force -ErrorAction SilentlyContinue $ParakeetTar
} else {
    Write-Host "      Parakeet TDT 0.6B v3 int8 already extracted." -ForegroundColor DarkGray
}

Write-Host "`nDONE! Local Speed King (Parakeet TDT 0.6B v3 + Kokoro-82M) is installed." -ForegroundColor Green
Write-Host "Run daemon: `"$VenvDir\Scripts\python.exe`" `"$Root\voice_daemon.py`"" -ForegroundColor Yellow
