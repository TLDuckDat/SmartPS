<#
.SYNOPSIS
  Sao lưu database SmartPS (PLAN 6.10, SEC-92): backup nén + kiểm tra (RESTORE VERIFYONLY), giữ 30 bản gần nhất,
  đẩy bản sao ra ngoài máy bằng rclone nếu đã cấu hình remote. Dùng cho Task Scheduler lúc 02:00 và trước mỗi lần deploy.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\backup.ps1
  # Task Scheduler (chạy với tài khoản có quyền backup SQL):
  schtasks /Create /TN "SmartPS Backup" /SC DAILY /ST 02:00 /RU SYSTEM /TR "powershell -ExecutionPolicy Bypass -File C:\SmartPS\scripts\backup.ps1"
#>
[CmdletBinding()]
param(
    [string]$SqlInstance = 'localhost',
    [string]$Database = 'SmartPS',
    [string]$BackupDir = 'C:\ProgramData\SmartPS\backups',
    [int]$Keep = 30,
    [string]$RcloneRemote = $env:SMARTPS_RCLONE_REMOTE
)

$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $BackupDir | Out-Null
$file = Join-Path $BackupDir ("{0}-{1}.bak" -f $Database, (Get-Date -Format 'yyyyMMdd-HHmmss'))

Write-Host "Backing up $Database to $file"
$edition = (sqlcmd -S $SqlInstance -E -h -1 -W -Q "SET NOCOUNT ON; SELECT CONVERT(nvarchar(128), SERVERPROPERTY('Edition'))" | Out-String).Trim()
$backupOpts = if ($edition -match 'Express') { "CHECKSUM, INIT" } else { "COMPRESSION, CHECKSUM, INIT" }
sqlcmd -S $SqlInstance -E -b -Q "BACKUP DATABASE [$Database] TO DISK = N'$file' WITH $backupOpts"
if ($LASTEXITCODE -ne 0) { throw "Backup failed (exit $LASTEXITCODE)." }

sqlcmd -S $SqlInstance -E -b -Q "RESTORE VERIFYONLY FROM DISK = N'$file' WITH CHECKSUM"
if ($LASTEXITCODE -ne 0) { throw "Backup verification failed (exit $LASTEXITCODE)." }

# Giữ $Keep bản mới nhất
Get-ChildItem $BackupDir -Filter "$Database-*.bak" | Sort-Object LastWriteTime -Descending | Select-Object -Skip $Keep | Remove-Item -Force

if ($RcloneRemote) {
    Write-Host "Copying to off-site remote $RcloneRemote"
    rclone copy $file $RcloneRemote --checksum
    if ($LASTEXITCODE -ne 0) { throw "Off-site copy failed (exit $LASTEXITCODE)." }
}

Write-Host 'Backup completed.'
