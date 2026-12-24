# CLI 로컬 릴리스

CLI를 대상 OS에서 .NET 10 SDK, Python 3 및 해당 OS의 NativeAOT 도구 체인으로 빌드합니다. Windows와 Linux는 기존 x64·ARM64 빌드를 사용합니다. macOS는 Apple Silicon만 지원하며, 릴리스 ZIP은 로컬에서 빌드하고 공증합니다.

## Apple Silicon 배포

Xcode Command Line Tools와 키체인에 등록한 Developer ID Application 인증서가 필요합니다. 유효한 인증서가 하나면 자동 선택됩니다. 여러 개면 인증서의 전체 이름 또는 SHA-1을 `APPLE_SIGNING_IDENTITY`로 지정합니다.

최초 한 번 `notarytool` 키체인 프로필을 설정합니다. 기본 프로필은 `snowfrost-notary`이며 다른 이름은 `APPLE_NOTARY_PROFILE`로 지정합니다.

```sh
xcrun notarytool store-credentials snowfrost-notary
python3 scripts/release-cli.py --rid osx-arm64
# Go Task을 사용하는 경우: task cli -- --rid osx-arm64
```

패키징 스크립트는 실행 파일에 Hardened Runtime과 보안 타임스탬프를 적용하고 배포 ZIP을 Apple에 제출합니다. 승인된 ZIP만 최종 릴리스 경로에 저장합니다. 단독 실행 파일과 ZIP은 티켓을 첨부할 수 없어 Gatekeeper가 Apple 서버에서 공증을 조회합니다. [Apple 공증 워크플로](https://developer.apple.com/documentation/security/customizing-the-notarization-workflow)를 참고하세요.

인증서 없이 로컬에서 실행을 검증하려면 `python3 scripts/release-cli.py --rid osx-arm64 --no-sign`을 사용합니다. 이 경우 파일명이 `-unsigned.zip`으로 끝납니다.

## 검증

최종 ZIP을 풀고 실행 파일의 `--version`을 확인합니다. Windows에서는 실행 파일 이름이 `cli.exe`입니다. macOS에서는 ZIP을 푼 폴더에서 다음 명령으로 ARM64 아키텍처와 서명도 확인합니다.

```sh
./cli --version
lipo -archs ./cli
codesign --verify --strict ./cli
```

macOS 패키지에서 `lipo`의 출력은 `arm64`여야 합니다. 공증된 릴리스는 다운로드한 ZIP에서 실행하여 Gatekeeper 동작을 확인합니다. 서명 없이 빌드한 경우 아래 명령에서 스테이징 폴더를 `osx-arm64-unsigned`로 바꿉니다. 저장소 루트에서는 아래 명령으로 파일 목록 조회·다운로드·업로드를 로컬 테스트 서버에서 검사할 수 있습니다.

```sh
python3 scripts/smoke-cli.py artifacts/staging/cli/osx-arm64/cli
```
