# Lov3 작업 체크리스트

## 협업 설정

- [x] 도구 저장소 클론과 Lov3용 역할 지침 배치
- [x] Unity 버전, 기존 클릭 트랙 씬, EditMode 테스트 경로 확인

## 작업별 기록 양식

- 목표와 완료 조건
- 수정 경로와 디자인·이미지 인계 자료
- Orca Run·Task·Dispatch ID와 작업 경로
- Claude가 실행한 검증과 결과
- GPT의 검수 결과와 후속 수정
- 실기기 테스트 등 미확인 항목

## 2026-12-03 플레이 화면 (Claude, 사용자 직접 요청 · Orca 배정 없음)

- **목표·완료 조건**: 와이어프레임(https://claude.ai/artifact/8ifmKGGiJ1A8GRoJTwrM2W)의 A안 플레이 화면을 Unity에 구현. 노트는 위에서 내려와 하단 판정선(화면 높이 83%)에 닿는다. 전체 화면과 16:9에서 같은 플레이필드를 쓴다.
- **입력·판정 변경** (Core, 검수 분리)
  - `TapJudgeSession.Press(t, x)`: 위치 허용 거리(정규화 0.22) 안의 노트만 친다. 기존 `Press(t)`는 그대로 위치를 보지 않는다.
  - `ScoreKeeper`: 점수(노트당 1000/700/300/0, 1,000,000점 환산), 콤보, 최고 기록 대비 페이스를 계산한다.
  - `Chart.Sections`, `ChartFactory.Demo`: 클릭 트랙용 데모 채보(83노트, 도입/후렴/마무리).
  - `SongClock.Pause/Resume`: 일시정지, 재개 시 1초 되감기.
- **화면 연출 변경** (Runtime): `Gameplay/`(PlayfieldLayout, StageView, NoteField, HitEffects, AspectMode, PlayController), `UI/`(PlayHud, UiKit), `Save/BestRecordStore`, 씬 `Assets/_Project/Scenes/Play.unity`(빌드 0번). 가로 화면 전용으로 PlayerSettings를 바꿨다.
- **검증**
  - EditMode 39/39 통과(신규 9개: 위치 판정, 동시치기, 점수·페이스, 데모 채보, 위치 판정의 프레임률 독립성 30/60/144fps).
  - Play Mode(2340×1080): 누름 83개를 PressInput 대기열에 넣고 진행. 넣은 오차(+4, +58, −31 …ms)가 판정에 ms 단위까지 같게 나왔고, 동시치기 양손, 83/83 판정, 최고 기록 저장·갱신, 일시정지·재개를 확인했다.
  - 화면 자료: `Screenshots/play_full.png`, `play_16x9.png`, `pause_16x9.png`, `end_16x9.png`. 판정선 y≈895px, 플레이필드 x 546–1794px가 두 모드에서 같다.
  - 콘솔 에러·경고 0.
- **미확인 항목**
  - 실기기 터치: 에디터에 포커스가 없으면 가상 입력 장치 이벤트가 버려져서, 장치 단계는 건너뛰고 PressInput 대기열부터 검증했다. 장치 입력은 M0에서 키보드로만 확인했다.
  - Android에서 uGUI 기본 폰트(LegacyRuntime)의 한글 표시. TMP와 한글 폰트 에셋으로 교체가 필요하다.
  - 노치·펀치홀 기기의 SafeArea 실제 배치.
  - 실제 음원 연결, 슬라이드 노트(M2), 상세 결과 화면.

## 2026-12-03 곡 무작위 재생 (Claude, 사용자 직접 요청 · Orca 배정 없음)

- **목표·완료 조건**: `Assets/_Project/Music`의 곡(Suno 제작 MP3 5곡)이 플레이 화면에서 무작위로 나오게 한다. 곡마다 박에 맞는 채보가 있어야 한다.
- **입력·판정 변경** (Core, 검수 분리)
  - `Core/Analysis/SongAnalyzer.cs`: 온셋(스펙트럼 플럭스) 계산, 자기상관 템포 후보와 그 배수 관계 후보, 후보별 동적 계획법 박 추적(전 대역 × 저음 대역 점수), 80~160 BPM으로 접기, 엇박보다 킥이 센 쪽을 박으로 선택, 박 시각 다듬기.
    - Suno 곡은 템포가 1~2% 흔들려(Dance는 121.5→125 BPM) 고정 격자를 쓰지 않는다.
  - `Core/Analysis/ChartGenerator.cs`: 마디 RMS가 가장 큰 약 30초를 후렴으로 정하고 앞 도입·뒤 마무리를 붙인다. 추적한 박과 엇박에 쉬움·어려움 노트를 둔다. 곡 ID로 시드를 정해 같은 입력이면 같은 결과가 나온다.
  - `SongClock.PlayFrom`: 음원 중간(하이라이트 구간)부터 예약 재생.
- **화면·흐름 변경** (Runtime)
  - `Songs/SongLibrary`(곡 목록), `Songs/SongPicker`(방금 한 곡 제외, 한 바퀴 셔플), `Songs/SongChartFile`(채보 JSON).
  - `PlayController`: 무작위 곡, 다시 도전(같은 곡), 다른 곡(N 키), 끝부분 음악 페이드, 관객 들썩임을 실제 박에 맞춤.
  - `PlayHud`: 결과 화면에 "다른 곡" 버튼과 곡·난이도 제목.
- **에디터 도구**: `Scripts/Editor/SongChartBuilder.cs`(메뉴 Rhythm/곡 분석·채보 생성). 기존 JSON은 덮어쓰지 않는다. 분석이 끝나면 음원을 Compressed In Memory, Vorbis, 미리 불러오기로 되돌린다.
- **생성물**: `Assets/_Project/Songs/Charts/*.json`, `Assets/_Project/Songs/SongLibrary.asset`. Play 씬에 라이브러리를 연결했다.

| 곡 | BPM | 흔들림 | 재생 구간(초) | 쉬움/어려움 |
|---|---|---|---|---|
| Dance | 123.3 | 2.0% | 138.2–184.5 | 64 / 74 |
| DnB | 92.3 (184의 절반) | 1.3% | 155.7–203.8 | 40 / 56 |
| EDM | 150 | 0.3% | 137.8–183.5 | 53 / 89 |
| Intro | 130.1 | 1.1% | 151.9–196.5 | 45 / 68 |
| Wave | 130.1 | 2.3% | 161.5–205.9 | 75 / 83 |

- **검증**
  - EditMode 47/47 통과. 신규 8개: 합성 곡 템포 100/128/150 BPM에서 박 오차 중앙값 15ms 미만, 180 BPM은 90으로 접힘, 템포가 서서히 빨라지는 곡 추적, 생성기 결정성·난이도 밀도, 셔플 규칙, JSON 왕복.
    - 이 테스트에서 하이햇 엇박을 박으로 잡던 반 박 위상 오류를 발견해 고쳤다.
  - Play Mode: 곡 6번 연속 선택 결과 EDM, Dance, Intro, DnB, Wave, Dance 순서로 5곡이 한 번씩 나온 뒤 반복됐다. 곡 시작 6초 뒤 음원 위치와 곡 시계 차이는 −6~+1ms.
  - 결과 화면 캡처: `Screenshots/song_end.png`, 진행 화면 `song_0_EDM.png`, `song_1_Dance.png`. 콘솔 에러·경고 0.
- **미확인 항목**
  - 노트가 귀로 듣는 박과 맞는지는 사람이 직접 들어 보며 확인해야 한다. 특히 Wave(97 BPM과 130 BPM 후보가 가까웠음)와 Dance(템포 상승).
  - 후렴 구간 자동 선택이 실제 후렴인지(5곡 모두 곡 후반부가 골라짐).
  - 실기기에서 Compressed In Memory 음원의 PlayScheduled 시작 정확도. 난이도 선택 UI는 없다(현재 어려움 고정, PlayController 인스펙터에서 변경).
- **부수 효과**
  - 테스트 실행 때 뜬 저장 창에서 생긴 빈 씬 `Assets/_Project/Scenes/untitled.unity`를 지웠다.
  - 자동 확인에서 저장된 최고 기록 파일을 지웠다.
