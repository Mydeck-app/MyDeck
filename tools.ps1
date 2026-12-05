# tools.ps1 - My Deck 기본 버튼용 PC 도구. tools.cmd <이름> 으로 부름.
# 마지막 줄 출력이 버튼 알림으로 뜸. 실패하면 종료 코드 1.
param([string]$What = '')
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

function Send-SettingChange([string]$area) {
    if (-not ('MyDeckTools.Win' -as [type])) {
        Add-Type -Namespace MyDeckTools -Name Win -MemberDefinition @'
[DllImport("user32.dll", CharSet = CharSet.Unicode)]
public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
'@
    }
    $r = [UIntPtr]::Zero
    [void][MyDeckTools.Win]::SendMessageTimeout([IntPtr]0xffff, 0x1A, [UIntPtr]::Zero, $area, 2, 1000, [ref]$r)
}

# WinRT 비동기 결과 기다리기 (Windows PowerShell 5.1)
function Wait-Op($op, [Type]$type) {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime
    $m = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
        $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
    $t = $m.MakeGenericMethod($type).Invoke($null, @($op))
    [void]$t.Wait(-1)
    $t.Result
}

function Format-Size([double]$b) {
    if ($b -ge 1GB) { '{0:0.0}GB' -f ($b / 1GB) } elseif ($b -ge 1MB) { '{0:0}MB' -f ($b / 1MB) } else { '{0:0}KB' -f ($b / 1KB) }
}

try {
    switch ($What) {
        'dark' {
            $k = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
            $light = (Get-ItemProperty $k -Name AppsUseLightTheme -ErrorAction SilentlyContinue).AppsUseLightTheme
            $v = if ($light -eq 0) { 1 } else { 0 }
            Set-ItemProperty $k -Name AppsUseLightTheme -Value $v -Type DWord
            Set-ItemProperty $k -Name SystemUsesLightTheme -Value $v -Type DWord
            Send-SettingChange 'ImmersiveColorSet'
            if ($v -eq 0) { '다크 모드' } else { '라이트 모드' }
        }
        'bt' {
            [void][Windows.Devices.Radios.Radio, Windows.System.Devices, ContentType = WindowsRuntime]
            [void](Wait-Op ([Windows.Devices.Radios.Radio]::RequestAccessAsync()) ([Windows.Devices.Radios.RadioAccessStatus]))
            $radios = Wait-Op ([Windows.Devices.Radios.Radio]::GetRadiosAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]])
            $bt = $radios | Where-Object { $_.Kind -eq 'Bluetooth' } | Select-Object -First 1
            if (-not $bt) { throw '블루투스 없음' }
            $on = "$($bt.State)" -ne 'On'
            [void](Wait-Op ($bt.SetStateAsync($(if ($on) { 'On' } else { 'Off' }))) ([Windows.Devices.Radios.RadioAccessStatus]))
            if ($on) { '블루투스 켜짐' } else { '블루투스 꺼짐' }
        }
        'power' {
            # 전원 관리 옵션을 차례로 바꿈
            $plans = @(powercfg /list | ForEach-Object {
                if ($_ -match '([0-9a-f]{8}-[0-9a-f-]{27})\s+\((.+?)\)\s*(\*)?') { [pscustomobject]@{ Id = $Matches[1]; Name = $Matches[2]; On = [bool]$Matches[3] } } })
            if ($plans.Count -lt 2) { throw '바꿀 전원 모드 없음' }
            $i = [array]::IndexOf(@($plans | ForEach-Object { $_.On }), $true)
            $next = $plans[($i + 1) % $plans.Count]
            powercfg /setactive $next.Id
            if ($LASTEXITCODE) { throw '전원 모드 변경 실패' }
            $next.Name
        }
        'ip' {
            $c = Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway -and $_.NetAdapter.Status -eq 'Up' } | Select-Object -First 1
            if (-not $c) { throw '네트워크 연결 없음' }
            $ip = @($c.IPv4Address)[0].IPAddress
            Set-Clipboard -Value $ip
            "$ip 복사됨"
        }
        'dns' {
            ipconfig /flushdns | Out-Null
            if ($LASTEXITCODE) { throw 'DNS 비우기 실패' }
            'DNS 비움'
        }
        'explorer' {
            Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
            Start-Sleep -Milliseconds 1500
            if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
            '탐색기 다시 시작됨'
        }
        'temp' {
            # 하루 넘은 임시 파일만 (쓰는 중인 파일은 건너뜀)
            $cut = (Get-Date).AddDays(-1); $freed = 0
            Get-ChildItem $env:TEMP -Recurse -Force -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -lt $cut } | ForEach-Object {
                $n = $_.Length
                try { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction Stop; $freed += $n } catch { }
            }
            Get-ChildItem $env:TEMP -Recurse -Force -Directory -ErrorAction SilentlyContinue | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
                if (-not (Get-ChildItem -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue)) { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue } }
            "임시 파일 $(Format-Size $freed) 정리"
        }
        'bin' {
            Clear-RecycleBin -Force -ErrorAction SilentlyContinue
            '휴지통 비움'
        }
        'sleep' {
            Add-Type -AssemblyName System.Windows.Forms
            [void][System.Windows.Forms.Application]::SetSuspendState('Suspend', $false, $false)
            '절전'
        }
        default { throw "모르는 도구: $What" }
    }
} catch {
    [Console]::Error.WriteLine("$($_.Exception.Message)")
    exit 1
}
