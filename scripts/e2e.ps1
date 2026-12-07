$ErrorActionPreference = 'Stop'
$project = 'workhub-e2e'
$root = Split-Path -Parent $PSScriptRoot
$previousWebPort = $env:WEB_PORT
$previousPostgresPort = $env:POSTGRES_PORT
$previousE2eBaseUrl = $env:E2E_BASE_URL
$env:WEB_PORT = '18080'
$env:POSTGRES_PORT = '55432'
$env:E2E_BASE_URL = 'https://localhost:18080'
Push-Location $root
try {
    docker compose -p $project up --build -d
    if ($LASTEXITCODE -ne 0) { throw 'Docker Compose failed to start the isolated E2E stack.' }

    $deadline = [DateTime]::UtcNow.AddMinutes(2)
    $ready = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        try {
            $response = Invoke-WebRequest -Uri 'https://localhost:18080/health/ready' -SkipCertificateCheck -TimeoutSec 3
            if ($response.StatusCode -eq 200) { $ready = $true; break }
        } catch { Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw 'The E2E API did not become ready within two minutes.' }

    Push-Location (Join-Path $root 'frontend')
    try {
        pnpm --filter @workhub/web exec playwright install chromium
        if ($LASTEXITCODE -ne 0) { throw 'Playwright Chromium installation failed.' }
        pnpm --filter @workhub/web test:e2e
        if ($LASTEXITCODE -ne 0) { throw 'Playwright E2E tests failed.' }
    } finally { Pop-Location }
} catch {
    docker compose -p $project logs api migrate
    throw
} finally {
    docker compose -p $project down --volumes --remove-orphans
    Pop-Location
    if ($null -eq $previousWebPort) { Remove-Item Env:WEB_PORT -ErrorAction SilentlyContinue } else { $env:WEB_PORT = $previousWebPort }
    if ($null -eq $previousPostgresPort) { Remove-Item Env:POSTGRES_PORT -ErrorAction SilentlyContinue } else { $env:POSTGRES_PORT = $previousPostgresPort }
    if ($null -eq $previousE2eBaseUrl) { Remove-Item Env:E2E_BASE_URL -ErrorAction SilentlyContinue } else { $env:E2E_BASE_URL = $previousE2eBaseUrl }
}
