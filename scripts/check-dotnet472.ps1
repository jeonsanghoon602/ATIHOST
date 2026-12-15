<#
.SYNOPSIS
    배포 대상 PC에 .NET Framework 4.7.2 이상이 설치되어 있는지 검사한다 (HOST-011).

.DESCRIPTION
    레지스트리 HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full 의 Release 값을
    읽어 4.7.2 기준값(461808) 이상인지 확인한다. 설치 전 또는 실행 전에 깨끗한 시험 PC에서
    실행하여 런타임 설치 여부를 확인하는 용도이다.

    이 스크립트는 Windows PowerShell 5.1에서 한글이 올바로 표시되도록 UTF-8(BOM) 인코딩으로
    저장한다.

    종료 코드:
        0  - 4.7.2 이상이 설치됨
        1  - 설치되지 않았거나 버전이 낮음
#>

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$required = 461808  # .NET Framework 4.7.2
$key = 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full'

$release = $null
if (Test-Path $key) {
    $release = (Get-ItemProperty -Path $key -Name Release -ErrorAction SilentlyContinue).Release
}

$arch = if ([Environment]::Is64BitOperatingSystem) { 'x64' } else { 'x86' }
Write-Host "운영체제 아키텍처: $arch"

if ($null -eq $release) {
    Write-Host "결과: .NET Framework 4.5 이상이 감지되지 않았습니다." -ForegroundColor Red
    Write-Host "조치: .NET Framework 4.7.2 이상을 설치한 뒤 다시 실행하십시오."
    exit 1
}

Write-Host "감지된 .NET Framework Release 값: $release"

if ($release -ge $required) {
    Write-Host "결과: .NET Framework 4.7.2 이상이 설치되어 있습니다. (OK)" -ForegroundColor Green
    exit 0
}
else {
    Write-Host "결과: 설치된 .NET Framework 버전이 4.7.2보다 낮습니다." -ForegroundColor Red
    Write-Host "조치: .NET Framework 4.7.2 이상을 설치한 뒤 다시 실행하십시오."
    exit 1
}
