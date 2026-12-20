param([switch]$Updated)

Set-Location $PSScriptRoot

function Stop-WithMessage($message) {
    Write-Host "`n$message`n" -ForegroundColor Red
    exit 1
}

function New-Secret {
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    -join ($bytes | ForEach-Object { $_.ToString('x2') })
}

function Update-App {
    if (-not (Test-Path .git) -or -not (Get-Command git -ErrorAction SilentlyContinue)) {
        Write-Host 'Updating needs Git and a folder made with "git clone". Starting the version you already have.' -ForegroundColor Yellow
        return
    }
    $branch = git branch --show-current
    if ($branch -ne 'main') {
        Write-Host "Not updated, because you are on branch '$branch' instead of main." -ForegroundColor Yellow
        return
    }
    Write-Host 'Getting the latest version...'
    git pull --ff-only origin main
    if ($LASTEXITCODE -ne 0) {
        Write-Host 'Could not get the latest version. The text above says why. Starting the version you already have.' -ForegroundColor Yellow
    }
}

# Starts again after the update, because this script can be part of it.
if (-not $Updated) {
    Update-App
    & $PSCommandPath -Updated
    exit $LASTEXITCODE
}

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    Stop-WithMessage 'Docker Desktop is not installed. Get it from https://www.docker.com/products/docker-desktop and try again.'
}
docker info --format '{{.ServerVersion}}' 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) {
    Stop-WithMessage 'Docker Desktop is not running. Open it, wait until it has started, and try again.'
}

if (-not (Test-Path .env)) {
    Set-Content .env -Encoding ascii -Value "POSTGRES_PASSWORD=$(New-Secret)", "Jwt__SigningKey=$(New-Secret)", 'OpenLibrary__Contact='
}

Write-Host 'Starting the book app. The first time, this takes a few minutes.'
docker compose up --build -d
if ($LASTEXITCODE -ne 0) {
    Stop-WithMessage 'The app could not start. The text above says why.'
}

$deadline = (Get-Date).AddMinutes(2)
do {
    Start-Sleep -Milliseconds 500
    try { $ready = Invoke-RestMethod 'http://localhost:8081/health' -TimeoutSec 5 } catch { $ready = $null }
} until ($ready -or (Get-Date) -gt $deadline)
if (-not $ready) {
    Stop-WithMessage 'The app does not answer. Run "docker compose logs api" to see why.'
}

# Sends nothing. It only asks Windows which address it would use, which skips those of WSL and virtual machines.
$socket = New-Object Net.Sockets.UdpClient
try {
    $socket.Connect('8.8.8.8', 53)
    $address = $socket.Client.LocalEndPoint.Address
} catch {
    $address = $null
} finally {
    $socket.Close()
}

Write-Host "`nThe book app is running.`n" -ForegroundColor Green
if ($address) {
    Write-Host 'Open this link on any device on the same network:'
    Write-Host "`n    http://${address}:8081`n" -ForegroundColor Cyan
} else {
    Write-Host 'This laptop is not on a network, so the link only works here:'
    Write-Host "`n    http://localhost:8081`n" -ForegroundColor Cyan
}
Write-Host 'It keeps running after you close this window, until you stop it in Docker Desktop.'
