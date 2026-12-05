# setup-phone.ps1 - 폰/아이패드에서 접속할 수 있게 한 번만 설정 (관리자 권한 필요)
#  1) 이 사용자가 포트를 네트워크에 열 수 있게 등록 (urlacl)
#  2) 방화벽: 같은 공유기(개인 네트워크, 같은 서브넷)에서만 허용
#  3) 내 스트림덱 다시 시작
param(
  [int]$Port = 8787,
  [string]$Sid = '',
  [string]$Exe = ''
)
$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
  if (-not $Sid) { $Sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value }
  if (-not $Exe) { $Exe = Join-Path $PSScriptRoot 'MyDeck.exe' }
  Start-Process powershell -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Port $Port -Sid $Sid -Exe `"$Exe`""
  return
}
if (-not $Sid) { throw 'Sid 필요 (일반 창에서 실행)' }

try {
  $url = "http://+:$Port/"
  netsh http delete urlacl url=$url 2>&1 | Out-Null
  $r = netsh http add urlacl url=$url "sddl=D:(A;;GX;;;$Sid)" 2>&1
  if ($LASTEXITCODE -ne 0) { throw "urlacl 등록 실패: $r" }
  Write-Host "포트 $Port 사용 등록 완료" -ForegroundColor Green

  Get-NetFirewallRule -DisplayName 'MyDeck*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
  New-NetFirewallRule -DisplayName "MyDeck TCP $Port" -Direction Inbound -Protocol TCP -LocalPort $Port `
    -Action Allow -Profile Private -RemoteAddress LocalSubnet | Out-Null
  Write-Host "방화벽 규칙 추가 (개인 네트워크, 같은 서브넷만)" -ForegroundColor Green
  # 밖에서 쓰기: Tailscale 주소(100.64.0.0/10)에서 오는 접속만 허용 (내 Tailscale 계정에 로그인한 기기만 이 주소를 가짐)
  New-NetFirewallRule -DisplayName "MyDeck TCP $Port Tailscale" -Direction Inbound -Protocol TCP -LocalPort $Port `
    -Action Allow -Profile Any -RemoteAddress 100.64.0.0/10 | Out-Null
  Write-Host "방화벽 규칙 추가 (Tailscale 기기만)" -ForegroundColor Green

  foreach ($p in Get-NetConnectionProfile | Where-Object { $_.IPv4Connectivity -ne 'Disconnected' }) {
    if ($p.NetworkCategory -eq 'Public') {
      Write-Host ''
      Write-Host "'$($p.Name)' 네트워크: 공용 (폰 접속 차단됨)" -ForegroundColor Yellow
      Write-Host "개인 네트워크로 변경:  Set-NetConnectionProfile -InterfaceIndex $($p.InterfaceIndex) -NetworkCategory Private"
    }
  }

  if ($Exe -and (Test-Path $Exe)) {
    Get-Process MyDeck -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 800
    Start-Process explorer.exe -ArgumentList "`"$Exe`""   # 관리자 권한이 아닌 보통 권한으로 다시 켬
    Write-Host 'My Deck 다시 시작됨' -ForegroundColor Green
  }
  Write-Host ''
  Write-Host '완료 · 주소와 PIN: My Deck 설정 → 연결'
}
catch { Write-Host $_ -ForegroundColor Red }
Read-Host 'Enter: 닫기'
