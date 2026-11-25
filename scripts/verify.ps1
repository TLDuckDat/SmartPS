<#
.SYNOPSIS
    Kiểm tra toàn bộ dự án trên máy (thay cho CI – dự án không dùng git remote).
.DESCRIPTION
    Build + test .NET (kể cả cổng web), kiểm tra lỗ hổng package, rồi lint/test/build Angular.
    Dừng ngay ở bước đầu tiên bị lỗi. Chạy từ thư mục gốc repo:  powershell -File scripts/verify.ps1
.PARAMETER SkipIntegration
    Bỏ qua test tích hợp cần SQL Server LocalDB (chạy nhanh khi chỉ sửa giao diện).
#>
param(
    [switch]$SkipIntegration
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Invoke-Step([string]$Name, [scriptblock]$Command) {
    Write-Host "`n==> $Name" -ForegroundColor Cyan
    & $Command
    if ($LASTEXITCODE -ne 0) {
        throw "Bước '$Name' thất bại (exit code $LASTEXITCODE)."
    }
}

Invoke-Step 'dotnet build' { dotnet build SmartPS.slnx -nologo -v q }

$filter = if ($SkipIntegration) { '--filter', 'Category!=Integration' } else { @() }
Invoke-Step 'dotnet test' { dotnet test SmartPS.slnx --no-build -nologo @filter }

Invoke-Step 'NuGet: package có lỗ hổng' {
    $report = dotnet list SmartPS.slnx package --vulnerable --include-transitive 2>&1 | Out-String
    Write-Host $report
    if ($report -match '(?im)^\s*>.*\b(High|Critical)\b') {
        Write-Host 'Có package lỗ hổng mức High/Critical.' -ForegroundColor Red
        $global:LASTEXITCODE = 1
    }
    else {
        $global:LASTEXITCODE = 0
    }
}

Push-Location smartps-web
try {
    Invoke-Step 'npm ci' { npm ci --no-audit }
    Invoke-Step 'npm audit (runtime)' { npm audit --omit=dev --audit-level=high }
    Invoke-Step 'Angular lint' { npx ng lint }
    Invoke-Step 'Angular unit test' { npx ng test --watch=false }
    Invoke-Step 'Angular build' { npx ng build }
}
finally {
    Pop-Location
}

Write-Host "`nTất cả kiểm tra đều đạt." -ForegroundColor Green
