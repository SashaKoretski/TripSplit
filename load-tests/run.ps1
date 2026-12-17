param([ValidateSet('before','after')]$Phase='before')
Set-Location "$PSScriptRoot/.."
Get-Content load-tests/seed.sql | docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -U postgres -d tripsplit_db
if ($LASTEXITCODE) {throw 'Seed failed'}
Start-Sleep 3
foreach ($i in 1..3) {
    docker compose run --rm --no-deps k6 run -q --summary-export=/scripts/$Phase-$i.json --out json=/scripts/$Phase-$i.gz /scripts/test.js
    if ($LASTEXITCODE) {throw 'k6 failed'}
}
