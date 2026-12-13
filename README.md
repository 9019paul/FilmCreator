# FilmCreator 0.3.0

Windows x64용 WPF 동영상 편집기입니다. 2026-12-13 기준 설치 버전의 소스와 테스트, 패키징 도구를 보관합니다. 설치된 FilmCreator.dll의 SHA-256 앞 12자리는 `7DD3501C7B94`입니다.

## 새 PC에서 복원

1. Windows x64에 .NET 10 SDK를 설치합니다. 백업 검증 환경은 SDK 10.0.403, 런타임 10.0.14입니다.
2. 이 저장소를 복제하거나 ZIP을 풀고 루트의 `restore.cmd`를 실행합니다. 첫 복원에는 인터넷이 필요합니다. FFmpeg 7.1을 PyPI의 imageio-ffmpeg 0.7.0 Windows x64 배포 파일에서 추출하며, 패키지와 실행 파일의 SHA-256을 각각 검사합니다. .NET 패키지는 NuGet에서 복원합니다.
3. `run.cmd`로 실행합니다. 완성된 `dist\FilmCreator` 폴더 전체를 다른 PC에 복사해도 됩니다. 기존 0.2 설치나 패치가 필요하지 않습니다.

프로젝트 파일에는 원본 영상과 사진의 경로가 들어 있습니다. 미디어는 따로 보관하세요. 0.3에서 저장한 프로젝트는 0.2에서 열 수 없습니다.

## 빌드와 테스트

복원 후 `build-and-test.cmd`로 Debug 빌드와 단위 테스트를 실행할 수 있습니다. 통합 테스트는 저장소 루트에서 아래 명령으로 실행합니다.

```powershell
dotnet run --project tests/FilmCreator.Integration -c Debug --no-build -- "$PWD"
```

테스트는 임시 영상과 소리를 만들어 미리보기, 합성, 오디오, 내보내기와 Ultra Key 동작을 확인합니다. 추가 WLMP 가져오기 테스트는 `tests/fixtures/wlmp`의 projects와 media 폴더를 `C:\Tools\FilmCreator-WLMP-Tests` 아래에 둔 경우에 실행됩니다. 결과는 `artifacts/integration/results.json`에 기록됩니다.

## 보관 범위

- `src`, `tests`, `packaging`에 0.3.0의 앱과 코어, 테스트, 패치 제작 스크립트가 있습니다. `packaging/installed-0.3.0.sha256`은 기존 설치 파일 식별용입니다. 새 빌드의 경로나 SDK에 따라 출력 해시가 달라질 수 있습니다.
- `tools/filmcreator-ultra-key.exe`에는 원래 실행 파일의 진단 문자열에서 개발 PC 계정명만 같은 길이의 Build-User로 치환했습니다. 공개본의 SHA-256은 `D68286887D072ADCBBAC208919EB4D528BC5FF1F19A3EE80007F6E293FFB14B2`입니다.
- Ultra Key를 다시 빌드하려면 Rust 1.95 이상 및 Windows x64 링커를 설치하고 `powershell -NoProfile -File tools/ultra-key/build.ps1`을 실행합니다. FilmCraft 0.17.0 소스 ZIP은 [고정 커밋](https://github.com/storytold/filmcraft/tree/4a56be9cff419a5a9b16a25259c97dc823ca8bae)에서 가져왔으며 기존 빌드 입력과 1,605개 파일 모두 일치합니다. 원본 빌드 스크립트는 build-original.ps1로 보존했습니다.
- 사용한 라이선스와 외부 도구는 [출처 문서](licenses/THIRD_PARTY.md)를 참고하세요. FFmpeg 바이너리와 .NET 런타임은 복원 시 가져옵니다. 개인 미디어와 작업 기록, 로컬 캐시는 포함하지 않습니다.

