# 플랫폼 및 설치

[0.0.6+14](https://github.com/OKNEESUH/Zeta/releases/tag/v0.0.6%2B14) 다음 버전부터는 Windows x64 설치 파일만 제공합니다. 파일 이름에 `windows-x64-setup`이 포함된 `.exe`를 다운로드하세요. 이전 버전에서는 처음 한 번 수동으로 업데이트해야 합니다.

실행 전에 릴리스 노트의 SHA-256 값과 비교하세요. 0.0.6+14에서는 이름이 같은 `.sha256` 파일을 사용하세요. 파일 이름에 `unsigned`가 있으면 서명되지 않은 설치 파일입니다.

```powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
```

기본 데이터 폴더는 `%LOCALAPPDATA%\Zeta`입니다. 포터블 버전에서 전환하기 전에 `data` 폴더를 백업하세요.

[코드 서명 정책](../../../CODE_SIGNING.md)
