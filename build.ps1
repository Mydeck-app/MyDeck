# build.ps1 - MyDeck 빌드해서 app 폴더에 넣고 다시 켜기 (.NET 내장: 깃허브 릴리스·자동 업데이트와 같은 모양이라 섞여도 안 깨짐)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'app'
$running = Get-Process MyDeck -ErrorAction SilentlyContinue
if ($running) { $running | Stop-Process -Force; Start-Sleep -Milliseconds 500 }
Get-Process mydeck-funnel -ErrorAction SilentlyContinue | Stop-Process -Force
dotnet publish (Join-Path $root 'src\MyDeck\MyDeck.csproj') -c Release -r win-x64 --self-contained true -o $out --nologo -v quiet -p:SatelliteResourceLanguages=ko
if ($LASTEXITCODE -ne 0) { throw '빌드 실패' }
dotnet publish (Join-Path $root 'src\MyDeckHelper\MyDeckHelper.csproj') -c Release -o (Join-Path $out 'helper') --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw '도우미 빌드 실패' }
& (Join-Path $root 'build-funnel.ps1') $out
Write-Host "빌드 완료: $out\MyDeck.exe" -ForegroundColor Green
if ($running) { Start-Process (Join-Path $out 'MyDeck.exe') }
