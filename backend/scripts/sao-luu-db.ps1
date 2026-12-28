# Sao lưu database local ra một file, dùng khi test. Không thay cho sao lưu trên máy chủ (WAL-G).
#   .\scripts\sao-luu-db.ps1 -Ten truoc-ngay-1
param([string]$Ten = 'ban-sao', [string]$ConnectionString, [string]$ThuMuc = "$HOME\TutorManagement-SaoLuu")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\db-local.ps1"
$db = Get-LocalDatabase $ConnectionString
New-Item -ItemType Directory -Force $ThuMuc | Out-Null
$file = Join-Path $ThuMuc ("{0:yyyyMMdd-HHmmss}-{1}.dump" -f (Get-Date), ($Ten -replace '[^A-Za-z0-9]+', '-'))
Invoke-Pg $db 'pg_dump.exe' @('-Fc', '-d', $db.Database, '-f', $file)
Write-Host "Đã sao lưu '$($db.Database)' vào: $file" -ForegroundColor Green
