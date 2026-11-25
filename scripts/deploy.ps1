<#
.SYNOPSIS
  Triển khai SmartPS Web lên máy chủ (PLAN 6.10, ADR-006, ADR-011). Chạy bằng PowerShell "Run as administrator" trên máy chủ.

.DESCRIPTION
  1. Sao lưu database (scripts\backup.ps1) – không có bản backup mới thì dừng.
  2. Build bản Production: Angular (npm ci + build) và API (dotnet publish) vào thư mục phát hành mới.
  3. Dừng service SmartPSWeb, chạy migrate + seed bằng tài khoản SmartPSMigrator, đổi thư mục chạy sang bản mới.
  4. Khởi động lại service, kiểm tra /health/ready; lỗi thì quay về bản trước.
  Chuỗi kết nối của migrator lấy từ biến môi trường SMARTPS_MIGRATOR_CONNECTION (không ghi vào file).

.EXAMPLE
  $env:SMARTPS_MIGRATOR_CONNECTION = "Server=localhost;Database=SmartPS;User Id=SmartPSMigrator;Password=...;Encrypt=True"
  powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1
#>
[CmdletBinding()]
param(
    [string]$InstallRoot = 'C:\SmartPS\web',
    [string]$ServiceName = 'SmartPSWeb',
    [string]$HealthUrl = 'http://127.0.0.1:5080/health/ready',
    [switch]$SkipBackup
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$release = Join-Path $InstallRoot "releases\$stamp"
$current = Join-Path $InstallRoot 'current'

function Step([string]$message) { Write-Host "==> $message" -ForegroundColor Cyan }

if (-not $env:SMARTPS_MIGRATOR_CONNECTION) {
    throw 'Set SMARTPS_MIGRATOR_CONNECTION (SmartPSMigrator login) before deploying.'
}

if (-not $SkipBackup) {
    Step 'Backup database'
    & (Join-Path $PSScriptRoot 'backup.ps1')
}

Step 'Build Angular (production)'
Push-Location (Join-Path $repo 'smartps-web')
try {
    npm ci --no-audit --no-fund
    npm run build
} finally { Pop-Location }

Step "Publish API to $release"
dotnet publish (Join-Path $repo 'SmartPS.Web.Api') -c Release -o $release --nologo
Copy-Item -Recurse -Force (Join-Path $repo 'smartps-web\dist\smartps-web\browser\*') (Join-Path $release 'wwwroot')

$previous = if (Test-Path $current) { (Get-Item $current).Target } else { $null }

Step "Stop service $ServiceName"
if (Get-Service $ServiceName -ErrorAction SilentlyContinue) { Stop-Service $ServiceName -Force }

Step 'Migrate database (SmartPSMigrator)'
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:ConnectionStrings__DefaultConnection = $env:SMARTPS_MIGRATOR_CONNECTION
try {
    & (Join-Path $release 'SmartPS.Web.Api.exe') --migrate
    if ($LASTEXITCODE -ne 0) { throw "Migration failed (exit $LASTEXITCODE)." }
} finally {
    Remove-Item Env:ConnectionStrings__DefaultConnection -ErrorAction SilentlyContinue
}

Step 'Switch current release'
if (Test-Path $current) { (Get-Item $current).Delete() }
New-Item -ItemType SymbolicLink -Path $current -Target $release | Out-Null

if (-not (Get-Service $ServiceName -ErrorAction SilentlyContinue)) {
    Step "Create service $ServiceName (virtual account NT SERVICE\$ServiceName)"
    New-Service -Name $ServiceName -BinaryPathName "`"$current\SmartPS.Web.Api.exe`"" -DisplayName 'SmartPS Web' -StartupType Automatic | Out-Null
    sc.exe config $ServiceName obj= "NT SERVICE\$ServiceName" | Out-Null
    sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
}

Step "Start service $ServiceName"
Start-Service $ServiceName
$healthy = $false
foreach ($i in 1..30) {
    Start-Sleep -Seconds 2
    try {
        if ((Invoke-WebRequest $HealthUrl -UseBasicParsing -TimeoutSec 5).StatusCode -eq 200) { $healthy = $true; break }
    } catch { }
}

if (-not $healthy) {
    Write-Warning 'Health check failed – rolling back to the previous release (database stays migrated; restore from backup if needed).'
    Stop-Service $ServiceName -Force
    if ($previous) {
        (Get-Item $current).Delete()
        New-Item -ItemType SymbolicLink -Path $current -Target $previous | Out-Null
        Start-Service $ServiceName
    }
    throw 'Deployment failed.'
}

Step "Deployed $stamp"
