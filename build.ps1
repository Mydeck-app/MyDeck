# build.ps1 - MyDeck 빌드해서 app 폴더에 넣고 다시 켜기
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'app'
$running = Get-Process MyDeck -ErrorAction SilentlyContinue
if ($running) { $running | Stop-Process -Force; Start-Sleep -Milliseconds 500 }
dotnet publish (Join-Path $root 'src\MyDeck\MyDeck.csproj') -c Release -o $out --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw '빌드 실패' }
Write-Host "빌드 완료: $out\MyDeck.exe" -ForegroundColor Green
if ($running) { Start-Process (Join-Path $out 'MyDeck.exe') }
