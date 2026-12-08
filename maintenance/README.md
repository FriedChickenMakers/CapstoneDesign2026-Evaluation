# 평가 저장소 갱신

개발 저장소가 작업 원본입니다. 팀이 평가본 갱신을 요청할 때만 이 도구로 새 후보를 생성합니다. 출력에 Git 이력은 포함되지 않습니다. 평가 저장소에서 직접 기능을 수정하면 다음 갱신과 충돌할 수 있습니다.

1. 반영할 개발 변경이나 배포 버전을 확인합니다. 릴리스 동결본이 있으면 해당 버전의 Unity 입력을 지정합니다. 개발 중 변경을 반영할 때는 개발 체크아웃을 사용합니다. 동결본을 지정하면 그 이후의 Unity 변경은 다음 갱신까지 보류됩니다.
2. 아래 명령으로 빈 경로에 후보를 만듭니다. 재배포할 새 파일은 내용·권리·개인정보를 검토한 뒤 `approved-paths.txt`에 추가합니다. 새 Unity·서버·테스트·스크립트 파일이 미분류 상태면 경로를 표시하고 정지합니다. 공개할 파일을 허용 목록에 추가하거나, 운영 전용 파일임을 확인한 뒤 제외 경로로 기록합니다. 기획 문서는 필요한 것만 별도로 선택합니다. 삭제된 소스는 후보에서 빠집니다. 실행에 필요한 전용 Android 빌드 파일과 운영 자료 제외 처리는 도구가 적용합니다.
3. 공개 저장소의 최신 `main`을 새 경로에 clone한 뒤, 후보와 비교합니다. 변경·삭제된 파일을 모두 검토합니다. 중요한 공개본 변경이 먼저 올라왔다면 그 내용을 확인하고 다시 반영합니다. 머지로 비공개 저장소 이력을 가져오지 않습니다.
4. **새로 받은 평가 저장소 clone**에서만 동기화합니다. 다음 예시의 `preview`에서 변경·삭제 목록을 확인한 뒤 `apply`를 실행합니다. 실제 단말 자료, 서명키, 설문과 등록 정보, 운영 로그, APK와 AAB, 재배포 권리가 불명확한 자료는 공개 대상에서 제외합니다.
5. 아래 검사를 실행합니다. 이미지·오디오·문서·새 바이너리는 별도로 확인합니다. Android 소스·에셋·설정 또는 빌드 스크립트가 바뀌면 README의 명령으로 APK를 빌드하고 applicationId, 서명 종류, 운영 등록 파일 부재를 확인합니다. `git diff --cached --stat`와 파일별 변경을 검토한 후 일반 commit/push하고 원격 HEAD와 익명 다운로드의 에셋 내용을 확인합니다. 차이가 없으면 커밋을 만들지 않습니다.

```bash
python3 maintenance/export.py --source "$DEV_CHECKOUT" --version "$PUBLIC_VERSION" --output "$NEW_CANDIDATE"
# 릴리스의 동결된 Unity 입력 사용 시 --unity-source "$FROZEN_UNITY_INPUTS" 추가
```

```bash
# 아래 목적지는 항상 새 평가용 clone이어야 한다. 개발 저장소를 지정하지 않는다.
cd "$FRESH_EVALUATION_CLONE"
test "$(git remote get-url origin)" = "https://github.com/FriedChickenMakers/CapstoneDesign2026-Evaluation.git" || exit 1
test -z "$(git status --porcelain)" || exit 1
rsync -anic --delete --exclude='/.git' "$NEW_CANDIDATE/" ./    # preview
rsync -aic --delete --exclude='/.git' "$NEW_CANDIDATE/" ./     # apply
python3 scripts/check-repo-privacy.py
python3 scripts/check-unity-meta.py
python3 -m unittest discover -s server/tests
git add -A
python3 scripts/check-repo-privacy.py --staged
git diff --cached --stat
```

개인정보 검사에는 Gitleaks v8 이상이 필요합니다. 개발 저장소의 집계 자료나 실제 설문으로 테스트하지 않습니다. 이 도구에는 GitHub 쓰기 토큰이나 푸시 기능이 없습니다.
