# Sezryn: yığma + testlər bir əmrlə.
#   .\build.ps1            -> testlər + app\ qovluğuna publish
#   .\build.ps1 -NoTests   -> yalnız publish
#   .\build.ps1 -Full      -> həm də real fayllarda yalançı xəta yoxlaması (run-tests.sh-in işi)
param([switch]$NoTests, [switch]$Full)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# İşləyən Sezryn.exe bin\ və app\ fayllarını kilidləyir
$running = Get-Process Sezryn -ErrorAction SilentlyContinue
if ($running) { throw "Sezryn işləyir (PID $($running.Id -join ', ')). Əvvəlcə proqramı bağlayın." }

if (-not $NoTests) {
    dotnet build Tests/Tests.csproj -c Release --nologo -v q
    if ($LASTEXITCODE) { throw 'Test layihəsi yığılmadı' }

    $tests = Get-ChildItem Tests/bin/Release -Recurse -Filter Tests.exe | Select-Object -First 1
    $files = @()
    if ($Full) {
        $stdlib = python -I -c "import sysconfig;print(sysconfig.get_path('stdlib'))"
        $files += Get-ChildItem $stdlib -Filter *.py | Select-Object -First 120 | ForEach-Object FullName
        $node = (Get-Command node -ErrorAction SilentlyContinue).Source
        $npm = if ($node) { Join-Path (Split-Path $node) 'node_modules\npm\lib' } else { '' }
        if ($npm -and (Test-Path $npm)) { $files += Get-ChildItem $npm -Recurse -Filter *.js | Sort-Object FullName | Select-Object -First 120 | ForEach-Object FullName }
    }
    & $tests.FullName @files
    if ($LASTEXITCODE) { throw "Testlər keçmədi (kod $LASTEXITCODE)" }
}

dotnet publish Sezryn.csproj -c Release -o app --nologo -v q
if ($LASTEXITCODE) { throw 'Publish alınmadı' }
Write-Host "Hazırdır: $(Resolve-Path app\Sezryn.exe)" -ForegroundColor Green
