using System.Collections.Generic;
using Rhythm.Controls;
using Rhythm.Core;
using Rhythm.Save;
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
    /// </summary>
    public sealed class PlayController : MonoBehaviour
    {
        enum State { Choosing, Playing, Paused, Ended }

        [SerializeField] SongClock clock;
        [SerializeField] PressInput input;
        [SerializeField] Camera cam;

        [Header("곡: 목록에서 무작위로 고른다. 목록이 비었으면 클릭 트랙 데모.")]
        [SerializeField] SongLibrary library;
        [SerializeField] string difficulty = "어려움";
        [Tooltip("0이 아니면 곡 선택 순서를 고정한다(테스트용).")]
        [SerializeField] int pickSeed;
        [SerializeField] double leadIn = 0.5;

        string songId = "demo_click";
        string songTitle = "클릭 트랙 데모";
        double bpm = 120;
        double firstBeat = 2.0;
        SongLibrary.Entry current;
        double[] beatTimes;
        SongPicker picker;
        bool clipIsGenerated;
        double fadeStart = double.PositiveInfinity, fadeEnd = double.PositiveInfinity;

        [Header("판정")]
        [Tooltip("입력 지연 보정(초). M1 캘리브레이션에서 채운다.")]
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
        BestRecord best;
        AudioClip clip;
        State state;
        ScreenMode screenMode;
        double lastPressSongTime;
        double songStart, songEnd;

        readonly List<PressInput.Press> presses = new List<PressInput.Press>();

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
            hud.StyleChosen += ChooseStyle;

            screenMode = AspectMode.Saved;
            AspectMode.Apply(cam, screenMode);

            picker = new SongPicker(pickSeed != 0 ? pickSeed : (int?)null);
            style = PlayStyles.Saved;
            stage.SetStyle(style);
            current = picker.Pick(library != null ? library.Playable() : new List<SongLibrary.Entry>(), e => e.id, null);
            hud.SetScore(0, 0, null, hasBest: false);
            OpenModeMenu(); // 처음에는 모드부터 고른다(마지막에 고른 모드가 강조됨)
        }

        /// <summary>모드 선택 화면을 연다. 플레이 중이었다면 멈춘다(고르면 같은 곡을 처음부터).</summary>
        public void OpenModeMenu()
        {
            if (state == State.Playing || state == State.Paused) clock.Stop();
            hud.HidePause();
            state = State.Choosing;
            hud.ShowModeMenu(style);
        }

        /// <summary>모드를 정하고 현재 곡을 처음부터 시작한다.</summary>
        public void ChooseStyle(PlayStyle s)
        {
            style = s;
            PlayStyles.Saved = s;
            stage.SetStyle(s);
            hud.HideModeMenu();
            Begin();
        }

        void OnDestroy()
        {
            if (clipIsGenerated && clip != null) Destroy(clip);
        }

        /// <summary>목록에서 다른 곡을 무작위로 골라 시작한다.</summary>
        public void NextSong()
        {
            if (state == State.Choosing) return;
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
                sub = $"{PlayStyles.NameOf(style)} · {difficulty} · {bpm:0.#} BPM · 하이라이트 {SectionSeconds(chart):0}초";
            }
            else
            {
                songId = "demo_click"; songTitle = "클릭 트랙 데모"; bpm = 120; firstBeat = 2.0; beatTimes = null;
                chart = ChartFactory.Demo(bpm, firstBeat);
                clip = ClickTrackAudio.Create(bpm, ChartFactory.DemoBeats, firstBeat);
                clipIsGenerated = true;
                playStart = -leadIn;
                fadeStart = fadeEnd = double.PositiveInfinity;
                sub = $"{PlayStyles.NameOf(style)} · {difficulty} · 후렴 30초";
            }

            if (style == PlayStyle.Circle)
                chart = CirclePattern.Layout(chart, songId, CircleLayout.MaxX, CircleLayout.MaxY);
            float tolerance = style == PlayStyle.Circle ? CircleLayout.TouchTolerance : PlayfieldLayout.TouchTolerance;
            session = new TapJudgeSession(chart, JudgeWindows.Default, missGrace, tolerance);
            session.Judged += OnJudged;
            score = new ScoreKeeper(chart.Taps.Count);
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

            presses.Clear();
            input.Drain(presses);
            if (state != State.Playing) return;

            foreach (var p in presses)
            {
                if (!TryToPlayfield(p.ScreenPosition, out Vector2 pos)) continue; // 플레이필드 밖(일시정지 버튼, 여백)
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
            if (state == State.Ended) return; // 끝낼 때 남은 노트의 Miss는 점수에만 반영(결과 화면을 가리지 않게)
            if (style == PlayStyle.Circle)
            {
                circleField.OnJudged(r);
                var world = circleField.WorldOf(r.NoteIndex);
                if (r.IsHit) hitEffects.Spawn(world, r, round: true);
                hud.ShowJudgementAt(r, world + new Vector2(0, -(CircleLayout.Radius + 0.4f))); // 원 바로 아래: 다음 원을 덜 가리도록
            }
            else
            {
                float x = chart.Taps[r.NoteIndex].X;
                noteField.OnJudged(r);
                if (r.IsHit) hitEffects.Spawn(x, r);
                hud.ShowJudgement(r, x);
            }
            hud.SetScore(score.DisplayScore, score.Combo, score.PaceAgainst(best?.cumulative), best != null);

            // 후렴 중 콤보가 이어지면 관객이 달아오른다(구간 성과 반영은 결과 화면 단계에서)
            stage.Excitement = Mathf.Clamp01(score.Combo / 30f);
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

            int display = score.DisplayScore;
            int? previous = best?.score;
            var candidate = new BestRecord
            {
                key = RecordKey,
                score = display,
                maxCombo = score.MaxCombo,
                cumulative = new List<long>(score.Cumulative).ToArray(),
            };
            bool isNew = BestRecordStore.SaveIfBetter(candidate);
            hud.ShowEnd(display, previous, isNew, score, current != null ? $"{songTitle} · {PlayStyles.NameOf(style)} · {difficulty}" : $"후렴 클리어 · {PlayStyles.NameOf(style)}");
            Debug.Log($"[Play] 끝: {display:N0}점 (이전 최고 {previous?.ToString("N0") ?? "없음"}), " +
                      $"P{score.CountOf(Grade.Perfect)} G{score.CountOf(Grade.Great)} g{score.CountOf(Grade.Good)} M{score.CountOf(Grade.Miss)}, " +
                      $"빈 입력 {session.StrayPresses}, 화면 {screenMode}");
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) Pause(); // 앱이 백그라운드로 가면 자동 일시정지
        }

        void HandleHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (state == State.Choosing)
            {
                if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) ChooseStyle(PlayStyle.Lane);
                else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) ChooseStyle(PlayStyle.Circle);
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
