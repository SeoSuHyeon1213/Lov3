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
        enum State { Choosing, Playing, Paused, Ended, Settings, Calibrating }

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

        void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Mathf.Max(60, Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value));

            stage = new GameObject("Stage").AddComponent<StageView>();
            stage.Build(cam);
            noteField = new GameObject("Notes").AddComponent<NoteField>();
            circleField = new GameObject("Circles").AddComponent<CircleField>();
            hitEffects = new GameObject("HitEffects").AddComponent<HitEffects>();
            hud = new GameObject("Hud").AddComponent<PlayHud>();
            hud.Build(cam);
            hud.PauseRequested += Pause;
            hud.ResumeRequested += Resume;
            hud.RestartRequested += Begin;
            hud.NextSongRequested += NextSong;
            hud.ScreenModeToggled += ToggleScreenMode;
            hud.ModeMenuRequested += OpenModeMenu;
            hud.StyleChosen += SelectStyle;
            hud.DifficultyChosen += StartFeatured;
            hud.SettingsRequested += OpenSettings;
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
                if (state == State.Playing) Pause();
                else if (state == State.Calibrating) CancelCalibration();
            };

            OpenModeMenu(); // 처음에는 진입 화면(대표곡 카드, 마지막 모드·난이도가 선택된 상태)
        }

        /// <summary>진입 화면(대표곡 카드)을 연다. 플레이 중이었다면 멈춘다.</summary>
        public void OpenModeMenu()
        {
            if (state == State.Playing || state == State.Paused || state == State.Calibrating) clock.Stop();
            hud.HidePause();
            hud.Settings.Hide();
            noteField.Clear();
            circleField.Clear();
            stage.ResetLights();
            state = State.Choosing;
            hud.ShowEntry(EntryInfo());
        }

        EntryScreen.Info EntryInfo()
        {
            string Best(string diff)
            {
                if (featured == null) return "—";
                var b = BestRecordStore.Load(BestRecordStore.KeyOf(featured.id, diff) + PlayStyles.RecordSuffix(style));
                return b != null ? b.score.ToString("N0") : "—";
            }
            string meta = "클릭 트랙 데모";
            if (featured != null)
            {
                var f = featured.Chart;
                double len = f.sections != null && f.sections.Length > 0 ? f.sections[f.sections.Length - 1].end - f.sections[0].start : 0;
                meta = $"{f.bpm:0.#} BPM · 하이라이트 {len:0}초 · 쉬움 {f.ToChart(EntryScreen.Easy).Taps.Count} / 어려움 {f.ToChart(EntryScreen.Hard).Taps.Count}노트";
            }
            return new EntryScreen.Info
            {
                Title = featured != null ? featured.title : "클릭 트랙",
                Meta = meta,
                Style = style,
                Difficulty = difficulty,
                BestEasy = Best(EntryScreen.Easy),
                BestHard = Best(EntryScreen.Hard),
                SettingsSummary = $"설정 · 싱크 {PlaySettings.Format(PlaySettings.InputOffsetMs)} · 효과음 {(hitSoundOn ? "켜짐" : "꺼짐")}",
            };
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
            Begin();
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
            if (state == State.Settings || state == State.Calibrating) return;
            var list = library != null ? library.Playable() : new List<SongLibrary.Entry>();
            current = picker.Pick(list, e => e.id, current?.id);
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

            if (style == PlayStyle.Circle)
                chart = CirclePattern.Layout(chart, songId, CircleLayout.MaxX, CircleLayout.MaxY);
            float tolerance = style == PlayStyle.Circle ? CircleLayout.TouchTolerance : PlayfieldLayout.TouchTolerance;
            session = new TapJudgeSession(chart, JudgeWindows.Default, missGrace, tolerance);
            session.Judged += OnJudged;
            score = new ScoreKeeper(chart.Taps.Count);
            records.Clear();
            best = BestRecordStore.Load(RecordKey);

            songStart = chart.Sections.Count > 0 ? chart.Sections[0].Start : 0;
            songEnd = chart.EndTime + 0.5;

            if (style == PlayStyle.Circle) { noteField.Clear(); circleField.Init(chart); }
            else { circleField.Clear(); noteField.Init(chart); }
            hud.ResetForPlay();
            hud.SetSong(songTitle, sub);
            hud.SetSections(chart.Sections, songStart, songEnd);
            hud.SetScore(0, 0, null, best != null);

            lastPressSongTime = double.NegativeInfinity;
            syntheticRun = false;
            input.Clear();
            clock.Music.volume = 1f;
            if (playStart < 0) clock.Play(clip, -playStart);
            else clock.PlayFrom(clip, playStart, delay: 0.2);
            state = State.Playing;
            Debug.Log($"[Play] 시작: {songTitle} ({PlayStyles.NameOf(style)}, {difficulty}, 노트 {chart.Taps.Count}, {bpm:0.##} BPM, 음원 {playStart:0.00}s부터)");
        }

        string RecordKey => BestRecordStore.KeyOf(songId, difficulty) + PlayStyles.RecordSuffix(style);

        static double SectionSeconds(Chart c)
            => c.Sections.Count == 0 ? 0 : c.Sections[c.Sections.Count - 1].End - c.Sections[0].Start;

        void Update()
        {
            HandleHotkeys();
            // 신고 단추는 플레이·싱크 측정 중에는 숨긴다(입력 영역과 겹치지 않게)
            qa.ButtonVisible = state != State.Playing && state != State.Calibrating;

            presses.Clear();
            input.Drain(presses);
            if (state == State.Calibrating) { TickCalibration(); return; }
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
            session.Advance(now);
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

        bool InChorus(double t)
        {
            if (chart == null) return false;
            foreach (var s in chart.Sections) if (s.IsChorus && t >= s.Start && t < s.End) return true;
            return false;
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
            if (state == State.Ended) return; // 끝낼 때 남은 노트의 Miss는 점수에만 반영(결과 화면을 가리지 않게)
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
            if (state != State.Playing) return;
            clock.Pause();
            state = State.Paused;
            hud.ShowPause(screenMode);
        }

        void Resume()
        {
            if (state != State.Paused) return;
            hud.HidePause();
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

        void End()
        {
            state = State.Ended;
            session.Finish();
            clock.Stop();
            stage.ResetLights(); // 결과 화면 뒤에서 후렴 조명이 남지 않게

            int display = score.DisplayScore;
            int? previous = best?.score;
            var candidate = new BestRecord
            {
                key = RecordKey,
                score = display,
                maxCombo = score.MaxCombo,
                cumulative = new List<long>(score.Cumulative).ToArray(),
            };
            // 코드가 넣은 입력이 섞인 판(자동 검수)은 개인 최고 기록을 건드리지 않는다
            LastRunSkippedRecord = syntheticRun;
            bool isNew = !syntheticRun && BestRecordStore.SaveIfBetter(candidate);
            hud.ShowEnd(new ResultScreen.Info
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
                SongStart = songStart, SongEnd = chart.EndTime,
            });
            Debug.Log($"[Play] 끝: {display:N0}점 (이전 최고 {previous?.ToString("N0") ?? "없음"}), " +
                      $"P{score.CountOf(Grade.Perfect)} G{score.CountOf(Grade.Great)} g{score.CountOf(Grade.Good)} M{score.CountOf(Grade.Miss)}, " +
                      $"빈 입력 {session.StrayPresses}, 화면 {screenMode}, 입력 오프셋 {PlaySettings.Format(PlaySettings.InputOffsetMs)}" +
                      (syntheticRun ? ", 테스트 입력이라 기록 저장 안 함" : ""));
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
                ["inputOffsetMs"] = Mathf.RoundToInt((float)(InputOffset * 1000)),
                ["hitSound"] = hitSoundOn,
                ["screen"] = screenMode.ToString(),
            };
            if (score != null)
            {
                c["songTime"] = System.Math.Round(clock.Now, 2);
                c["score"] = score.DisplayScore;
                c["combo"] = score.Combo;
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
            if (kb.escapeKey.wasPressedThisFrame) { if (state == State.Playing) Pause(); else if (state == State.Paused) Resume(); }
            if (kb.mKey.wasPressedThisFrame) { OpenModeMenu(); return; }
            if (kb.rKey.wasPressedThisFrame) Begin();
            if (kb.nKey.wasPressedThisFrame) NextSong();
            if (kb.tKey.wasPressedThisFrame) ToggleScreenMode();
        }
    }
}
