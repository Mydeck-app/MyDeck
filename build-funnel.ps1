# build-funnel.ps1 - 밖에서 쓰기 도우미(mydeck-funnel.exe)를 Go로 빌드해서 지정한 폴더에 넣음
# 사용: .\build-funnel.ps1 <폴더> [-Required]   (Go: 이 폴더의 .go\bin\go.exe 또는 PATH의 go)
param([Parameter(Mandatory = $true)][string]$Out, [switch]$Required)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$go = Join-Path $root '.go\bin\go.exe'
if (-not (Test-Path $go)) { $go = (Get-Command go -ErrorAction SilentlyContinue).Source }
if (-not $go) {
    if ($Required) { throw 'Go 없음: 밖에서 쓰기 도우미를 빌드할 수 없음' }
    Write-Warning 'Go 없음: 밖에서 쓰기 도우미 빌드 건너뜀'
    return
}
$env:GOTOOLCHAIN = 'local'
Push-Location (Join-Path $root 'src\Funnel')
try {
    & $go build -trimpath -ldflags '-s -w' -o (Join-Path $Out 'mydeck-funnel.exe') .
    if ($LASTEXITCODE -ne 0) { throw '도우미 빌드 실패' }
} finally { Pop-Location }
