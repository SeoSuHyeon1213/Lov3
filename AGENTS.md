# Lov3 작업 지침

Lov3는 크레이지다이아몬드 지원과 개인 포트폴리오에 쓰고, 상업 출시 후보까지 발전시키는 모바일 터치 리듬 게임이다. Unity 6000.6.0f1을 사용한다. [초기 기획서](../rhythm-game-brief.md)와 [품질 향상 가이드](QUALITY-GUIDELINES.md)를 참고한다. 격리 워크트리에서 작업을 배정할 때는 관련 기획 요구사항을 작업 지시서에 포함한다.

| 담당 | 책임 |
|---|---|
| GPT(Codex) | 작업 지휘, 범위와 완료 조건 설정, 이미지 제작, 독립 코드 검수, 최종 보고 |
| Claude | UI·UX와 화면 디자인, Unity·C# 구현, 이미지 가져오기와 적용, 검증 결과 보고 |

작업 배정과 인수인계는 [AUTOMATION.md](AUTOMATION.md), 구현은 [CLAUDE.md](CLAUDE.md), 진행 및 검수 기록은 [CHECKLIST.md](CHECKLIST.md)를 따른다.

## 프로젝트 구조와 검증

- `Assets/_Project/Scripts/Core`에는 채보, 판정, 타이밍 통계가 있다. `Assets/_Project/Scripts/Runtime`에는 오디오 시계, 입력, 디버그 코드가 있다.
- M0 플레이 확인에는 `Assets/_Project/Scenes/M0_ClickTrack.unity`를 사용한다. 판정 로직과 프레임률 독립성은 Unity Test Runner의 EditMode에서 검증한다. 기존 테스트는 `Assets/_Project/Tests/EditMode`에 있다.
- 변경 전에 Git 상태를 확인하고 기존 작업을 보존한다. Unity가 생성하는 `Library/`, `Temp/`, 솔루션과 프로젝트 파일은 에디터가 관리한다. 에셋 변경 시 관련 `.meta` 파일을 함께 확인한다.
- 우선 검수 기준은 동일 입력의 프레임률별 판정 일치, 음악·입력 시각의 일관성, 전체 화면과 16:9의 노트 가시 시간 및 터치 거리, 난이도별 기록 분리다. 구현된 항목을 변경 범위에 맞춰 검증한다.
