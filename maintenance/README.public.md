# 마음의 정원 · 캡스톤 평가용 소스

마음챙김 실습과 정원 성장을 연결하는 Android 앱입니다. @VERSION@ 평가 대상의 Unity 프로젝트와 Android 플러그인, 함께 검토한 서버·분석 코드와 합성 테스트를 담았습니다.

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

Editor에서는 **Capstone → Evaluation → Build Android APK**를 사용합니다. 결과는 `Builds/mind-garden-evaluation.apk`입니다. 첫 빌드에는 공개 Unity·Gradle 의존성을 다운로드할 인터넷 연결과 Unity 라이선스가 필요합니다. Android 도구가 빌드하는 컴퓨터의 기본 디버그 키로 서명합니다. 앱 ID는 `com.capstonedesign2026.evaluation`이며 참가자용 베타 앱과 별도로 설치됩니다. 평가본은 운영 참가자 자동 등록 설정을 읽거나 번들에 넣지 않습니다.

개발 변경을 평가용 저장소에 반영하는 절차는 [평가본 갱신 문서](maintenance/README.md)에 있습니다.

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
```

## 평가용 사본의 차이

운영 환경의 참가 등록 설정과 서명 키, 참여자 자료, 운영 설문과 문의 링크, 실제 시연 비밀번호 검증값은 제외했습니다. 독립 실행용 서버 검사에는 합성 데이터를 사용합니다. 배경 음악 두 곡과 P24 낭독의 원본 재배포 범위는 미확인으로, 이 사본에서는 해당 음원이 재생되지 않습니다. 원래 음원이 쓰이는 위치는 `docs/AUDIO_CUES.md`에 기록돼 있습니다.

텍스처·모델·글꼴·효과음에 동봉된 개별 라이선스와 저작권 고지를 유지합니다. 글꼴은 `docs/UI_FONT_ATTRIBUTION.md`, 효과음은 `Assets/Resources/Audio/Sfx/THIRD_PARTY_AUDIO.txt`에서 출처를 확인할 수 있습니다.
