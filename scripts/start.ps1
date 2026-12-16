$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot/.."
if (!(Test-Path .env) -or !(Select-String -Path .env -Pattern '^LAB_PASSWORD=' -Quiet)) {
    Add-Content .env ([Environment]::NewLine + "LAB_PASSWORD=" + [guid]::NewGuid().ToString('N')) -Encoding ascii
}
docker compose build webui nginx pgadmin
if ($LASTEXITCODE) { throw "Build failed" }
docker compose --profile full up -d --wait --wait-timeout 480
if ($LASTEXITCODE) { throw "Startup failed" }

Get-Content load-tests/seed.sql | docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -U postgres -d tripsplit_db
if ($LASTEXITCODE) { throw "Seed failed" }
