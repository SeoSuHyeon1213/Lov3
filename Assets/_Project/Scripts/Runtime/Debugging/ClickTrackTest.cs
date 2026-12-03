using System.Collections.Generic;
using System.Text;
using Rhythm.Core;
using Rhythm.Controls;
using Rhythm.Timing;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Rhythm.Debugging
{
    /// <summary>
    /// M0 검증 장면: 클릭 트랙에 맞춰 누르면 판정과 오차를 표시하고 로그로 남긴다.
    /// 목표 프레임률을 바꿔 가며 같은 감각으로 쳤을 때 오차 분포가 달라지지 않는지 확인한다.
    ///
    /// 조작: Space/F/J/마우스/터치 = 누름, R = 다시 시작, 1/2/3/4 = 30/60/120/제한 없음 fps
    /// </summary>
    public sealed class ClickTrackTest : MonoBehaviour
    {
        [SerializeField] SongClock clock;
        [SerializeField] PressInput input;

        [Header("클릭 트랙")]
        [SerializeField] double bpm = 120;
        [SerializeField] int beats = 32;
        [SerializeField] double firstBeat = 2.0;
        [SerializeField] double leadIn = 0.5;

        [Header("판정")]
        [Tooltip("입력 지연 보정(초). 양수면 입력이 늦게 인식되는 기기. M1 캘리브레이션에서 채운다.")]
        public double InputOffset;
        [SerializeField] double missGrace = 0.1;

        static readonly int[] FrameRates = { 30, 60, 120, -1 };

        readonly List<PressInput.Press> presses = new List<PressInput.Press>();
        readonly List<JudgeRecord> recent = new List<JudgeRecord>();

        Chart chart;
        TapJudgeSession session;
        AudioClip clip;
        bool running;
        double lastPressSongTime;
        JudgeRecord? lastRecord;
        float lastRecordShownAt;
        float fpsSmoothed;
        string summary;

        void Start()
        {
            QualitySettings.vSyncCount = 0; // targetFrameRate가 적용되도록
            SetFrameRate(60);
            Begin();
        }

        void OnDestroy()
        {
            if (clip != null) Destroy(clip);
        }

        public void Begin()
        {
            if (clip != null) Destroy(clip);
            chart = ChartFactory.ClickTrack(bpm, beats, firstBeat);
            clip = ClickTrackAudio.Create(bpm, beats, firstBeat);

            session = new TapJudgeSession(chart, JudgeWindows.Default, missGrace);
            session.Judged += OnJudged;

            recent.Clear();
            lastRecord = null;
            summary = null;
            lastPressSongTime = double.NegativeInfinity;
            input.Clear();

            clock.Play(clip, leadIn);
            running = true;
            Debug.Log($"[M0] 시작: {bpm}bpm × {beats}박, 목표 fps {Application.targetFrameRate}, " +
                      $"DSP 버퍼 {AudioSettings.GetConfiguration().dspBufferSize}, 샘플레이트 {AudioSettings.outputSampleRate}");
        }

        void Update()
        {
            fpsSmoothed = Mathf.Lerp(fpsSmoothed, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-5f), 0.1f);
            HandleHotkeys();

            presses.Clear();
            input.Drain(presses);
            if (!running) return;

            foreach (var p in presses)
            {
                double t = clock.RealtimeToSongTime(p.Realtime) - InputOffset;
                // 프레임 경계를 넘어 순서가 뒤바뀐 드문 경우를 대비
                if (t < lastPressSongTime) t = lastPressSongTime;
                lastPressSongTime = t;
                session.Press(t);
            }

            double now = clock.Now;
            session.Advance(now);

            if (now > chart.EndTime + 1.0)
            {
                session.Finish();
                running = false;
                var s = TimingStats.From(session.History);
                summary = $"끝 | 히트 {s.Hits}/{session.NoteCount}, Miss {s.Misses}, 빈 입력 {session.StrayPresses} | " +
                          $"평균 {s.MeanDelta * 1000:+0.0;-0.0}ms, 표준편차 {s.StdDev * 1000:0.0}ms | 빠름 {s.Early} / 늦음 {s.Late}";
                Debug.Log($"[M0] {summary} (목표 fps {Application.targetFrameRate})");
            }
        }

        void HandleHotkeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.rKey.wasPressedThisFrame) Begin();
            if (kb.digit1Key.wasPressedThisFrame) SetFrameRate(FrameRates[0]);
            if (kb.digit2Key.wasPressedThisFrame) SetFrameRate(FrameRates[1]);
            if (kb.digit3Key.wasPressedThisFrame) SetFrameRate(FrameRates[2]);
            if (kb.digit4Key.wasPressedThisFrame) SetFrameRate(FrameRates[3]);
        }

        static void SetFrameRate(int fps)
        {
            Application.targetFrameRate = fps;
            Debug.Log($"[M0] 목표 fps = {(fps < 0 ? "제한 없음" : fps.ToString())}");
        }

        void OnJudged(JudgeRecord r)
        {
            lastRecord = r;
            lastRecordShownAt = Time.unscaledTime;
            recent.Add(r);
            if (recent.Count > 8) recent.RemoveAt(0);
            Debug.Log($"[M0] {r}");
        }

        // ---------- 디버그 표시 (IMGUI) ----------

        GUIStyle big, mid, small;

        void OnGUI()
        {
            float scale = Screen.height / 720f;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float w = Screen.width / scale;

            if (big == null)
            {
                big = new GUIStyle(GUI.skin.label) { fontSize = 64, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                mid = new GUIStyle(GUI.skin.label) { fontSize = 26 };
                small = new GUIStyle(GUI.skin.label) { fontSize = 20 };
            }

            double now = clock != null && clock.IsScheduled ? clock.Now : 0;

            // 박 표시: 박 직후 0.1초 동안 사각형이 밝아진다
            double spb = 60.0 / bpm;
            double sinceFirst = now - firstBeat;
            int beatIndex = (int)System.Math.Floor(sinceFirst / spb);
            double phase = sinceFirst - beatIndex * spb;
            bool flash = running && sinceFirst >= 0 && beatIndex < beats && phase < 0.1;
            var prev = GUI.color;
            GUI.color = flash ? (beatIndex % 4 == 0 ? new Color(1f, 0.4f, 0.6f) : Color.white) : new Color(1, 1, 1, 0.15f);
            GUI.DrawTexture(new Rect(w / 2 - 60, 140, 120, 120), Texture2D.whiteTexture);
            GUI.color = prev;

            // 마지막 판정
            if (lastRecord.HasValue && Time.unscaledTime - lastRecordShownAt < 0.6f)
            {
                var r = lastRecord.Value;
                string text = r.IsHit
                    ? $"{r.Grade}\n<size=30>{(r.IsEarly ? "빠름" : r.IsLate ? "늦음" : "정확")} {r.Delta * 1000:+0;-0;0}ms</size>"
                    : "Miss";
                big.richText = true;
                GUI.Label(new Rect(0, 280, w, 160), text, big);
            }

            var sb = new StringBuilder();
            sb.AppendLine($"곡 시간 {now:0.000}s   fps {fpsSmoothed:0} (목표 {(Application.targetFrameRate < 0 ? "∞" : Application.targetFrameRate.ToString())})");
            if (session != null)
            {
                var s = TimingStats.From(session.History);
                sb.AppendLine($"히트 {s.Hits}  Miss {s.Misses}  빈 입력 {session.StrayPresses}   평균 {s.MeanDelta * 1000:+0.0;-0.0}ms  σ {s.StdDev * 1000:0.0}ms");
            }
            GUI.Label(new Rect(20, 16, w - 40, 80), sb.ToString(), mid);

            var log = new StringBuilder();
            for (int i = recent.Count - 1; i >= 0; i--) log.AppendLine(recent[i].ToString());
            GUI.Label(new Rect(20, 460, 420, 240), log.ToString(), small);

            if (summary != null) GUI.Label(new Rect(20, 96, w - 40, 40), summary, small);

            // 터치 기기용 버튼 (재생 중에는 숨겨서 판정에 끼어들지 않게 한다)
            if (!running)
            {
                float x = w - 220;
                if (GUI.Button(new Rect(x, 460, 200, 56), "다시 (R)")) Begin();
                for (int i = 0; i < FrameRates.Length; i++)
                {
                    string label = FrameRates[i] < 0 ? "fps ∞ (4)" : $"fps {FrameRates[i]} ({i + 1})";
                    if (GUI.Button(new Rect(x, 524 + i * 44, 200, 40), label)) SetFrameRate(FrameRates[i]);
                }
            }
            else
            {
                GUI.Label(new Rect(w - 420, 660, 400, 40), "Space/F/J/클릭/터치  R 다시  1~4 fps", small);
            }
        }
    }
}
