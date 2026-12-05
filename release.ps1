# release.ps1 - 새 버전 내기: 버전 번호를 올려서 깃허브에 올리면, 깃허브가 zip을 빌드해 릴리스로 게시함
# 사용: .\release.ps1 1.0.1
#  1) src\MyDeck\MyDeck.csproj 의 <Version> 을 1.0.1 로
#  2) 바뀐 소스를 커밋해서 깃허브에 올림 (git push)
#  3) 깃허브 Actions 가 포터블 zip 을 빌드해 릴리스 v1.0.1 로 게시 (몇 분)
# 프로그램은 켜질 때와 6시간마다 최신 릴리스를 확인해서, 새 버전이면 알림 → 누르면 설치·다시 켜짐. data 폴더는 그대로.
param([Parameter(Mandatory = $true)][string]$Version, [string]$Notes = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "버전은 1.2.3 형식: $Version" }

$repo = (Get-Content (Join-Path $root 'update.txt') -Raw).Trim()
$proj = Join-Path $root 'src\MyDeck\MyDeck.csproj'
$xml = [IO.File]::ReadAllText($proj)
$old = [regex]::Match($xml, '<Version>([^<]*)</Version>').Groups[1].Value
if ([version]$Version -le [version]$old) { throw "새 버전($Version)이 지금 버전($old)보다 커야 함" }
[IO.File]::WriteAllText($proj, ($xml -replace '<Version>[^<]*</Version>', "<Version>$Version</Version>"), (New-Object Text.UTF8Encoding($false)))
Write-Host "버전: $old → $Version"

Push-Location $root
try {
    git add -A
    git commit -q -m $(if ($Notes) { "v$Version - $Notes" } else { "v$Version" })
    git push -q origin main
    if ($LASTEXITCODE -ne 0) { throw '올리기 실패' }
} finally { Pop-Location }
Write-Host "올림. 몇 분 뒤 릴리스: https://github.com/$repo/releases" -ForegroundColor Green
Write-Host "빌드 진행: https://github.com/$repo/actions"
