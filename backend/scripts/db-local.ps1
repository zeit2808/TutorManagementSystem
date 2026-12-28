# Dùng chung cho sao-luu-db.ps1 và khoi-phuc-db.ps1: đọc kết nối từ User Secrets của API, chỉ cho phép database trên máy này.
function Get-LocalDatabase([string]$ConnectionString) {
    if (-not $ConnectionString) {
        $secrets = "$env:APPDATA\Microsoft\UserSecrets\TutorManagement.Api-LocalDevelopment\secrets.json"
        if (-not (Test-Path $secrets)) { throw "Không thấy User Secrets của API: $secrets" }
        $ConnectionString = (Get-Content $secrets -Raw -Encoding UTF8 | ConvertFrom-Json).'ConnectionStrings:MainDatabase'
    }
    $parts = New-Object System.Data.Common.DbConnectionStringBuilder
    $parts.set_ConnectionString($ConnectionString)
    $read = { param($names, $default) foreach ($name in $names) { if ($parts.ContainsKey($name)) { return [string]$parts[$name] } }; $default }
    $result = [pscustomobject]@{
        Host = & $read @('Host', 'Server') 'localhost'; Port = & $read @('Port') '5432'; Database = & $read @('Database') ''
        User = & $read @('Username', 'User ID', 'User') ''; Password = & $read @('Password') ''
    }
    if ($result.Host -notin @('localhost', '127.0.0.1', '::1')) { throw "Script này chỉ dùng cho database trên máy này, không dùng cho '$($result.Host)'." }
    $result
}

function Invoke-Pg($Db, [string]$Tool, [string[]]$Arguments, [switch]$NoConnection) {
    $exe = Get-ChildItem "$env:ProgramFiles\PostgreSQL\*\bin\$Tool" -ErrorAction SilentlyContinue |
        Sort-Object { [int]($_.Directory.Parent.Name -replace '\D', '') } -Descending | Select-Object -First 1
    if (-not $exe) { throw "Không thấy $Tool trong thư mục cài PostgreSQL." }
    if (-not $NoConnection) { $Arguments = @('-h', $Db.Host, '-p', $Db.Port, '-U', $Db.User, '-w') + $Arguments }
    $old = $env:PGPASSWORD, $env:PGCLIENTENCODING
    $env:PGPASSWORD = $Db.Password; $env:PGCLIENTENCODING = 'UTF8'
    try { & $exe.FullName @Arguments; if ($LASTEXITCODE -ne 0) { throw "$Tool báo lỗi (mã $LASTEXITCODE). Xem dòng lỗi ở trên." } }
    finally { $env:PGPASSWORD, $env:PGCLIENTENCODING = $old }
}
