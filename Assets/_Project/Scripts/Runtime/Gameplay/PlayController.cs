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
    /// </summary>
    public sealed class PlayController : MonoBehaviour
    {
        enum State { Playing, Paused, Ended }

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
            hitEffects = new GameObject("HitEffects").AddComponent<HitEffects>();
            hud = new GameObject("Hud").AddComponent<PlayHud>();
            hud.Build(cam);
            hud.PauseRequested += Pause;
            hud.ResumeRequested += Resume;
            hud.RestartRequested += Begin;
            hud.NextSongRequested += NextSong;
            hud.ScreenModeToggled += ToggleScreenMode;

            screenMode = AspectMode.Saved;
            AspectMode.Apply(cam, screenMode);

            picker = new SongPicker(pickSeed != 0 ? pickSeed : (int?)null);
            NextSong();
        }

        void OnDestroy()
        {
            if (clipIsGenerated && clip != null) Destroy(clip);
        }

        /// <summary>목록에서 다른 곡을 무작위로 골라 시작한다.</summary>
        public void NextSong()
        {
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
                sub = $"{difficulty} · {bpm:0.#} BPM · 하이라이트 {SectionSeconds(chart):0}초";
            }
            else
            {
                songId = "demo_click"; songTitle = "클릭 트랙 데모"; bpm = 120; firstBeat = 2.0; beatTimes = null;
                chart = ChartFactory.Demo(bpm, firstBeat);
                clip = ClickTrackAudio.Create(bpm, ChartFactory.DemoBeats, firstBeat);
                clipIsGenerated = true;
                playStart = -leadIn;
                fadeStart = fadeEnd = double.PositiveInfinity;
                sub = $"{difficulty} · 후렴 30초";
            }

            session = new TapJudgeSession(chart, JudgeWindows.Default, missGrace, PlayfieldLayout.TouchTolerance);
            session.Judged += OnJudged;
            score = new ScoreKeeper(chart.Taps.Count);
            best = BestRecordStore.Load(BestRecordStore.KeyOf(songId, difficulty));

            songStart = chart.Sections.Count > 0 ? chart.Sections[0].Start : 0;
            songEnd = chart.EndTime + 0.5;

            noteField.Init(chart);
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
            Debug.Log($"[Play] 시작: {songTitle} ({difficulty}, 노트 {chart.Taps.Count}, {bpm:0.##} BPM, 음원 {playStart:0.00}s부터)");
        }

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
                if (!TryToPlayfieldX(p.ScreenPosition, out float x)) continue; // 플레이필드 밖(일시정지 버튼, 여백)
                double t = clock.RealtimeToSongTime(p.Realtime) - InputOffset;
                if (t < lastPressSongTime) t = lastPressSongTime;
                lastPressSongTime = t;
                session.Press(t, x);
            }

            double now = clock.Now;
            session.Advance(now);
            noteField.Tick(now);
            stage.Tick(BeatPhase(now));
            hud.SetProgress((float)((now - songStart) / (songEnd - songStart)));
            // 곡 중간에서 끊기므로 마지막에 음악을 서서히 줄인다
            if (now > fadeStart) clock.Music.volume = Mathf.Clamp01((float)((fadeEnd - now) / (fadeEnd - fadeStart)));

            if (now > System.Math.Max(songEnd + 0.5, double.IsInfinity(fadeEnd) ? 0 : fadeEnd)) End();
        }

        bool TryToPlayfieldX(Vector2 screenPos, out float x)
        {
            x = 0;
            if (!cam.pixelRect.Contains(screenPos)) return false;
            var world = cam.ScreenToWorldPoint(new Vector3(screenPos.x, screenPos.y, -cam.transform.position.z));
            x = PlayfieldLayout.WorldToNormX(world.x);
            return Mathf.Abs(x) <= 1.05f;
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
            float x = chart.Taps[r.NoteIndex].X;
            noteField.OnJudged(r);
            if (r.IsHit) hitEffects.Spawn(x, r);
            hud.ShowJudgement(r, x);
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
            session.Finish();
            clock.Stop();
            state = State.Ended;

            int display = score.DisplayScore;
            int? previous = best?.score;
            var candidate = new BestRecord
            {
                key = BestRecordStore.KeyOf(songId, difficulty),
                score = display,
                maxCombo = score.MaxCombo,
                cumulative = new List<long>(score.Cumulative).ToArray(),
            };
            bool isNew = BestRecordStore.SaveIfBetter(candidate);
            hud.ShowEnd(display, previous, isNew, score, current != null ? $"{songTitle} · {difficulty}" : "후렴 클리어");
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
            if (kb.escapeKey.wasPressedThisFrame) { if (state == State.Playing) Pause(); else if (state == State.Paused) Resume(); }
            if (kb.rKey.wasPressedThisFrame) Begin();
            if (kb.nKey.wasPressedThisFrame) NextSong();
            if (kb.tKey.wasPressedThisFrame) ToggleScreenMode();
        }
    }
}
