# FishSyncClient NuGet 게시

FishSyncClient 라이브러리는 NuGet.org Trusted Publishing으로 게시한다. GitHub Actions가 OIDC 토큰을 임시 NuGet 게시 키로 교환하므로 저장소에 장기 API 키를 설정할 필요가 없다.

## NuGet 정책 등록

[Trusted Publishing](https://www.nuget.org/account/trustedpublishing)에서 패키지 소유자 `ksi123456ab`로 로그인하고 다음 정책을 등록한다.

| 항목 | 값 |
| --- | --- |
| Repository Owner | `AlphaBs` |
| Repository | `FishSyncClient` |
| Workflow File | `publish-nuget.yml` |
| Environment | 비워 둠 |
| Scope | 기존 패키지의 새 버전 게시 |
| Package pattern | `FishSyncClient` |

## 게시

GitHub Actions의 **Publish FishSyncClient to NuGet** 워크플로를 `main`에서 수동 실행한다. `tag` 입력에는 원격에 있는 릴리스 태그(예: `v1.0.1`)를 지정한다. 워크플로는 그 태그가 `main`의 커밋을 가리키고 태그 이름이 프로젝트의 패키지 버전과 일치할 때, 태그의 소스로 라이브러리를 빌드하고 게시한다.

완료 후 [NuGet 패키지 페이지](https://www.nuget.org/packages/FishSyncClient)에서 새 버전이 표시되는지 확인한다.
