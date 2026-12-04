using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>
    /// 점수 규칙 버전. 원점수(Perfect 1000 / Great 700 / Good 300 / Miss 0), 판정 범위(45/90/130ms),
    /// Miss 확정 유예(0.1초)가 바뀌면 올린다. 기록·고스트는 같은 버전끼리만 비교한다.
    /// (ScoreRulesTests가 현재 값과 이 번호를 함께 고정한다 → 규칙만 바꾸고 번호를 안 올리면 테스트가 실패.)
    /// </summary>
    public static class ScoreRules
    {
        public const int Version = 1;
        public const double MissGrace = 0.1;
    }

    /// <summary>
    /// 채보 버전: 노트 시각(ms 반올림)·위치(0.001 단위)로 만든 지문(FNV-1a 64비트의 앞 8자리 16진수).
    /// 같은 곡·난이도라도 채보가 바뀌면 값이 바뀐다 → 이전 채보 기록이 새 채보 기록과 섞이지 않는다.
    /// </summary>
    public static class ChartVersion
    {
        public static string Of(Chart chart)
        {
            ulong h = 14695981039346656037UL;
            void Mix(long v)
            {
                for (int b = 0; b < 8; b++) { h ^= (byte)(v >> (8 * b)); h *= 1099511628211UL; }
            }
            Mix(chart.Taps.Count);
            foreach (var n in chart.Taps)
            {
                Mix((long)Math.Round(n.Time * 1000.0));
                Mix((long)Math.Round(n.X * 1000.0));
                Mix((long)Math.Round(n.Y * 1000.0));
            }
            if (chart.CircleRule != 1) Mix(1_000_000 + chart.CircleRule);
            // 반복 힌트는 서클 배치를 바꾸므로 지문에 넣는다(힌트가 없는 채보는 이전과 같은 값)
            foreach (var r in chart.Repeats)
            {
                Mix((long)Math.Round(r.From * 1000.0));
                Mix((long)Math.Round(r.To * 1000.0));
                Mix((long)Math.Round(r.Length * 1000.0));
            }
            return (h >> 32).ToString("x8");
        }
    }

    /// <summary>
    /// 고스트(오프라인 상대) 기록: 노트마다 등급과 오차. 플레이어 기록과 저장 장소·형식이 다르다(최고 기록에 섞이지 않음).
    /// 곡·난이도·모드·채보 버전·점수 규칙 버전이 모두 같아야 상대가 된다(Matches).
    /// </summary>
    [Serializable]
    public sealed class GhostRecord
    {
        public string id;
        public string name;
        public bool isSample;       // 미리 만든 연습 상대(사람 기록 아님)
        public string songId;
        public string difficulty;
        public string style;        // "lane" | "circle"
        public string chartVersion;
        public int ruleVersion;
        public int[] grades;        // Grade 값, 노트 순서
        public float[] deltas;      // 초, 히트일 때만 의미

        public bool Matches(string song, string diff, string styleName, string chartVer)
            => song == songId && diff == difficulty && styleName == style && chartVer == chartVersion
               && ruleVersion == ScoreRules.Version && grades != null && deltas != null && grades.Length == deltas.Length;
    }

    /// <summary>재현 가능한 샘플 고스트. 같은 입력(곡·난이도·모드·채보)이면 항상 같은 기록.</summary>
    public static class GhostFactory
    {
        public const string SampleName = "NOVA";

        /// <summary>
        /// 실력 설정: 평균 +10ms 늦게, 표준편차 32ms(그 안에서 판정 범위로 등급). 기본 Miss 5%,
        /// 앞 노트와 0.25초 이내로 붙은 빠른 노트는 Miss 10%. 사람처럼 흔들리되 연습 상대로 이길 수 있는 수준.
        /// </summary>
        public static GhostRecord Sample(Chart chart, string songId, string difficulty, string style, string chartVersion)
        {
            ulong seed = 1469598103934665603UL;
            foreach (char c in $"{songId}|{difficulty}|{style}|{chartVersion}|r{ScoreRules.Version}") { seed ^= c; seed *= 1099511628211UL; }
            var rng = new XorShift(seed);
            int n = chart.Taps.Count;
            var g = new GhostRecord
            {
                id = $"sample_{songId}_{chartVersion}",
                name = SampleName,
                isSample = true,
                songId = songId, difficulty = difficulty, style = style,
                chartVersion = chartVersion, ruleVersion = ScoreRules.Version,
                grades = new int[n], deltas = new float[n],
            };
            var w = JudgeWindows.Default;
            for (int i = 0; i < n; i++)
            {
                bool dense = i > 0 && chart.Taps[i].Time - chart.Taps[i - 1].Time < 0.25;
                double missP = dense ? 0.10 : 0.05;
                if (rng.Next01() < missP) { g.grades[i] = (int)Grade.Miss; g.deltas[i] = 0; continue; }
                double d = 0.010 + 0.032 * rng.Gaussian();
                d = Math.Max(-w.Good + 0.001, Math.Min(w.Good - 0.001, d));
                g.deltas[i] = (float)d;
                g.grades[i] = (int)Judge.GradeOf(d, w);
            }
            return g;
        }

        struct XorShift
        {
            ulong s;
            public XorShift(ulong seed) { s = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }
            public double Next01()
            {
                s ^= s << 13; s ^= s >> 7; s ^= s << 17;
                return (s >> 11) * (1.0 / (1UL << 53));
            }
            public double Gaussian()
            {
                double u1 = Math.Max(1e-12, Next01()), u2 = Next01();
                return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            }
        }
    }

    /// <summary>
    /// 한 판에서의 고스트 점수. 곡 위치로만 정해진다: 고스트의 판정 시각(히트 = 노트 + 오차, Miss = 노트 + 유예 + Good 범위,
    /// 플레이어의 Miss가 확정되는 시각과 같음)이 지난 노트의 원점수 합.
    /// 지금까지 도달한 가장 늦은 곡 위치(높은 물)를 쓰므로 일시정지 재개의 1초 되감기에도 점수가 줄거나 두 번 더해지지 않는다.
    /// 다시 도전하면 Reset.
    /// </summary>
    public sealed class GhostRun
    {
        public GhostRecord Record { get; }
        readonly double[] times;   // 판정 시각 오름차순
        readonly long[] cumRaw;    // 그 시각까지 누적 원점수
        readonly int noteCount;
        double reached = double.NegativeInfinity;
        int passed;

        public GhostRun(GhostRecord record, Chart chart)
        {
            Record = record ?? throw new ArgumentNullException(nameof(record));
            noteCount = chart.Taps.Count;
            if (record.grades.Length != noteCount) throw new ArgumentException("고스트 노트 수가 채보와 다릅니다.");
            var ev = new List<(double t, int pts)>(noteCount);
            double missAt = ScoreRules.MissGrace + JudgeWindows.Default.Good;
            for (int i = 0; i < noteCount; i++)
            {
                var gr = (Grade)record.grades[i];
                double t = chart.Taps[i].Time + (gr == Grade.Miss ? missAt : record.deltas[i]);
                ev.Add((t, ScoreKeeper.PointsOf(gr)));
            }
            ev.Sort((a, b) => a.t.CompareTo(b.t));
            times = new double[noteCount]; cumRaw = new long[noteCount];
            long sum = 0;
            for (int i = 0; i < noteCount; i++) { sum += ev[i].pts; times[i] = ev[i].t; cumRaw[i] = sum; }
            FinalRaw = sum;
        }

        public long FinalRaw { get; }
        public int FinalScore => ScoreKeeper.ToDisplay(FinalRaw, noteCount);
        public double Reached => reached;
        public int JudgedCount => passed;
        public long RawScore => passed == 0 ? 0 : cumRaw[passed - 1];
        public int Score => ScoreKeeper.ToDisplay(RawScore, noteCount);

        /// <summary>곡 위치 갱신. 되감기(더 이른 위치)는 무시한다.</summary>
        public void Advance(double songTime)
        {
            if (songTime <= reached) return;
            reached = songTime;
            while (passed < times.Length && times[passed] <= reached) passed++;
        }

        /// <summary>판이 끝났을 때: 남은 고스트 판정을 모두 반영(플레이어의 Finish와 같은 시점).</summary>
        public void Finish() => Advance(double.PositiveInfinity);

        public void Reset() { reached = double.NegativeInfinity; passed = 0; }

        /// <summary>곡 위치 t 이하에서 가장 늦은 고스트 판정 시각(없으면 −∞). 상태와 무관한 순수 함수(공연자 강조용).</summary>
        public double LastEventAtOrBefore(double t)
        {
            int i = Array.BinarySearch(times, t);
            if (i < 0) i = ~i - 1;
            else while (i + 1 < times.Length && times[i + 1] <= t) i++;
            return i >= 0 ? times[i] : double.NegativeInfinity;
        }

        /// <summary>곡 위치 t에서의 점수(상태와 무관, 검수용).</summary>
        public int ScoreAt(double t)
        {
            int k = 0;
            while (k < times.Length && times[k] <= t) k++;
            return ScoreKeeper.ToDisplay(k == 0 ? 0 : cumRaw[k - 1], noteCount);
        }
    }

    public enum VersusOutcome { Win, Lose, Draw }

    public static class Versus
    {
        public static VersusOutcome Outcome(int player, int ghost) => player > ghost ? VersusOutcome.Win : player < ghost ? VersusOutcome.Lose : VersusOutcome.Draw;

        /// <summary>점수 차 글자: "+12,340 앞섬" / "−3,200 뒤짐" / "동점". 색만이 아니라 글자로도 구분.</summary>
        public static string DiffText(int diff)
            => diff > 0 ? $"+{diff:N0} 앞섬" : diff < 0 ? $"−{-diff:N0} 뒤짐" : "동점";
    }
}
