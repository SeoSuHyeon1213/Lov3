using System.Collections.Generic;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.QA;
using Rhythm.Save;
using Rhythm.Settings;
using Rhythm.Songs;
using Rhythm.Timing;
using Rhythm.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 플레이 화면 진행: 시계 → 입력 → 판정 → 점수 → 표시.
    ///
    /// 판정 경로(검수 포인트)
    ///   PressInput(이벤트 시각) → SongClock.RealtimeToSongTime → −InputOffset → 화면 X를 정규화
    ///   → TapJudgeSession.Press(t, x) → Judged 이벤트 → ScoreKeeper / NoteField / HitEffects / PlayHud
    /// 표시 경로는 판정 결과를 받기만 하고, 판정에 영향을 주지 않는다.
    ///
    /// 모드(PlayStyle): 기본은 X 위치로, 서클(osu 스타일)은 X·Y 거리로 판정한다.
    /// 시간 판정(JudgeWindows, missGrace)과 점수 규칙은 두 모드가 같다.
    /// 서클 모드의 원 위치는 같은 채보 시각에 CirclePattern이 정한다(곡마다 고정).
    ///
    /// 설정(모드 선택 화면 → 설정): 싱크 보정과 터치 효과음. PlaySettings(PlayerPrefs)에 저장돼 재실행 후에도 유지된다.
    ///   싱크 보정 측정은 클릭 트랙(100 BPM, 준비 4 + 측정 16)을 같은 SongClock·PressInput 경로로 재생하고,
    ///   탭 곡 시간(오프셋 적용 전) − 클릭 시각의 중앙값을 InputOffset으로 제안한다(SyncCalibration).
    ///   측정 중 탭은 판정·점수·기록과 무관하다.
    /// 코드가 넣은 입력(PressInput.Inject, Synthetic)이 섞인 판은 최고 기록을 저장하지 않는다.
    ///
    /// 흐름: 진입(대표곡 카드: 모드 칸 + 난이도 버튼 = 시작) → 플레이 → 결과(다시 도전 = 같은 곡·난이도·모드).
    ///   무작위 곡은 보조 동작. 마지막 모드·난이도는 저장돼 다음 진입에서 미리 선택된다(난이도 버튼 1번에 시작).
    /// </summary>
    public sealed class PlayController : MonoBehaviour
    {
        enum State { Choosing, Countdown, Playing, Paused, Outro, Ended, Settings, Calibrating, Character }

        // 싱크 보정 클릭 트랙: 100 BPM(간격 0.6초 → ±0.3초까지 박을 구분), 준비 4 + 측정 16
        const double CalBpm = 100, CalFirstClick = 1.0, CalLeadIn = 0.3;
        const int CalCountIn = 4, CalMeasured = 16;
        const float HitSoundVolume = 0.55f;

        [SerializeField] SongClock clock;
        [SerializeField] PressInput input;
        [SerializeField] Camera cam;

        [Header("곡: 진입 화면의 대표곡(featuredId). 무작위 곡은 목록에서 고른다. 목록이 비었으면 클릭 트랙 데모.")]
        [SerializeField] SongLibrary library;
        [SerializeField] string featuredId = "edm";
        [Tooltip("처음 실행할 때의 난이도. 이후에는 마지막으로 고른 난이도(PlayerPrefs)를 쓴다.")]
        [SerializeField] string difficulty = "어려움";
        [Tooltip("0이 아니면 곡 선택 순서를 고정한다(테스트용).")]
        [SerializeField] int pickSeed;
        [SerializeField] double leadIn = 0.5;

        string songId = "demo_click";
        string songTitle = "클릭 트랙 데모";
        double bpm = 120;
        double firstBeat = 2.0;
        SongLibrary.Entry current, featured;
        const string DifficultyKey = "difficulty";
        readonly List<JudgeRecord> records = new List<JudgeRecord>();

        [Header("고스트 대전(대표곡)")]
        [Tooltip("대표곡을 진입 화면에서 시작하면 샘플 고스트와 1대1. 무작위 곡은 고스트 없이 기존대로.")]
        [SerializeField] bool ghostOnFeatured = true;
        [Tooltip("고스트 판의 시작 전 카운트다운(초, 실시간). 3·2·1 표시.")]
        [SerializeField] double countdownSeconds = 1.8;
        string chartVersion;
        GhostRun ghost;
        double countdownEnd;
        bool startPending;           // 카운트다운 중 일시정지됨(재개하면 카운트다운부터)
        double pendingPlayStart;
        /// <summary>현재 판의 고스트(없으면 null, 검수용).</summary>
        public GhostRun Ghost => ghost;
        GhostAvatarView avatar;
        GhostAvatarView playerAvatar;
        readonly System.Random danceRandom = new System.Random();
        int ghostJudgedSeen;
        /// <summary>고스트 아바타(검수용).</summary>
        public GhostAvatarView Avatar => avatar;
        /// <summary>무대 왼쪽 플레이어 공연자(고른 캐릭터·의상, 검수용).</summary>
        public GhostAvatarView PlayerAvatar => playerAvatar;
        AvatarPreview preview;
        /// <summary>캐릭터 선택 화면 3D 미리보기(검수용).</summary>
        public AvatarPreview CharacterPreview => preview;
        public bool CharacterOpen => state == State.Character;
        OutfitPart outfitPart = OutfitPart.Top;
        /// <summary>캐릭터 화면에서 색을 바꾸는 중인 부위(검수용).</summary>
        public OutfitPart EditingPart => outfitPart;

        [Header("무대 카메라 연출(고스트 대전: 배경 그룹만 확대, 노트·판정선·HUD·입력 고정)")]
        [Tooltip("카운트다운 무브 길이(초, 실시간). 카운트다운이 끝나기 countdownSettle초 전에 멈춘다.")]
        [SerializeField] double countdownSettle = 0.35;
        [Tooltip("곡 종료 무브 길이(초, 실시간): 판정 확정 뒤 NOVA 쪽으로 다가가는 시간.")]
        [SerializeField] double outroMoveSeconds = 0.9;
        [Tooltip("곡 종료 무브가 멈춘 뒤 결과 화면까지(초).")]
        [SerializeField] double outroHoldSeconds = 0.35;
        StageCamera stageCam;
        double outroEnd, outroStartReal, outroBeatBase;
        ResultScreen.Info? pendingResult;
        bool resultSaved, resultShown; // 판마다 한 번씩(Begin에서 초기화)
        /// <summary>무대 카메라 연출(검수용).</summary>
        public StageCamera StageCam => stageCam;
        /// <summary>이번 판에서 기록 저장·승패 계산을 한 횟수, 결과 화면을 연 횟수(검수용: 각각 0 또는 1).</summary>
        public int RunFinalizeCount { get; private set; }
        public int RunResultShowCount { get; private set; }
        /// <summary>결과 계산 직후의 승패(고스트 판이 아니면 null, 검수용).</summary>
        public string LastOutcome { get; private set; }
        public string CurrentChartVersion => chartVersion;
        double[] beatTimes;
        SongPicker picker;
        bool clipIsGenerated;
        double fadeStart = double.PositiveInfinity, fadeEnd = double.PositiveInfinity;

        [Header("판정")]
        [Tooltip("입력 지연 보정(초). 시작할 때 저장된 설정(PlaySettings)으로 덮어쓴다. 설정 화면의 싱크 보정에서 바꾼다.")]
        public double InputOffset;
        [SerializeField] double missGrace = 0.1;

        StageView stage;
        NoteField noteField;
        CircleField circleField;
        PlayStyle style;
        HitEffects hitEffects;
        PlayHud hud;

        Chart chart;
        TapJudgeSession session;
        ScoreKeeper score;
        QaReporter qa;
        BestRecord best;
        AudioClip clip;
        State state;
        ScreenMode screenMode;
        double lastPressSongTime;
        double songStart, songEnd;

        readonly List<PressInput.Press> presses = new List<PressInput.Press>();

        AudioSource hitSource;
        AudioClip hitClip;
        bool hitSoundOn;
        bool syntheticRun;      // 이번 판에 코드가 넣은 입력이 쓰였는지(기록 저장 안 함)
        SyncCalibration calibration;
        AudioClip calClip;
        double calEnd;
        SyncEstimate lastEstimate;

        /// <summary>마지막으로 끝난 판이 기록 저장을 건너뛰었는지(검수용).</summary>
        public bool LastRunSkippedRecord { get; private set; }
        /// <summary>마지막 결과 분석(검수용).</summary>
        public RunReport LastReport { get; private set; }

        // ---------- 놓친 구간 연습 ----------
        /// <summary>연습할 원래 판: 곡·난이도·모드·대전 여부·채보 지문과 가장 많이 놓친 구간. 연습을 거쳐도 바뀌지 않는다.</summary>
        sealed class PracticeSource
        {
            public SongLibrary.Entry Song;
            public string SongId, Difficulty, ChartVersion;
            public PlayStyle Style;
            public bool Versus;
            public double Start, End;
            public int[] MissedIndices;        // 원래 판에서 Miss인 노트 번호(연습 결과의 비교 기준, 다시 연습해도 그대로)
            public ResultScreen.Info Result;   // 원래 판 결과(연습을 그만두면 여기로)
        }
        PracticeSource practiceSource;
        bool practiceMode;      // 다음 Begin을 연습 판으로(다시 연습 포함)
        PracticePlan practice;  // 지금 판이 연습이면 계획
        /// <summary>지금 판의 연습 계획(연습이 아니면 null, 검수용).</summary>
        public PracticePlan Practice => practice;
        /// <summary>연습 판에서 판정 끝 시각(검수용).</summary>
        public bool IsPracticing => practice != null;

        void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Mathf.Max(60, Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value));

            stage = new GameObject("Stage").AddComponent<StageView>();
            stage.Build(cam);
            noteField = new GameObject("Notes").AddComponent<NoteField>();
            circleField = new GameObject("Circles").AddComponent<CircleField>();
            hitEffects = new GameObject("HitEffects").AddComponent<HitEffects>();
            avatar = new GameObject("GhostAvatar").AddComponent<GhostAvatarView>();
            avatar.Build(cam);
            // 플레이어 공연자: 저장된 캐릭터·의상 색(PlayerLook). 고스트는 위에서 원본 NOVA로 만든다.
            var look = PlayerLook.Character;
            playerAvatar = new GameObject("PlayerAvatar").AddComponent<GhostAvatarView>();
            playerAvatar.Build(cam, asGhost: false, look, PlayerLook.OutfitOf(look));
            // 캐릭터 선택 미리보기: 전용 레이어(무대 카메라는 그리지 않음)
            cam.cullingMask &= ~(1 << AvatarPreview.Layer);
            preview = new GameObject("AvatarPreview").AddComponent<AvatarPreview>();
            preview.Build(512, 664);
            // 무대 카메라: 무대 배경(관객·바닥·양옆 조명) + NOVA 그룹(무대 바닥·그림자·위 조명)만, NOVA 발밑을 중심으로
            stageCam = new GameObject("StageCamera").AddComponent<StageCamera>();
            BindStageCamera();
            hud = new GameObject("Hud").AddComponent<PlayHud>();
            hud.Build(cam);
            hud.PauseRequested += Pause;
            hud.ResumeRequested += Resume;
            hud.RestartRequested += Begin;
            hud.NextSongRequested += NextSong;
            hud.ScreenModeToggled += ToggleScreenMode;
            hud.ModeMenuRequested += MenuOrCancelPractice;
            hud.PracticeRequested += StartPractice;
            hud.FullRunRequested += StartFullRun;
            hud.StyleChosen += SelectStyle;
            hud.DifficultyChosen += StartFeatured;
            hud.SettingsRequested += OpenSettings;
            hud.CharacterRequested += OpenCharacter;
            hud.Characters.CharacterPicked += PickCharacter;
            hud.Characters.OutfitPicked += PickOutfit;
            hud.Characters.PartPicked += PickPart;
            hud.Characters.PreviewDragged += RotatePreview;
            hud.Characters.FrontRequested += FrontPreview;
            hud.Characters.CloseRequested += CloseCharacter;
            var panel = hud.Settings;
            panel.CloseRequested += CloseSettings;
            panel.MeasureRequested += StartCalibration;
            panel.CancelRequested += CancelCalibration;
            panel.ApplyRequested += ApplyCalibration;
            panel.ResetRequested += () => SetOffsetMs(0);
            panel.NudgeRequested += d => SetOffsetMs(PlaySettings.InputOffsetMs + d);
            panel.HitSoundToggled += ToggleHitSound;

            // 저장된 설정: 재실행 후에도 유지
            InputOffset = PlaySettings.InputOffsetSeconds;
            hitSoundOn = PlaySettings.HitSoundOn;
            // 터치 효과음: 음악과 다른 AudioSource(따로 볼륨), 시작할 때 미리 만들어 둔다(앞부분 무음 없음)
            hitSource = new GameObject("HitSound").AddComponent<AudioSource>();
            hitSource.transform.SetParent(transform, false);
            hitSource.playOnAwake = false;
            hitSource.spatialBlend = 0f;
            hitSource.volume = HitSoundVolume;
            hitClip = HitSoundAudio.Create();
            hitSource.clip = hitClip;

            screenMode = AspectMode.Saved;
            AspectMode.Apply(cam, screenMode);

            picker = new SongPicker(pickSeed != 0 ? pickSeed : (int?)null);
            style = PlayStyles.Saved;
            stage.SetStyle(style);
            difficulty = PlayerPrefs.GetString(DifficultyKey, difficulty);
            var playable = library != null ? library.Playable() : new List<SongLibrary.Entry>();
            featured = playable.Find(e => e.id == featuredId) ?? (playable.Count > 0 ? playable[0] : null);
            current = featured;
            hud.SetScore(0, 0, null, hasBest: false);

            // QA 신고(S-QATools): 창이 뜨면 게임을 멈추고, 지금 곡·모드·점수를 함께 보낸다
            qa = QaReporter.Create();
            qa.GetContext = QaContext;
            qa.Opening += () =>
            {
                if (state == State.Playing || state == State.Countdown) Pause();
                else if (state == State.Calibrating) CancelCalibration();
            };

            OpenModeMenu(); // 처음에는 진입 화면(대표곡 카드, 마지막 모드·난이도가 선택된 상태)
        }

        /// <summary>진입 화면(대표곡 카드)을 연다. 플레이 중이었다면 멈춘다.</summary>
        public void OpenModeMenu()
        {
            if (state == State.Playing || state == State.Paused || state == State.Calibrating || state == State.Countdown) clock.Stop();
            hud.HidePause();
            hud.HideCountdown();
            startPending = false;
            avatar.gameObject.SetActive(false);
            playerAvatar.gameObject.SetActive(false);
            hud.Settings.Hide();
            hud.Characters.Hide();
            preview.SetOpen(false);
            noteField.Clear();
            circleField.Clear();
            stage.ResetLights();
            stageCam.ResetView(); // 연출 상태 초기화(곡 종료 연출 중 메뉴로 가도)
            EndPracticeState(forgetSource: true);
            state = State.Choosing;
            hud.ShowEntry(EntryInfo());
        }

        EntryScreen.Info EntryInfo()
        {
            string Best(string diff)
            {
                if (featured == null) return "—";
                var b = BestRecordStore.Load(BestRecordStore.KeyOf(featured.id, diff) + PlayStyles.RecordSuffix(style), ChartVersion.Of(featured.Chart.ToChart(diff)));
                return b != null ? b.score.ToString("N0") : "—";
            }
            string meta = "클릭 트랙 데모";
            if (featured != null)
            {
                var f = featured.Chart;
                double len = f.sections != null && f.sections.Length > 0 ? f.sections[f.sections.Length - 1].end - f.sections[0].start : 0;
                meta = $"{f.bpm:0.#} BPM · 하이라이트 {len:0}초 · 쉬움 {f.ToChart(EntryScreen.Easy).Taps.Count} / 어려움 {f.ToChart(EntryScreen.Hard).Taps.Count}노트";
            }
            string GhostTarget(string diff)
            {
                if (featured == null || !ghostOnFeatured) return null;
                var g = MakeGhost(featured, diff, style, out _, out _);
                return g != null ? g.FinalScore.ToString("N0") : null;
            }
            return new EntryScreen.Info
            {
                GhostName = featured != null && ghostOnFeatured ? GhostFactory.SampleName : null,
                GhostEasy = GhostTarget(EntryScreen.Easy),
                GhostHard = GhostTarget(EntryScreen.Hard),
                Title = featured != null ? featured.title : "클릭 트랙",
                Meta = meta,
                Style = style,
                Difficulty = difficulty,
                BestEasy = Best(EntryScreen.Easy),
                BestHard = Best(EntryScreen.Hard),
                Cover = featured != null ? SongArt.CoverOf(featured.id) : null,
                CharacterSummary = PlayerLook.Summary,
                CharacterColor = PlayerLook.Outfit.Top.Original ? PlayerLook.Character.OriginalSwatch : PlayerLook.Outfit.Top.Color,
                CharacterColorBottom = PlayerLook.Outfit.Bottom.Original ? PlayerLook.Character.OriginalSwatch : PlayerLook.Outfit.Bottom.Color,
                SettingsSummary = $"설정 · 싱크 {PlaySettings.Format(PlaySettings.InputOffsetMs)} · 효과음 {(hitSoundOn ? "켜짐" : "꺼짐")}",
            };
        }

        void BindStageCamera() => stageCam.Bind(new Vector2(-GhostAvatarView.StageX, GhostAvatarView.FloorY),
            stage.BackdropRoot, avatar.transform, playerAvatar.transform);

        // ---------- 내 캐릭터(진입 화면에서만) ----------
        // 고른 캐릭터·의상 색은 PlayerLook(PlayerPrefs)에 바로 저장되고, 닫을 때 무대 플레이어 공연자에 반영한다.
        // 고스트 NOVA·판정·곡 시계·기록 키와 무관하다(그림만).

        /// <summary>캐릭터 선택 화면을 연다(진입 화면에서만).</summary>
        public void OpenCharacter()
        {
            if (state != State.Choosing) return;
            state = State.Character;
            hud.HideModeMenu();
            RefreshCharacterPanel();
        }

        void RefreshCharacterPanel()
        {
            var c = PlayerLook.Character;
            var o = PlayerLook.OutfitOf(c);
            preview.SetOpen(true);
            preview.Show(c, o);
            hud.Characters.Show(c, o, outfitPart, preview.HasModel ? preview.Target : null);
        }

        /// <summary>색을 바꿀 부위(상의·하의)를 고른다. 저장하지 않는다(화면 상태).</summary>
        public void PickPart(OutfitPart part)
        {
            if (state != State.Character) return;
            outfitPart = part;
            RefreshCharacterPanel();
        }

        /// <summary>미리보기를 돌린다(도, 오른쪽으로 끌면 +). 미리보기 모델에만 쓰이고 무대 공연자와 무관하다.</summary>
        public void RotatePreview(float degrees)
        {
            if (state != State.Character) return;
            preview.Yaw -= degrees; // 오른쪽으로 끌면 몸 앞이 화면 오른쪽으로
        }

        /// <summary>미리보기를 정면으로.</summary>
        public void FrontPreview()
        {
            if (state != State.Character) return;
            preview.ResetYaw();
        }

        /// <summary>캐릭터를 고른다(에셋이 없는 캐릭터는 무시). 바로 저장된다.</summary>
        public void PickCharacter(CharacterDef c)
        {
            if (state != State.Character || c == null || !c.Available) return;
            PlayerLook.Character = c;
            RefreshCharacterPanel();
        }

        /// <summary>지금 캐릭터의, 고른 부위(상의·하의)의 의상 색을 고른다. 바로 저장된다.</summary>
        public void PickOutfit(OutfitPreset o)
        {
            if (state != State.Character) return;
            PlayerLook.SetOutfit(PlayerLook.Character, outfitPart, o);
            RefreshCharacterPanel();
        }

        /// <summary>캐릭터 선택을 닫고 무대 플레이어 공연자에 반영한 뒤 진입 화면으로.</summary>
        public void CloseCharacter()
        {
            if (state != State.Character) return;
            preview.SetOpen(false);
            hud.Characters.Hide();
            ApplyPlayerLook();
            state = State.Choosing;
            hud.ShowEntry(EntryInfo());
        }

        void CycleCharacter(int dir)
        {
            var list = new List<CharacterDef>(PlayerLook.AvailableCharacters());
            if (list.Count < 2) return;
            int i = list.IndexOf(PlayerLook.Character);
            PickCharacter(list[((i + dir) % list.Count + list.Count) % list.Count]);
        }

        /// <summary>저장된 캐릭터·의상을 플레이어 공연자에 반영한다. 캐릭터가 바뀌면 공연자를 다시 만든다(고스트는 그대로).</summary>
        void ApplyPlayerLook()
        {
            var c = PlayerLook.Character;
            var o = PlayerLook.OutfitOf(c);
            if (playerAvatar.Character == c) { playerAvatar.SetOutfit(o); return; }
            var old = playerAvatar;
            old.Release();
            Destroy(old.gameObject);
            playerAvatar = new GameObject("PlayerAvatar").AddComponent<GhostAvatarView>();
            playerAvatar.Build(cam, asGhost: false, c, o);
            BindStageCamera();
        }

        /// <summary>진입 화면에서 모드만 바꾼다(시작하지 않음). 저장된다.</summary>
        public void SelectStyle(PlayStyle s)
        {
            style = s;
            PlayStyles.Saved = s;
            stage.SetStyle(s);
            if (state == State.Choosing) hud.ShowEntry(EntryInfo());
        }

        /// <summary>대표곡을 난이도 d로 시작한다(진입 화면의 난이도 버튼). 난이도는 저장된다.</summary>
        public void StartFeatured(string d)
        {
            if (state != State.Choosing) return;
            SetDifficulty(d);
            current = featured;
            versusRequested = ghostOnFeatured && featured != null;
            Begin();
        }

        bool versusRequested;   // 진입 화면 대표곡 시작 → 고스트 대전. 다시 도전은 같은 상대 유지, 무작위 곡은 해제.

        /// <summary>곡·난이도·모드에 맞는 샘플 고스트(채보 버전·점수 규칙 버전 일치를 확인). 맞지 않으면 null.</summary>
        GhostRun MakeGhost(SongLibrary.Entry e, string diff, PlayStyle s, out Chart laidOut, out string version)
        {
            var c = e.Chart.ToChart(diff);
            version = ChartVersion.Of(c);
            laidOut = s == PlayStyle.Circle ? CirclePattern.Layout(c, e.id, CircleLayout.MaxX, CircleLayout.MaxY) : c;
            string styleName = PlayStyles.StyleName(s);
            var rec = GhostFactory.Sample(laidOut, e.id, diff, styleName, version);
            if (!rec.Matches(e.id, diff, styleName, version) || rec.grades.Length != laidOut.Taps.Count) return null;
            return new GhostRun(rec, laidOut);
        }

        void SetDifficulty(string d)
        {
            difficulty = d;
            PlayerPrefs.SetString(DifficultyKey, d);
            PlayerPrefs.Save();
        }

        /// <summary>현재 선택(곡·난이도·모드) — 검수용.</summary>
        public string CurrentSongId => songId;
        public string CurrentDifficulty => difficulty;
        public PlayStyle CurrentStyle => style;

        // ---------- 설정: 싱크 보정 · 터치 효과음 ----------

        /// <summary>모드 선택 화면에서 설정을 연다.</summary>
        public void OpenSettings()
        {
            if (state != State.Choosing) return;
            hud.HideModeMenu();
            state = State.Settings;
            calibration = null;
            hud.Settings.ShowSettings(PlaySettings.InputOffsetMs, hitSoundOn);
        }

        public void CloseSettings()
        {
            if (state != State.Settings) return;
            OpenModeMenu();
        }

        /// <summary>입력 오프셋을 ms로 정하고 저장한다(±300ms로 제한).</summary>
        public void SetOffsetMs(int ms)
        {
            PlaySettings.InputOffsetMs = ms;
            InputOffset = PlaySettings.InputOffsetSeconds;
            Debug.Log($"[Sync] 입력 오프셋 {PlaySettings.Format(PlaySettings.InputOffsetMs)} 저장");
            if (state == State.Settings) hud.Settings.ShowSettings(PlaySettings.InputOffsetMs, hitSoundOn);
        }

        public void ToggleHitSound()
        {
            hitSoundOn = !hitSoundOn;
            PlaySettings.HitSoundOn = hitSoundOn;
            if (state == State.Settings) hud.Settings.ShowSettings(PlaySettings.InputOffsetMs, hitSoundOn);
            if (hitSoundOn) hitSource.PlayOneShot(hitClip); // 켰을 때 소리를 한 번 들려준다
        }

        /// <summary>클릭 트랙 측정을 시작한다(설정·결과 화면에서).</summary>
        public void StartCalibration()
        {
            if (state != State.Settings && state != State.Calibrating) return;
            if (calClip != null) { clock.Stop(); Destroy(calClip); }
            double spb = 60.0 / CalBpm;
            var clicks = new double[CalCountIn + CalMeasured];
            for (int i = 0; i < clicks.Length; i++) clicks[i] = CalFirstClick + i * spb;
            calibration = new SyncCalibration(clicks, CalCountIn);
            calClip = ClickTrackAudio.Create(CalBpm, clicks.Length, CalFirstClick);
            calEnd = clicks[clicks.Length - 1] + 0.8;
            state = State.Calibrating;
            hud.Settings.ShowMeasuring(CalMeasured, CalCountIn);
            input.Clear();
            clock.Music.volume = 1f;
            clock.Play(calClip, CalLeadIn);
            Debug.Log($"[Sync] 측정 시작: 클릭 {clicks.Length}개({CalBpm} BPM, 준비 {CalCountIn}), 현재 오프셋 {PlaySettings.Format(PlaySettings.InputOffsetMs)}");
        }

        void TickCalibration()
        {
            foreach (var p in presses)
            {
                if (hud.Settings.IsOverCancel(p.ScreenPosition)) continue;
                // 오프셋 적용 전의 곡 시간: 측정값이 지금 설정과 무관한 절대값이 되도록
                calibration.Add(clock.RealtimeToSongTime(p.Realtime));
            }
            double now = clock.Now;
            int passed = 0;
            while (passed < calibration.Clicks.Count && calibration.Clicks[passed] <= now) passed++;
            if (passed < CalCountIn) hud.Settings.SetMeasureStatus($"준비 {CalCountIn - passed}");
            else hud.Settings.SetMeasureStatus($"탭 {calibration.Count} / {CalMeasured}");
            if (now >= calEnd) FinishCalibration();
        }

        void FinishCalibration()
        {
            clock.Stop();
            if (calClip != null) { Destroy(calClip); calClip = null; }
            lastEstimate = calibration.Estimate();
            state = State.Settings;
            hud.Settings.ShowResult(lastEstimate, calibration.Errors, PlaySettings.InputOffsetMs);
            Debug.Log($"[Sync] 측정 끝: 탭 {lastEstimate.Count}, 중앙값 {lastEstimate.Offset * 1000:+0;-0;0}ms, 흩어짐 ±{lastEstimate.Spread * 1000:0.0}ms, " +
                      $"적용 가능 {lastEstimate.Reliable}, 오차 [{string.Join(", ", System.Linq.Enumerable.Select(calibration.Errors, e => (e * 1000).ToString("+0;-0;0")))}]ms");
        }

        public void ApplyCalibration()
        {
            if (state != State.Settings || calibration == null || !lastEstimate.Reliable) return;
            SetOffsetMs((int)System.Math.Round(lastEstimate.Offset * 1000));
            calibration = null;
            hud.Settings.ShowSettings(PlaySettings.InputOffsetMs, hitSoundOn);
        }

        /// <summary>측정 중이면 멈추고, 결과 화면이면 적용하지 않고 설정으로 돌아간다.</summary>
        public void CancelCalibration()
        {
            if (state == State.Calibrating)
            {
                clock.Stop();
                if (calClip != null) { Destroy(calClip); calClip = null; }
                Debug.Log("[Sync] 측정 취소");
            }
            if (state != State.Calibrating && state != State.Settings) return;
            calibration = null;
            state = State.Settings;
            hud.Settings.ShowSettings(PlaySettings.InputOffsetMs, hitSoundOn);
        }

        /// <summary>모드를 정하고 현재 곡을 현재 난이도로 처음부터 시작한다(키보드·검수 스크립트용).</summary>
        public void ChooseStyle(PlayStyle s)
        {
            SelectStyle(s);
            hud.HideModeMenu();
            Begin();
        }

        void OnDestroy()
        {
            if (clipIsGenerated && clip != null) Destroy(clip);
            if (calClip != null) Destroy(calClip);
            if (hitClip != null) Destroy(hitClip);
        }

        /// <summary>목록에서 다른 곡을 무작위로 골라 시작한다.</summary>
        public void NextSong()
        {
            if (state == State.Settings || state == State.Calibrating || state == State.Character) return;
            var list = library != null ? library.Playable() : new List<SongLibrary.Entry>();
            current = picker.Pick(list, e => e.id, current?.id);
            versusRequested = false; // 무작위 곡은 기존 흐름(고스트 없음)
            EndPracticeState(forgetSource: true);
            Begin();
        }

        /// <summary>현재 곡을 처음부터 다시 시작한다.</summary>
        public void Begin()
        {
            if (clipIsGenerated && clip != null) Destroy(clip);
            clipIsGenerated = false;
            double playStart;
            string sub;

            if (current != null)
            {
                var file = current.Chart;
                songId = current.id;
                songTitle = current.title;
                bpm = file.bpm;
                firstBeat = file.firstBeat;
                beatTimes = file.beats != null && file.beats.Length > 1 ? file.beats : null;
                chart = file.ToChart(difficulty);
                clip = current.clip;
                if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
                playStart = file.playStart;
                // 마지막 노트 뒤 0.3초부터 서서히 줄여 2초에 끝낸다(곡 중간에서 끊기므로)
                fadeStart = chart.EndTime + 0.3;
                fadeEnd = System.Math.Max(fadeStart + 0.5, System.Math.Min(file.playEnd, chart.EndTime + 2.0));
                sub = $"{PlayStyles.ShortName(style)} · {difficulty} · {bpm:0.#} BPM · 하이라이트 {SectionSeconds(chart):0}초";
            }
            else
            {
                songId = "demo_click"; songTitle = "클릭 트랙 데모"; bpm = 120; firstBeat = 2.0; beatTimes = null;
                chart = ChartFactory.Demo(bpm, firstBeat);
                clip = ClickTrackAudio.Create(bpm, ChartFactory.DemoBeats, firstBeat);
                clipIsGenerated = true;
                playStart = -leadIn;
                fadeStart = fadeEnd = double.PositiveInfinity;
                sub = $"{PlayStyles.ShortName(style)} · {difficulty} · 후렴 30초";
            }

            chartVersion = ChartVersion.Of(chart); // 배치(서클) 전 채보 = 시각·기본 위치 지문
            if (style == PlayStyle.Circle)
                chart = CirclePattern.Layout(chart, songId, CircleLayout.MaxX, CircleLayout.MaxY);
            ghost = null;
            if (versusRequested && current != null && current == featured)
            {
                ghost = MakeGhost(current, difficulty, style, out var gChart, out var gVer);
                if (ghost != null && (gVer != chartVersion || gChart.Taps.Count != chart.Taps.Count)) ghost = null;
            }
            // 놓친 구간 연습: 원래 판과 같은 채보(배치까지)에서 구간만 잘라 같은 음원·곡 시각으로. 고스트·기록 없음.
            practice = null;
            if (practiceMode)
            {
                var src = practiceSource;
                if (src != null && src.SongId == songId && src.Difficulty == difficulty && src.Style == style && src.ChartVersion == chartVersion)
                    practice = PracticePlan.Make(chart, src.Start, src.End, beatTimes, bpm, firstBeat, JudgeWindows.Default, missGrace);
                if (practice == null) practiceMode = false; // 맞지 않으면 일반 판(원래 흐름)
            }
            if (practice != null)
            {
                ghost = null;
                chart = practice.Chart;
                playStart = practice.PrepStart;
                fadeStart = practice.JudgeEnd;           // 마지막 판정 유예까지 음악을 그대로 두고, 그 뒤 0.5초에 줄여 끝낸다
                fadeEnd = practice.JudgeEnd + 0.5;
                sub = $"{PlayStyles.ShortName(style)} · {difficulty} · 구간 연습 {PracticeRange(practice)}";
            }
            float tolerance = style == PlayStyle.Circle ? CircleLayout.TouchTolerance : PlayfieldLayout.TouchTolerance;
            session = new TapJudgeSession(chart, JudgeWindows.Default, missGrace, tolerance);
            session.Judged += OnJudged;
            score = new ScoreKeeper(chart.Taps.Count);
            records.Clear();
            best = practice != null ? null : BestRecordStore.Load(RecordKey, chartVersion); // 연습은 기록과 비교·저장하지 않는다

            songStart = practice != null ? practice.PrepStart : chart.Sections.Count > 0 ? chart.Sections[0].Start : 0;
            songEnd = practice != null ? practice.JudgeEnd : chart.EndTime + 0.5;

            if (style == PlayStyle.Circle) { noteField.Clear(); circleField.Init(chart); }
            else { circleField.Clear(); noteField.Init(chart); }
            hud.ResetForPlay();
            hud.SetSong(songTitle, sub);
            hud.SetSections(chart.Sections, songStart, songEnd);
            hud.SetScore(0, 0, null, best != null);
            if (ghost != null) hud.SetGhost(ghost.Record.name, 0, 0); else hud.HideGhost();
            hud.SetPractice(practice != null ? $"{(string.IsNullOrEmpty(practice.Section) ? "" : practice.Section + " ")}{PracticeRange(practice)}\n대상 노트 {practice.NoteCount}개\n기록·승패 저장 안 함" : null);
            avatar.gameObject.SetActive(ghost != null);
            playerAvatar.gameObject.SetActive(ghost != null);
            avatar.SetTempo(bpm); // 클립 박 간격(곡 템포로 정함)
            playerAvatar.SetTempo(bpm);
            if (ghost != null)
            {
                avatar.ChooseDanceForRun(danceRandom);
                playerAvatar.ChooseDanceForRun(danceRandom);
            }
            ghostJudgedSeen = 0;
            stageCam.ResetView(); // 새 판은 무대 전체부터
            resultSaved = resultShown = false;
            pendingResult = null;
            RunFinalizeCount = RunResultShowCount = 0;
            LastOutcome = null;

            lastPressSongTime = double.NegativeInfinity;
            syntheticRun = false;
            input.Clear();
            clock.Music.volume = 1f;
            clock.Stop();
            pendingPlayStart = playStart;
            startPending = false;
            if (ghost != null) BeginCountdown();
            else StartClock();
            Debug.Log($"[Play] 시작: {songTitle} ({PlayStyles.NameOf(style)}, {difficulty}, 노트 {chart.Taps.Count}, {bpm:0.##} BPM, 음원 {playStart:0.00}s부터)" +
                      (practice != null ? $" · 구간 연습 {practice.TargetStart:0.00}–{practice.TargetEnd:0.00}s, 판정 끝 {practice.JudgeEnd:0.00}s" : ""));
        }

        void BeginCountdown()
        {
            state = State.Countdown;
            countdownEnd = Time.realtimeSinceStartupAsDouble + countdownSeconds;
            hud.ShowCountdown(ghost.Record.name, CountdownNumber());
            input.Clear();
            // 무대 전체 → NOVA: 카운트다운이 끝나기 전에 멈춘다(재개로 다시 세면 지금 배율에서 이어서)
            stageCam.MoveTo(StageCamera.CountdownZoom, new Vector2(GhostAvatarView.StageX * 0.5f, GhostAvatarView.FloorY),
                System.Math.Max(0.2, countdownSeconds - countdownSettle));
        }

        int CountdownNumber()
        {
            double left = countdownEnd - Time.realtimeSinceStartupAsDouble;
            return Mathf.Clamp(Mathf.CeilToInt((float)(left / countdownSeconds * 3.0)), 1, 3);
        }

        void StartClock()
        {
            hud.HideCountdown();
            input.Clear();
            if (pendingPlayStart < 0) clock.Play(clip, -pendingPlayStart);
            else clock.PlayFrom(clip, pendingPlayStart, delay: 0.2);
            state = State.Playing;
        }

        string RecordKey => BestRecordStore.KeyOf(songId, difficulty) + PlayStyles.RecordSuffix(style);

        static double SectionSeconds(Chart c)
            => c.Sections.Count == 0 ? 0 : c.Sections[c.Sections.Count - 1].End - c.Sections[0].Start;

        void Update()
        {
            HandleHotkeys();
            // 신고 단추는 플레이·카운트다운·곡 끝 연출·싱크 측정 중에는 숨긴다(입력 영역과 겹치지 않게)
            qa.ButtonVisible = state != State.Playing && state != State.Countdown && state != State.Outro && state != State.Calibrating;

            presses.Clear();
            input.Drain(presses);
            if (state == State.Calibrating) { TickCalibration(); return; }
            if (state == State.Countdown)
            {
                // 카운트다운 중 입력은 버린다(판정·기록과 무관)
                if (Time.realtimeSinceStartupAsDouble >= countdownEnd) StartClock();
                else hud.ShowCountdown(ghost.Record.name, CountdownNumber());
                // 박 = 음악 시작 박에서 남은 시간만큼 앞: 같은 판은 언제나 같은 자세로 세고, 음악이 시작되면 끊김 없이 이어진다
                double beats = BeatPos(pendingPlayStart) - (countdownEnd - Time.realtimeSinceStartupAsDouble) * bpm / 60.0;
                avatar.Tick(beats, 0.3f, 0f);
                playerAvatar.Tick(beats, 0.3f, 0f);
                return;
            }
            if (state == State.Outro)
            {
                // 곡 종료 연출: 판정은 이미 확정. 입력은 버리고 NOVA만 계속 춤춘다(실시간 박)
                double beats = outroBeatBase + (Time.realtimeSinceStartupAsDouble - outroStartReal) * bpm / 60.0;
                avatar.Tick(beats, 0.3f, 0f);
                playerAvatar.Tick(beats, 0.3f, 0f);
                if (Time.realtimeSinceStartupAsDouble >= outroEnd) ShowResult();
                return;
            }
            if (state != State.Playing) return;

            foreach (var p in presses)
            {
                if (!TryToPlayfield(p.ScreenPosition, out Vector2 pos)) continue; // 플레이필드 밖(일시정지 버튼, 여백)
                if (p.Synthetic) syntheticRun = true;
                if (hitSoundOn) hitSource.PlayOneShot(hitClip); // 판정과 무관하게 플레이필드 탭마다(판정 시각에는 영향 없음)
                double t = clock.RealtimeToSongTime(p.Realtime) - InputOffset;
                if (t < lastPressSongTime) t = lastPressSongTime;
                lastPressSongTime = t;
                if (style == PlayStyle.Circle) session.Press(t, pos.x, pos.y);
                else session.Press(t, pos.x);
            }

            double now = clock.Now;
            // Miss 확정은 판정 시각(입력과 같은 기준: 곡 시각 − InputOffset)으로. 곡 시각 그대로 쓰면 양수 오프셋만큼
            // Miss 유예(0.1초)가 줄어, 늦게 친 유효한 입력이 처리되기 전에 Miss로 확정될 수 있다(오프셋 73ms → 유예 27ms).
            double judgeNow = now - InputOffset;
            session.Advance(judgeNow);
            if (ghost != null)
            {
                ghost.Advance(judgeNow); // 고스트도 같은 기준(플레이어 Miss 확정 시각과 맞춤)
                hud.SetGhost(ghost.Record.name, ghost.Score, score.DisplayScore - ghost.Score);
                if (ghost.JudgedCount > ghostJudgedSeen) ghostJudgedSeen = ghost.JudgedCount;
                avatar.SetHitAge(judgeNow - ghost.LastEventAtOrBefore(judgeNow)); // 곡 시각 기준 강조(되감기·재도전에도 같은 자세)
                double beats = BeatPos(now);
                FramePlayingStage(now, beats);
                float energy = Mathf.Max(stage.ChorusLevel, stage.Excitement);
                float chorusMove = ChorusMove(now);
                avatar.Tick(beats, energy, stage.ChorusLevel, chorusMove);
                playerAvatar.Tick(beats, energy, stage.ChorusLevel, chorusMove);
            }
            if (style == PlayStyle.Circle) circleField.Tick(now);
            else noteField.Tick(now);
            stage.Chorus = InChorus(now) ? 1f : 0f;
            stage.Tick(BeatPhase(now));
            hud.SetProgress((float)((now - songStart) / (songEnd - songStart)));
            // 곡 중간에서 끊기므로 마지막에 음악을 서서히 줄인다
            if (now > fadeStart) clock.Music.volume = Mathf.Clamp01((float)((fadeEnd - now) / (fadeEnd - fadeStart)));

            if (now > System.Math.Max(songEnd + 0.5, double.IsInfinity(fadeEnd) ? 0 : fadeEnd)) End();
        }

        /// <summary>화면 좌표 → 판정 좌표. 기본 모드는 (X, 0), 서클 모드는 (X, Y) 정규화 좌표.</summary>
        bool TryToPlayfield(Vector2 screenPos, out Vector2 pos)
        {
            pos = default;
            if (!cam.pixelRect.Contains(screenPos)) return false;
            var world = cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cam.transform.position.z));
            if (style == PlayStyle.Circle) pos = CircleLayout.ToNorm(world);
            else pos = new Vector2(PlayfieldLayout.WorldToNormX(world.x), 0);
            return Mathf.Abs(PlayfieldLayout.WorldToNormX(world.x)) <= 1.05f;
        }

        void FramePlayingStage(double now, double beat)
        {
            foreach (var section in chart.Sections)
            {
                if (!section.IsChorus || now < section.Start) continue;
                double start = BeatPos(section.Start);
                double length = BeatPos(section.End) - start;
                if (beat >= start + length + 1) continue;
                stageCam.FramePlay(beat - start, length);
                return;
            }
            stageCam.FramePlay(-1, 0);
        }

        bool InChorus(double t)
        {
            if (chart == null) return false;
            foreach (var s in chart.Sections) if (s.IsChorus && t >= s.Start && t < s.End) return true;
            return false;
        }

        /// <summary>
        /// NOVA 큰 동작(후렴 클립) 비율: 후렴 구간 시작 1박 전부터 1박 동안 0→1, 후렴이 끝나면 1박 동안 1→0.
        /// 곡 시각만으로 정해서 되감기·재도전에도 같은 값이다(조명 ChorusLevel처럼 실시간으로 따라가지 않는다).
        /// </summary>
        float ChorusMove(double t)
        {
            if (chart == null) return 0f;
            double fade = GhostAvatarView.MoveBlendBeats * 60.0 / System.Math.Max(1.0, bpm);
            float w = 0f;
            foreach (var s in chart.Sections)
            {
                if (!s.IsChorus) continue;
                float inW = Mathf.Clamp01((float)((t - (s.Start - fade)) / fade));
                float outW = 1f - Mathf.Clamp01((float)((t - s.End) / fade));
                w = Mathf.Max(w, Mathf.SmoothStep(0, 1, Mathf.Min(inW, outW)));
            }
            return w;
        }

        /// <summary>박 위치: 정수 = 박 번호, 소수 = 박 안의 위치.</summary>
        double BeatPos(double now)
        {
            if (beatTimes != null && now >= beatTimes[0] && now < beatTimes[beatTimes.Length - 1])
            {
                int i = System.Array.BinarySearch(beatTimes, now);
                if (i < 0) i = ~i - 1;
                return i + (now - beatTimes[i]) / (beatTimes[i + 1] - beatTimes[i]);
            }
            return (now - firstBeat) / (60.0 / bpm);
        }

        double BeatPhase(double now)
        {
            if (beatTimes != null && now >= beatTimes[0] && now < beatTimes[beatTimes.Length - 1])
            {
                int i = System.Array.BinarySearch(beatTimes, now);
                if (i < 0) i = ~i - 1;
                return (now - beatTimes[i]) / (beatTimes[i + 1] - beatTimes[i]);
            }
            double spb = 60.0 / bpm;
            double beats = (now - firstBeat) / spb;
            return beats - System.Math.Floor(beats);
        }

        void OnJudged(JudgeRecord r)
        {
            score.Add(r);
            records.Add(r);
            if (state == State.Ended || resultSaved) return; // 끝낼 때 남은 노트의 Miss는 점수에만 반영(결과 화면을 가리지 않게)
            if (style == PlayStyle.Circle)
            {
                circleField.OnJudged(r);
                var world = circleField.WorldOf(r.NoteIndex);
                if (r.IsHit) hitEffects.Spawn(world, r, round: true);
                Vector2? next = r.NoteIndex + 1 < chart.Taps.Count ? circleField.WorldOf(r.NoteIndex + 1) : (Vector2?)null;
                hud.ShowJudgementAt(r, JudgeLabelPlacement.Circle(world, next)); // 다음 원의 반대쪽
            }
            else
            {
                float x = chart.Taps[r.NoteIndex].X;
                noteField.OnJudged(r);
                if (r.IsHit) hitEffects.Spawn(x, r);
                hud.ShowJudgement(r, x);
            }
            hud.SetScore(score.DisplayScore, score.Combo, score.PaceAgainst(best?.cumulative), best != null);

            // 콤보가 이어지면 관객이 달아오른다(후렴 연출은 Tick에서 stage.Chorus로)
            stage.Excitement = Mathf.Clamp01(score.Combo / 30f);
            if (r.IsHit && InChorus(chart.Taps[r.NoteIndex].Time)) stage.Flash(r.Grade == Grade.Perfect ? 1f : 0.6f);
        }

        void Pause()
        {
            if (state == State.Countdown)
            {
                // 아직 음악 전: 재개하면 카운트다운부터 다시
                hud.HideCountdown();
                stageCam.Hold(); // 멈춘 동안 무대도 멈춘다
                startPending = true;
                state = State.Paused;
                hud.ShowPause(screenMode);
                return;
            }
            if (state != State.Playing) return;
            clock.Pause();
            state = State.Paused;
            hud.ShowPause(screenMode);
        }

        void Resume()
        {
            if (state != State.Paused) return;
            hud.HidePause();
            if (startPending) { startPending = false; BeginCountdown(); return; }
            clock.Resume(rewind: 1.0);
            input.Clear();
            state = State.Playing;
        }

        void ToggleScreenMode()
        {
            screenMode = screenMode == ScreenMode.FullScreen ? ScreenMode.SixteenNine : ScreenMode.FullScreen;
            AspectMode.Saved = screenMode;
            AspectMode.Apply(cam, screenMode);
            if (state == State.Paused) hud.ShowPause(screenMode);
        }

        /// <summary>
        /// 곡 종료: 남은 판정을 모두 확정하고 기록 저장·승패 계산을 한 번 한다. 고스트 판이면 곡 종료 연출(무대 카메라)을
        /// 거쳐 결과 화면을, 아니면 바로 결과 화면을 연다. 여러 번 불려도 각 단계는 판마다 한 번만.
        /// </summary>
        void End()
        {
            if (state == State.Outro || state == State.Ended) return;
            FinalizeRun();
            if (ghost != null && avatar.gameObject.activeSelf)
            {
                state = State.Outro;
                outroStartReal = Time.realtimeSinceStartupAsDouble;
                outroEnd = outroStartReal + outroMoveSeconds + outroHoldSeconds;
                int winnerSide = ghost.FinalScore.CompareTo(score.DisplayScore);
                float winnerPivot = winnerSide * GhostAvatarView.StageX * 3.5f;
                stageCam.MoveTo(StageCamera.OutroZoom, new Vector2(winnerPivot, GhostAvatarView.FloorY), outroMoveSeconds);
                return;
            }
            ShowResult();
        }

        void FinalizeRun()
        {
            if (resultSaved) return;
            resultSaved = true;
            RunFinalizeCount++;
            outroBeatBase = BeatPos(clock.Now);
            session.Finish(); // 남은 노트 Miss 확정(점수에만, 상태가 Playing이 아니라 화면에는 안 그린다)
            clock.Stop();
            stage.ResetLights(); // 결과 화면 뒤에서 후렴 조명이 남지 않게
            ghost?.Finish();

            int display = score.DisplayScore;
            int? previous = best?.score;
            var candidate = new BestRecord
            {
                key = RecordKey,
                score = display,
                maxCombo = score.MaxCombo,
                cumulative = new List<long>(score.Cumulative).ToArray(),
                chartVersion = chartVersion,
            };
            // 코드가 넣은 입력이 섞인 판(자동 검수)과 구간 연습 판은 개인 최고 기록을 건드리지 않는다
            bool isPractice = practice != null;
            LastRunSkippedRecord = syntheticRun || isPractice;
            bool isNew = !syntheticRun && !isPractice && BestRecordStore.SaveIfBetter(candidate);
            LastOutcome = ghost != null ? Versus.Outcome(display, ghost.FinalScore).ToString() : null;
            pendingResult = new ResultScreen.Info
            {
                Caption = $"{songTitle} · {PlayStyles.ShortName(style)} · {difficulty}",
                Score = display,
                PreviousBest = previous,
                IsNewBest = isNew,
                RecordSkipped = syntheticRun,
                Perfect = score.CountOf(Grade.Perfect), Great = score.CountOf(Grade.Great),
                Good = score.CountOf(Grade.Good), Miss = score.CountOf(Grade.Miss),
                MaxCombo = score.MaxCombo, NoteCount = chart.Taps.Count,
                Report = LastReport = RunReport.From(chart, records),
                Style = style,
                GhostName = ghost?.Record.name,
                GhostScore = ghost?.FinalScore ?? 0,
                GhostIsSample = ghost != null && ghost.Record.isSample,
                SongStart = songStart, SongEnd = isPractice ? practice.JudgeEnd : chart.EndTime,
                IsPractice = isPractice,
            };
            var report = pendingResult.Value.Report;
            if (isPractice)
            {
                var info = pendingResult.Value;
                info.Caption = $"구간 연습 · {songTitle} · {PlayStyles.ShortName(style)} · {difficulty} · {PracticeRange(practice)}";
                info.FullRunLabel = practiceSource.Versus ? "같은 상대와 전체 대전  (F)" : "전체 곡 다시  (F)";
                info.SongStart = practiceSource.Result.SongStart; // 놓친 위치 막대·글자는 원래 판과 같은 곡 시간축
                info.SongEnd = practiceSource.Result.SongEnd;
                info.Comparison = LastPracticeComparison = practice.Compare(practiceSource.MissedIndices, records); // 기준 = 원래 판
                pendingResult = info;
            }
            else
            {
                // 원래 판: 가장 많이 놓친 구간을 연습할 수 있게 기억한다(한 노트만 놓쳐도)
                var info = pendingResult.Value;
                info.CanPractice = report != null && report.MostMissed.HasValue && current != null;
                pendingResult = info;
                practiceSource = info.CanPractice ? new PracticeSource
                {
                    Song = current, SongId = songId, Difficulty = difficulty, Style = style, ChartVersion = chartVersion,
                    Versus = versusRequested && ghost != null,
                    Start = report.MostMissed.Value.Start, End = report.MostMissed.Value.End,
                    MissedIndices = MissedNoteIndices(records),
                    Result = info,
                } : null;
            }
            Debug.Log($"[Play] 끝: {display:N0}점 (이전 최고 {previous?.ToString("N0") ?? "없음"}), " +
                      $"P{score.CountOf(Grade.Perfect)} G{score.CountOf(Grade.Great)} g{score.CountOf(Grade.Good)} M{score.CountOf(Grade.Miss)}, " +
                      $"빈 입력 {session.StrayPresses}, 화면 {screenMode}, 입력 오프셋 {PlaySettings.Format(PlaySettings.InputOffsetMs)}" +
                      (syntheticRun ? ", 테스트 입력이라 기록 저장 안 함" : "") + (isPractice ? ", 구간 연습이라 기록 저장 안 함" : "") +
                      (ghost != null ? $", 고스트 {ghost.Record.name} {ghost.FinalScore:N0} → {LastOutcome}" : ""));
        }

        void ShowResult()
        {
            if (resultShown || pendingResult == null) return;
            resultShown = true;
            RunResultShowCount++;
            state = State.Ended;
            avatar.gameObject.SetActive(false);
            playerAvatar.gameObject.SetActive(false);
            stageCam.ResetView(); // 결과 화면은 기존 그대로(무대 전체, NOVA 없음)
            hud.ShowEnd(pendingResult.Value);
        }

        static int[] MissedNoteIndices(List<JudgeRecord> list)
        {
            var idx = new List<int>();
            foreach (var r in list) if (!r.IsHit) idx.Add(r.NoteIndex);
            return idx.ToArray();
        }

        /// <summary>마지막 연습 결과의 같은 노트 Miss 비교(검수용, 연습이 아니면 이전 값 그대로).</summary>
        public PracticeComparison? LastPracticeComparison { get; private set; }

        /// <summary>연습 구간 표기: 원래 결과 화면의 "가장 많이 놓친 구간"과 같은 시간축(원래 판의 곡 시작 기준).</summary>
        string PracticeRange(PracticePlan p)
        {
            double origin = practiceSource != null ? practiceSource.Result.SongStart : 0;
            string a = UiKit.Clock(p.TargetStart - origin), b = UiKit.Clock(p.TargetEnd - origin);
            return a == b ? a : $"{a}–{b}";
        }

        /// <summary>결과 화면 '이 구간 연습': 원래 판(곡·난이도·모드·싱크 보정 그대로)의 가장 많이 놓친 구간만 다시 친다.</summary>
        public void StartPractice()
        {
            if (state != State.Ended || practiceSource == null) return;
            current = practiceSource.Song;
            difficulty = practiceSource.Difficulty;   // 저장된 선택은 바꾸지 않는다(원래 판과 같은 값)
            style = practiceSource.Style;
            practiceMode = true;
            Begin();
        }

        /// <summary>연습 결과 '전체 판 다시': 같은 곡·난이도·모드, 원래 판이 대전이면 같은 NOVA 상대와. 무작위 곡이었으면 솔로.</summary>
        public void StartFullRun()
        {
            if (state != State.Ended || practiceSource == null || practice == null) return;
            current = practiceSource.Song;
            difficulty = practiceSource.Difficulty;
            style = practiceSource.Style;
            versusRequested = practiceSource.Versus;
            EndPracticeState(forgetSource: false);
            Begin();
        }

        /// <summary>일시정지 창·M 키: 연습 중이면 연습을 그만두고 원래 판 결과로, 아니면 진입 화면.</summary>
        void MenuOrCancelPractice()
        {
            if (practice != null && practiceSource != null && state != State.Choosing && state != State.Ended) CancelPractice(); // 연습 결과 화면의 곡 선택은 그대로 진입 화면
            else OpenModeMenu();
        }

        /// <summary>연습을 그만둔다: 원래 판 결과 화면(같은 대전 정보·연습 버튼)으로 돌아간다. 기록은 바뀌지 않는다.</summary>
        public void CancelPractice()
        {
            if (practice == null || practiceSource == null) return;
            clock.Stop();
            hud.HidePause();
            hud.HideCountdown();
            startPending = false;
            noteField.Clear();
            circleField.Clear();
            stage.ResetLights();
            stageCam.ResetView();
            EndPracticeState(forgetSource: false);
            versusRequested = practiceSource.Versus;
            resultSaved = resultShown = true;
            state = State.Ended;
            hud.ShowEnd(practiceSource.Result);
        }

        void EndPracticeState(bool forgetSource)
        {
            practiceMode = false;
            practice = null;
            if (hud != null) hud.SetPractice(null);
            if (forgetSource) practiceSource = null;
        }

        void OnApplicationPause(bool paused)
        {
            if (!paused) return;
            if (state == State.Calibrating) CancelCalibration(); // 측정 중 백그라운드 → 측정 무효
            else Pause(); // 앱이 백그라운드로 가면 자동 일시정지
        }

        /// <summary>QA 신고에 붙는 진행 상황(작고 읽기 쉬운 값만).</summary>
        Dictionary<string, object> QaContext()
        {
            var c = new Dictionary<string, object>
            {
                ["state"] = state.ToString(),
                ["song"] = songId,
                ["title"] = songTitle,
                ["mode"] = style.ToString(),
                ["difficulty"] = difficulty,
                ["chart"] = chartVersion,
                ["inputOffsetMs"] = Mathf.RoundToInt((float)(InputOffset * 1000)),
                ["hitSound"] = hitSoundOn,
                ["screen"] = screenMode.ToString(),
            };
            if (score != null)
            {
                c["songTime"] = System.Math.Round(clock.Now, 2);
                c["score"] = score.DisplayScore;
                c["combo"] = score.Combo;
                c["ghost"] = ghost != null ? ghost.Record.name : "";
            }
            return c;
        }

        void HandleHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (QaReporter.BlocksInput) return; // 신고 창에 글을 쓰는 중(같은 Esc로 재개되지 않게 닫힌 프레임도)
            if (state == State.Choosing)
            {
                if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) SelectStyle(PlayStyle.Lane);
                else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) SelectStyle(PlayStyle.Circle);
                else if (kb.eKey.wasPressedThisFrame) StartFeatured(EntryScreen.Easy);
                else if (kb.hKey.wasPressedThisFrame) StartFeatured(EntryScreen.Hard);
                else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) StartFeatured(difficulty);
                else if (kb.nKey.wasPressedThisFrame) NextSong();
                else if (kb.sKey.wasPressedThisFrame) OpenSettings();
                else if (kb.cKey.wasPressedThisFrame) OpenCharacter();
                return;
            }
            if (state == State.Character)
            {
                if (kb.escapeKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) CloseCharacter();
                else if (kb.leftArrowKey.wasPressedThisFrame) CycleCharacter(-1);
                else if (kb.rightArrowKey.wasPressedThisFrame) CycleCharacter(1);
                else if (kb.tabKey.wasPressedThisFrame) PickPart(outfitPart == OutfitPart.Top ? OutfitPart.Bottom : OutfitPart.Top);
                else if (kb.rKey.wasPressedThisFrame) FrontPreview();
                else
                {
                    var digits = new[] { kb.digit1Key, kb.digit2Key, kb.digit3Key, kb.digit4Key };
                    for (int i = 0; i < digits.Length && i < PlayerLook.Outfits.Length; i++)
                        if (digits[i].wasPressedThisFrame) { PickOutfit(PlayerLook.Outfits[i]); break; }
                }
                return;
            }
            if (state == State.Settings)
            {
                bool result = calibration != null; // 결과 화면
                if (kb.escapeKey.wasPressedThisFrame) { if (result) CancelCalibration(); else CloseSettings(); }
                else if (kb.cKey.wasPressedThisFrame) StartCalibration();
                else if (kb.hKey.wasPressedThisFrame && !result) ToggleHitSound();
                else if ((kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) && result) ApplyCalibration();
                return;
            }
            if (state == State.Calibrating)
            {
                if (kb.escapeKey.wasPressedThisFrame) CancelCalibration();
                return;
            }
            if (kb.escapeKey.wasPressedThisFrame) { if (state == State.Playing || state == State.Countdown) Pause(); else if (state == State.Paused) Resume(); }
            if (kb.mKey.wasPressedThisFrame) { MenuOrCancelPractice(); return; }
            if (state == State.Ended && kb.pKey.wasPressedThisFrame && hud.Result.PracticeOffered) { StartPractice(); return; }
            if (state == State.Ended && kb.fKey.wasPressedThisFrame && hud.Result.FullRunOffered) { StartFullRun(); return; }
            if (kb.rKey.wasPressedThisFrame) Begin();
            if (kb.nKey.wasPressedThisFrame) NextSong();
            if (kb.tKey.wasPressedThisFrame) ToggleScreenMode();
        }
    }
}
