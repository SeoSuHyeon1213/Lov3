using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>
    /// 한 판의 탭 판정 상태. 프레임과 무관하게 동작하도록 설계했다.
    ///
    /// - 입력은 "언제 처리됐는지"가 아니라 "언제 눌렸는지"(곡 시간)로 판정한다.
    /// - Advance(now)는 어떤 입력으로도 더 이상 칠 수 없는 노트만 Miss 처리한다.
    ///   입력 이벤트는 실제 발생보다 늦게(다음 프레임 등) 전달될 수 있으므로
    ///   missGrace만큼 여유를 두고 Miss를 확정한다.
    ///
    /// 전제: 입력은 발생 순서대로 전달되고, 전달 지연은 missGrace 이하이다.
    /// 이 전제 아래에서는 프레임 길이와 상관없이 같은 입력이면 같은 결과가 나온다.
    /// </summary>
    public sealed class TapJudgeSession
    {
        readonly IReadOnlyList<TapNote> notes;
        readonly JudgeWindows windows;
        readonly double missGrace;
        readonly JudgeRecord?[] results;
        readonly List<JudgeRecord> history = new List<JudgeRecord>();

        int firstPending;            // 이 인덱스 앞의 노트는 모두 판정 완료
        double lastPressTime = double.NegativeInfinity;

        /// <summary>판정이 확정될 때마다 호출된다 (히트와 Miss 모두).</summary>
        public event Action<JudgeRecord> Judged;

        /// <summary>어떤 노트의 판정 범위에도 들지 않은 입력 수.</summary>
        public int StrayPresses { get; private set; }

        /// <summary>확정된 순서대로의 판정 기록.</summary>
        public IReadOnlyList<JudgeRecord> History => history;

        public bool IsComplete => firstPending >= notes.Count;
        public int NoteCount => notes.Count;

        /// <param name="positionTolerance">
        /// 입력 위치와 노트 위치(X, -1 ~ 1)의 허용 거리. 위치 없는 Press(t)에는 적용되지 않는다.
        /// </param>
        public TapJudgeSession(Chart chart, JudgeWindows windows, double missGrace = 0.1,
                               float positionTolerance = float.PositiveInfinity)
        {
            if (chart == null) throw new ArgumentNullException(nameof(chart));
            if (missGrace < 0) throw new ArgumentOutOfRangeException(nameof(missGrace));
            if (!(positionTolerance > 0)) throw new ArgumentOutOfRangeException(nameof(positionTolerance));
            notes = chart.Taps;
            this.windows = windows;
            this.missGrace = missGrace;
            this.positionTolerance = positionTolerance;
            results = new JudgeRecord?[notes.Count];
        }

        readonly float positionTolerance;

        /// <summary>
        /// 곡 시간 t에 눌린 입력을 판정한다. 범위 안의 판정되지 않은 노트 중 가장 이른 노트를 친다.
        /// 맞은 노트가 없으면 null. (위치는 보지 않는다 — 검증용 클릭 트랙에서 사용)
        /// </summary>
        public JudgeRecord? Press(double t) => PressInternal(t, 0f, 0f, 0);

        /// <summary>
        /// 곡 시간 t, 플레이필드 위치 x(-1 ~ 1)에 눌린 입력을 판정한다.
        /// 시간 범위 안이면서 위치 허용 거리 안에 있는 노트 중 가장 이른 노트를 친다.
        /// </summary>
        public JudgeRecord? Press(double t, float x) => PressInternal(t, x, 0f, 1);

        /// <summary>
        /// 서클 모드용: 곡 시간 t, 위치 (x, y)에 눌린 입력을 판정한다.
        /// 노트 중심과의 거리(같은 단위)가 허용 거리 안인 노트 중 가장 이른 노트를 친다.
        /// </summary>
        public JudgeRecord? Press(double t, float x, float y) => PressInternal(t, x, y, 2);

        /// <param name="dims">0: 위치 무시, 1: X만, 2: X·Y 거리</param>
        JudgeRecord? PressInternal(double t, float x, float y, int dims)
        {
            if (t < lastPressTime)
                throw new ArgumentException($"입력은 시간순이어야 합니다. ({t} < {lastPressTime})", nameof(t));
            lastPressTime = t;

            // 이 입력보다 이른 입력은 더 없으므로, 이 시각에 이미 범위를 지난 노트는 Miss로 확정한다.
            SweepMisses(t - windows.Good);

            for (int i = firstPending; i < notes.Count; i++)
            {
                if (results[i].HasValue) continue;
                double delta = t - notes[i].Time;
                if (delta > windows.Good) continue;     // 이미 지난 노트 (SweepMisses 이후엔 거의 없음)
                if (delta < -windows.Good) break;       // 아직 먼 노트, 뒤쪽은 더 멀다
                if (dims == 1 && Math.Abs(notes[i].X - x) > positionTolerance) continue;
                if (dims == 2)
                {
                    double dx = notes[i].X - x, dy = notes[i].Y - y;
                    if (dx * dx + dy * dy > (double)positionTolerance * positionTolerance) continue;
                }
                var rec = new JudgeRecord(i, Judge.GradeOf(delta, windows), delta);
                Commit(rec);
                return rec;
            }

            StrayPresses++;
            return null;
        }

        /// <summary>현재 곡 시간까지 진행. 더 이상 칠 수 없는 노트를 Miss로 확정한다.</summary>
        public void Advance(double now) => SweepMisses(now - missGrace - windows.Good);

        /// <summary>곡이 끝났을 때 남은 노트를 모두 Miss로 확정한다.</summary>
        public void Finish() => SweepMisses(double.PositiveInfinity);

        /// <summary>노트 순서대로의 결과. 판정되지 않은 노트가 있으면 예외.</summary>
        public JudgeRecord[] ResultsByNote()
        {
            var arr = new JudgeRecord[notes.Count];
            for (int i = 0; i < arr.Length; i++)
            {
                if (!results[i].HasValue) throw new InvalidOperationException($"노트 #{i}가 아직 판정되지 않았습니다.");
                arr[i] = results[i].Value;
            }
            return arr;
        }

        /// <summary>노트 시각이 limit보다 이른 미판정 노트를 Miss로 확정.</summary>
        void SweepMisses(double limit)
        {
            for (int i = firstPending; i < notes.Count && notes[i].Time < limit; i++)
                if (!results[i].HasValue) Commit(new JudgeRecord(i, Grade.Miss, 0));
            AdvanceFirstPending();
        }

        void Commit(JudgeRecord rec)
        {
            results[rec.NoteIndex] = rec;
            history.Add(rec);
            AdvanceFirstPending();
            Judged?.Invoke(rec);
        }

        void AdvanceFirstPending()
        {
            while (firstPending < notes.Count && results[firstPending].HasValue) firstPending++;
        }
    }
}
