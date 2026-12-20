# build-portable.ps1 - 다른 PC용: .NET을 프로그램 안에 넣어서 설치 없이 바로 켜지게 (약 150MB)
# 결과: dist\MyDeck\ (폴더째 복사) 와 dist\MyDeck-portable.zip
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'dist\MyDeck'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish (Join-Path $root 'src\MyDeck\MyDeck.csproj') -c Release -r win-x64 --self-contained true -o $out --nologo -v quiet -p:SatelliteResourceLanguages=ko
if ($LASTEXITCODE -ne 0) { throw '빌드 실패' }
# 관리자 권한 도우미 (한 파일). '켜기' 때 Program Files로 복사돼 거기서만 관리자로 돎
dotnet publish (Join-Path $root 'src\MyDeckHelper\MyDeckHelper.csproj') -c Release -o (Join-Path $out 'helper') --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw '도우미 빌드 실패' }
& (Join-Path $root 'build-funnel.ps1') $out -Required
Get-ChildItem $out -Filter *.xml | Remove-Item
Get-ChildItem $out -Filter *.pdb | Remove-Item
# 사이트 볼륨 크롬 확장도 같이 넣음 (크롬에서 '압축해제된 확장 프로그램을 로드'로 이 폴더를 고름)
Copy-Item (Join-Path $root 'site-volume') (Join-Path $out 'site-volume') -Recurse
$zip = Join-Path $root 'dist\MyDeck-portable.zip'
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$out\*" -DestinationPath $zip
$mb = [math]::Round((Get-ChildItem $out -Recurse | Measure-Object Length -Sum).Sum / 1MB)
Write-Host "완료: $out ($mb MB)" -ForegroundColor Green
Write-Host "      $zip"
Write-Host '다른 PC에서는 압축을 풀고 MyDeck.exe 를 실행하면 돼요. 버튼은 그 PC에 맞게 새로 만들어져요.'
