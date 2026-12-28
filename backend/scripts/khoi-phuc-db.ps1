# Đưa database local về đúng lúc sao lưu. Mọi thay đổi sau lúc đó sẽ mất. Hãy tắt API và Worker trước.
#   .\scripts\khoi-phuc-db.ps1            (chọn trong danh sách)
#   .\scripts\khoi-phuc-db.ps1 -File <đường dẫn file .dump>
param([string]$File, [string]$ConnectionString, [string]$ThuMuc = "$HOME\TutorManagement-SaoLuu", [switch]$DongY)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\db-local.ps1"
$db = Get-LocalDatabase $ConnectionString
if (-not $File) {
    $files = @(Get-ChildItem $ThuMuc -Filter *.dump -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
    if ($files.Count -eq 0) { throw "Chưa có bản sao lưu nào trong $ThuMuc." }
    for ($i = 0; $i -lt $files.Count; $i++) { Write-Host ("{0}. {1}" -f ($i + 1), $files[$i].Name) }
    $n = 0
    if (-not [int]::TryParse((Read-Host 'Chọn số'), [ref]$n) -or $n -lt 1 -or $n -gt $files.Count) { throw 'Số không đúng, chưa thay đổi gì.' }
    $File = $files[$n - 1].FullName
}
if (-not (Test-Path $File)) { throw "Không thấy file $File." }
if (-not $DongY -and (Read-Host "Database '$($db.Database)' sẽ về đúng bản $(Split-Path $File -Leaf), dữ liệu sau đó mất. Gõ DONG Y để tiếp tục") -cne 'DONG Y') {
    Write-Host 'Đã dừng, chưa thay đổi gì.'; return
}
$temp = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $temp | Out-Null
try {
    # The extension belongs to the superuser and is already there, so it is left out.
    $list = Invoke-Pg $db 'pg_restore.exe' @('-l', $File) -NoConnection | Where-Object { $_ -notmatch ' EXTENSION ' }
    [IO.File]::WriteAllLines("$temp\list.txt", [string[]]$list)
    Invoke-Pg $db 'pg_restore.exe' @('--no-owner', '--no-privileges', '-L', "$temp\list.txt", '-f', "$temp\data.sql", $File) -NoConnection
    [IO.File]::WriteAllText("$temp\drop.sql", "set lock_timeout='10s'; set client_min_messages=warning; drop schema if exists iam, organization, academics, finance, ops cascade;")
    # One transaction: a failure leaves the database as it was.
    Invoke-Pg $db 'psql.exe' @('-X', '-q', '-v', 'ON_ERROR_STOP=1', '--single-transaction', '-d', $db.Database, '-f', "$temp\drop.sql", '-f', "$temp\data.sql") | Out-Null
}
finally { Remove-Item -Recurse -Force $temp }
Write-Host "Đã khôi phục '$($db.Database)'. Chạy DbMigrator một lần, rồi bật lại API và Worker." -ForegroundColor Green
