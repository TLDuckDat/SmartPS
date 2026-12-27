<#
.SYNOPSIS
    Mở app SmartPS kèm trang mã lấy xe để tự thử làn ra, không cần máy quét.
.DESCRIPTION
    Trang tự thêm xe mới và lưu trong thư mục demo_qr (git bỏ qua). Mỗi máy dùng dữ liệu và mã của riêng máy đó.
    Chạy từ thư mục gốc repo:  powershell -ExecutionPolicy Bypass -File scripts/demo-qr.ps1
    Chỉ dùng để demo: trang chứa mã lấy xe dạng rõ, không bật ở bãi xe thật.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$folder = Join-Path $root 'demo_qr'
$page = Join-Path $folder 'Ma_lay_xe.html'
$env:SMARTPS_DemoCodes__Folder = $folder

dotnet build (Join-Path $root 'SmartPS') -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build app thất bại.' }
Start-Process dotnet -ArgumentList 'run', '--no-build', '--project', "`"$(Join-Path $root 'SmartPS')`"" -WorkingDirectory $root -WindowStyle Hidden

Write-Host 'Đang mở app...'
for ($i = 0; $i -lt 60 -and -not (Test-Path (Join-Path $folder 'du_lieu.js')); $i++) { Start-Sleep 1 }
if (Test-Path $page) { Start-Process $page }
else { Write-Host 'Chưa tạo được trang. Hãy kiểm tra app đã kết nối cơ sở dữ liệu chưa.' -ForegroundColor Yellow }
