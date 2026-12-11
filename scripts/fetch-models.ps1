# Tải 2 file model OCR (nhị phân, không có trong repo này) từ repo gốc
# XJYdemons/JinChanChanTool, đặt vào đúng thư mục Resources/Models.
# Chạy từ thư mục gốc của repo này:
#   powershell -ExecutionPolicy Bypass -File scripts\fetch-models.ps1
# Ảnh tướng/đồ (769 PNG) và icon thì copy thư mục Resources từ bản clone
# repo gốc — xem docs/HUONG-DAN-BUILD.md.

$ErrorActionPreference = "Stop"
$base = "https://raw.githubusercontent.com/XJYdemons/JinChanChanTool/main/SourceCode/JinChanChanTool/Resources/Models"
$root = Split-Path -Parent $PSScriptRoot
$files = @(
    "PP-OCRv5_mobile_det_infer/inference.pdiparams",
    "PP-OCRv5_mobile_rec_infer/inference.pdiparams"
)
foreach ($rel in $files) {
    $dest = Join-Path $root "SourceCode\JinChanChanTool\Resources\Models\$rel"
    $dir = Split-Path -Parent $dest
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    if (Test-Path $dest) { Write-Host "Đã có: $rel"; continue }
    Write-Host "Đang tải: $rel ..."
    Invoke-WebRequest -Uri "$base/$rel" -OutFile $dest
}
Write-Host "Xong. Đã đủ 2 file model OCR."
