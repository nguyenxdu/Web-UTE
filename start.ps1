# =====================================================================
# PLATFORM-SHOCK AI – khởi động toàn bộ hệ thống và mở trình duyệt.
#   Cách 1 (khuyên dùng): Docker Desktop đang chạy → docker compose (PostgreSQL + API + frontend)
#   Cách 2: không có Docker → chạy bằng .NET SDK 10, cần PostgreSQL ở localhost:5432
#           (user postgres / mật khẩu postgres, hoặc đặt biến PSAI_DB = chuỗi kết nối).
# =====================================================================
Set-Location $PSScriptRoot

function Wait-Healthy($url) {
    for ($i = 0; $i -lt 120; $i++) {
        try { if ((Invoke-WebRequest "$url/health" -UseBasicParsing -TimeoutSec 2).Content -eq 'Healthy') { return $true } } catch { }
        Start-Sleep -Seconds 2
    }
    return $false
}

$docker = Get-Command docker -ErrorAction SilentlyContinue
if (-not $docker -and (Test-Path "$env:ProgramFiles\Docker\Docker\resources\bin\docker.exe")) {
    $docker = "$env:ProgramFiles\Docker\Docker\resources\bin\docker.exe"
}
$dockerOk = $false
if ($docker) { try { & $docker info 2>&1 | Out-Null; $dockerOk = ($LASTEXITCODE -eq 0) } catch { $dockerOk = $false } }

if ($dockerOk) {
    Write-Host "==> Docker sẵn sàng: build & chạy PostgreSQL + API..." -ForegroundColor Cyan
    & $docker compose up -d --build
    if ($LASTEXITCODE -ne 0) { Write-Host "docker compose thất bại" -ForegroundColor Red; exit 1 }
    $url = "http://localhost:$(if ($env:PORT) { $env:PORT } else { 8080 })"
} else {
    Write-Host "==> Không dùng được Docker (chưa cài hoặc Docker Desktop chưa chạy). Chạy trực tiếp bằng .NET..." -ForegroundColor Yellow
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { Write-Host "Cần cài .NET SDK 10: https://dotnet.microsoft.com/download" -ForegroundColor Red; exit 1 }
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = 'http://localhost:8080'
    if ($env:PSAI_DB) { $env:ConnectionStrings__Default = $env:PSAI_DB }
    $url = 'http://localhost:8080'
    Start-Process dotnet -ArgumentList 'run', '--project', 'Backend/src/PlatformShock.Api', '--no-launch-profile' -WorkingDirectory $PSScriptRoot
}

Write-Host "==> Đang chờ hệ thống khởi động tại $url ..." -ForegroundColor Cyan
if (Wait-Healthy $url) {
    Write-Host "==> Sẵn sàng! Mở $url  (demo: demo@platformshock.ai / demo123)" -ForegroundColor Green
    Start-Process $url
} else {
    Write-Host "Hệ thống chưa phản hồi. Docker: 'docker compose logs api'. .NET: xem cửa sổ dotnet (kiểm tra PostgreSQL đang chạy)." -ForegroundColor Red
    exit 1
}
