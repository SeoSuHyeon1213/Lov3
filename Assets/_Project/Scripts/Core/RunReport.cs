using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>
    /// 한 판의 결과 분석(결과 화면용). 판정 규칙과 점수에는 영향을 주지 않는다.
    /// - 빠름·늦음 분포: 히트한 노트만. ms로 반올림해 0이면 "정확"(방향 없음).
    /// - 가장 많이 놓친 구간: Miss 노트 시각을 WindowSeconds 길이 창으로 훑어 Miss가 가장 많은 창(같으면 이른 쪽).
    /// 표본이 없으면(히트 0 / Miss 0) 해당 값은 비어 있다.
    /// </summary>
    public sealed class RunReport
    {
        public const double HistogramHalf = 0.130;   // Good 판정 범위
        public const int HistogramBins = 13;          // 20ms 칸, 가운데 칸 = −10~+10ms

        public readonly struct MissWindow
        {
            public readonly double Start, End;  // 창 안 첫·마지막 Miss 노트 시각(곡 시간)
            public readonly int Misses;
            public readonly int Notes;           // 같은 시간대의 전체 노트 수
            public readonly string Section;      // Start가 속한 구간 이름(없으면 "")
            public MissWindow(double start, double end, int misses, int notes, string section)
            { Start = start; End = end; Misses = misses; Notes = notes; Section = section; }
        }

        public int Hits { get; private set; }
        public int Misses { get; private set; }
        public int Early { get; private set; }
        public int Late { get; private set; }
        public int Exact { get; private set; }
        /// <summary>히트 오차 평균·중앙값(초). 히트가 없으면 NaN.</summary>
        public double MeanDelta { get; private set; } = double.NaN;
        public double MedianDelta { get; private set; } = double.NaN;
        public int[] Histogram { get; } = new int[HistogramBins];
        public MissWindow? MostMissed { get; private set; }
        /// <summary>Miss 노트 시각(곡 시간, 정렬됨). 결과 화면의 놓친 위치 표시용.</summary>
        public IReadOnlyList<double> MissTimes => missTimes;

        public bool HasTimingSample => Hits > 0;

        readonly List<double> missTimes = new List<double>();

        public static RunReport From(Chart chart, IEnumerable<JudgeRecord> records, double windowSeconds = 4.0)
        {
            var r = new RunReport();
            var deltas = new List<double>();
            foreach (var j in records)
            {
                if (!j.IsHit)
                {
                    r.Misses++;
                    if (j.NoteIndex >= 0 && j.NoteIndex < chart.Taps.Count) r.missTimes.Add(chart.Taps[j.NoteIndex].Time);
                    continue;
                }
                r.Hits++;
                deltas.Add(j.Delta);
                long ms = (long)Math.Round(j.Delta * 1000, MidpointRounding.AwayFromZero);
                if (ms < 0) r.Early++; else if (ms > 0) r.Late++; else r.Exact++;
                int bin = (int)Math.Floor((j.Delta + HistogramHalf) / (2 * HistogramHalf) * HistogramBins);
                r.Histogram[Math.Max(0, Math.Min(HistogramBins - 1, bin))]++;
            }
            if (deltas.Count > 0)
            {
                double sum = 0; foreach (var d in deltas) sum += d;
                r.MeanDelta = sum / deltas.Count;
                deltas.Sort();
                int n = deltas.Count;
                r.MedianDelta = n % 2 == 1 ? deltas[n / 2] : (deltas[n / 2 - 1] + deltas[n / 2]) / 2;
            }
            r.missTimes.Sort();
            r.MostMissed = FindWindow(chart, r.missTimes, windowSeconds);
            return r;
        }

        static MissWindow? FindWindow(Chart chart, List<double> miss, double w)
        {
            if (miss.Count == 0) return null;
            int bestI = 0, bestJ = 0, j = 0;
            for (int i = 0; i < miss.Count; i++)
            {
                if (j < i) j = i;
                while (j + 1 < miss.Count && miss[j + 1] - miss[i] <= w + 1e-9) j++;
                if (j - i > bestJ - bestI) { bestI = i; bestJ = j; }
            }
            double start = miss[bestI], end = miss[bestJ];
            int notes = 0;
            foreach (var t in chart.Taps) if (t.Time >= start - 1e-9 && t.Time <= end + 1e-9) notes++;
            string section = "";
            foreach (var s in chart.Sections) if (start >= s.Start - 1e-9 && start < s.End - 1e-9) { section = s.Name; break; }
            return new MissWindow(start, end, bestJ - bestI + 1, notes, section);
        }
    }

    /// <summary>판정 글자·결과 문구. ms로 반올림해 0이면 방향(빠름/늦음)을 붙이지 않는다.</summary>
    public static class JudgeText
    {
        /// <summary>-1 빠름, 0 정확, +1 늦음 (ms 반올림 기준).</summary>
        public static int Direction(double deltaSeconds)
        {
            long ms = (long)Math.Round(deltaSeconds * 1000, MidpointRounding.AwayFromZero);
            return ms < 0 ? -1 : ms > 0 ? 1 : 0;
        }

        /// <summary>"빠름 −23ms" / "늦음 +31ms" / "0ms"</summary>
        public static string Delta(double deltaSeconds)
        {
            long ms = (long)Math.Round(deltaSeconds * 1000, MidpointRounding.AwayFromZero);
            if (ms < 0) return $"빠름 −{-ms}ms";
            if (ms > 0) return $"늦음 +{ms}ms";
            return "0ms";
        }

        /// <summary>"+18ms" / "−7ms" / "0ms"</summary>
        public static string Signed(double deltaSeconds)
        {
            long ms = (long)Math.Round(deltaSeconds * 1000, MidpointRounding.AwayFromZero);
            return ms > 0 ? $"+{ms}ms" : ms < 0 ? $"−{-ms}ms" : "0ms";
        }
    }
}
