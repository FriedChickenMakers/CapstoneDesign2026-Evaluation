# 마음의 정원 · 캡스톤 공개본
> [!NOTE]
> 실제 개발에 사용된 repo 에는 force push 로도 지우기 어려운 개인정보 문제가 있어 부득이하게 빌드 가능한 전체 소스코드를 별도 repo 에 올리게 되었습니다.

---

마음챙김 실습과 정원 성장을 연결하는 Android 앱입니다. 1.0-rc12 평가 대상의 Unity 프로젝트와 Android 플러그인, 함께 검토한 서버·분석 코드와 합성 테스트를 담았습니다.

| 평가할 기능 | 소스 위치 |
|---|---|
| 기본·추가 미션, 저장·복귀 | `Assets/Scripts/Runtime/WeekOneQuestDemo*.cs`, `Assets/Scripts/Runtime/LocalGardenState.cs` |
| 식물 절차적 생성과 성장 | `Assets/Scripts/ProceduralPlants/` |
| 개인화와 알림 | `Assets/Scripts/Runtime/PersonalizationCore.cs`, `Assets/Plugins/Android/CapstonePlatform.androidlib/` |
| A/B 무작위 배정, 개인별 14일 집계 | `server/study.py`, `server/rolling_report.py` |
| 분석 화면과 합성 시연 데이터 | `server/analytics_service.py`, `server/analytics_demo.py` |

## Android APK 빌드

Unity Hub에서 Unity 6000.3.24f1과 Android Build Support, Android SDK & NDK Tools, OpenJDK를 설치합니다. 저장소를 clone하거나 GitHub의 **Code → Download ZIP**으로 받은 뒤 압축을 풉니다. 두 방식 모두 모델과 텍스처를 포함합니다.

```bash
git clone https://github.com/FriedChickenMakers/CapstoneDesign2026-Evaluation.git
cd CapstoneDesign2026-Evaluation
UNITY_BIN="/path/to/Unity/Editor/Unity" bash scripts/build-android.sh
```

Editor에서는 빌드 대상을 Android로 전환하고 **Capstone → Evaluation → Build Android APK**를 사용합니다. 결과는 `Builds/mind-garden-evaluation.apk`입니다. 첫 빌드에는 공개 Unity·Gradle 의존성을 다운로드할 인터넷 연결과 Unity 라이선스가 필요합니다. Android 도구가 빌드하는 컴퓨터의 기본 디버그 키로 서명합니다. 앱 ID는 `com.capstonedesign2026.evaluation`이며 참가자용 베타 앱과 별도로 설치됩니다. 평가본은 운영 참가자 자동 등록 설정을 읽거나 번들에 넣지 않습니다.

**Capstone Mockup**, **Capstone Prototype** 메뉴와 개발용 전체 QA에는 이전 배포판의 시연 제한을 확인하는 항목이 남아 있습니다. 평가본은 위 **Evaluation** 메뉴와 아래 개별 검사로 확인합니다.

## 휴대폰에서 시연하기

ARM64 Android 기기에 APK를 복사해 설치하거나, USB 디버깅으로 연결한 기기 한 대에 다음 명령으로 설치합니다.

```bash
adb install -r Builds/mind-garden-evaluation.apk
```

1. 평소처럼 정원과 미션을 이용하거나, 설정에서 **디버그 모드**를 켭니다. 평가용 APK에서는 비밀번호가 필요 없습니다.
2. **첫 3일 미션 시연 순서 → 저장하고 시연 시작**을 선택합니다. 기본 순서는 1일차 P22·M03, 2일차 P08·M14, 3일차 P24·M11입니다. P24는 **이야기 글 보기**로 진행할 수 있습니다.
3. **시연 마치기**로 돌아옵니다. 설정의 **식물 성장·잎 기록 시연**과 **정원의 시간**에서 성장 과정과 낮·밤을 확인할 수 있습니다.

평가용 APK는 운영 서버 등록, 설문 참여코드, Google Play 베타 업데이트 안내를 사용하지 않습니다. 서버 연결 없이 시연할 수 있으며 실제 참가자의 추천 정책이나 실험 배정은 내려받지 않습니다.

## 관리자 콘솔 시연 (선택)

Linux 또는 macOS에서 저장소 루트로 이동해 다음 명령을 실행합니다. Python 3으로 합성 자료만 메모리에 생성합니다. 평가용 앱과 별도로 실행되며 휴대폰의 활동은 여기에 나타나지 않습니다.

```bash
(
  set -eu
  demo_dir=$(mktemp -d)
  trap 'rm -f "$demo_dir/password" && rmdir "$demo_dir"' EXIT
  umask 077
  python3 -c 'import secrets; print(secrets.token_urlsafe(36))' > "$demo_dir/password"
  cat "$demo_dir/password"
  python3 -m server.analytics_service --demo --port 8193 --password-file "$demo_dir/password"
)
```

같은 컴퓨터에서 [관리자 콘솔](http://127.0.0.1:8193/analytics/)을 열고 사용자 이름 `admin`과 터미널에 표시된 임시 비밀번호로 접속합니다. 참여자별 활동과 알림 그래프를 확인한 뒤 터미널에서 Ctrl+C로 종료합니다.

## 확인 방법

Unity Hub에서 6000.3.24f1로 이 디렉터리를 엽니다. Python 서버의 단위 검사는 저장소 루트에서 실행할 수 있습니다.

```sh
python3 -m unittest discover -s server/tests
python3 scripts/check-unity-meta.py
```

Unity 설치에 포함된 Mono 경로를 `UNITY_MONO_ROOT`로 지정하면 Editor를 열지 않고 식물 생성, 개인화, 미션 추천을 검사할 수 있습니다.

```sh
python3 scripts/test-procedural-plants.py
bash scripts/test-personalization.sh
bash scripts/test-mission-recommendation.sh
bash scripts/test-debug-garden-plant.sh
```

## 평가용 사본의 차이

운영 환경의 참가 등록 설정과 서명 키, 참여자 자료, 운영 설문과 문의 링크, 실제 시연 비밀번호 검증값은 제외했습니다. 독립 실행용 서버 검사에는 합성 데이터를 사용합니다.

낮과 밤의 배경 음악 두 곡과 효과음 10개를 포함했습니다. 설정에서 음악과 효과음의 음량을 따로 조절할 수 있습니다. 프로젝트용으로 제공받은 배경 음악에는 효과음의 CC0 조건이 적용되지 않습니다. 별도 낭독 음원인 P24는 재배포 범위가 확인되지 않아 **이야기 글 보기**로 진행합니다. [음향 배치표](docs/AUDIO_CUES.md)에서 소리가 나는 동작을 확인할 수 있습니다.

텍스처·모델·글꼴·효과음에 동봉된 개별 라이선스와 저작권 고지를 유지합니다. 글꼴은 `docs/UI_FONT_ATTRIBUTION.md`, 효과음은 `Assets/Resources/Audio/Sfx/THIRD_PARTY_AUDIO.txt`에서 출처를 확인할 수 있습니다.

개발 변경을 평가용 저장소에 반영하는 절차는 [평가본 갱신 문서](maintenance/README.md)에 있습니다.
