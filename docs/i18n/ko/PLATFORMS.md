# 플랫폼 및 설치

[홈으로 돌아가기](../../../README.md) · [최신 릴리스](https://github.com/OKNEESUH/Zeta/releases/latest)

## Windows x64 설치 파일

Cangshu Station v0.0.7은 Windows x64 설치 파일로 제공됩니다. 파일 이름에 `windows-x64-setup`이 포함된 `.exe`를 다운로드하고 실행 전에 SHA-256을 확인하세요. 앱과 설치 화면에는 Cangshu Station 이름이 표시됩니다. 업그레이드와 로컬 데이터 호환성을 위해 설치 경로와 데이터 폴더는 기존 `Zeta` 이름을 유지합니다.

v0.0.7+19부터는 앱 안에서 업데이트할 수 있습니다. 업데이트 호환성을 위해 설치 파일 이름은 `Zeta-` 접두사를 유지합니다. 이전 버전에서 설치 파일을 찾지 못하면 직접 다운로드하세요. 0.0.6+14의 ARM64 및 포터블 패키지는 계속 공개됩니다. 그 이후 버전은 Windows x64 설치 파일만 제공합니다.

## 체크섬 및 서명

다운로드 폴더에서 PowerShell을 열고 아래 SHA-256을 릴리스 노트와 비교하세요.

~~~powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
~~~

체크섬은 파일 손상이나 교체를 확인할 수 있지만 게시자를 증명하지는 않습니다. 파일 이름에 `unsigned`가 있으면 서명되지 않은 설치 파일입니다. 출처가 불분명하거나 체크섬이 일치하지 않으면 실행하지 마세요.

[코드 서명 정책](../../../CODE_SIGNING.md)
