using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>
    /// 히트한 노트의 입력 오차 통계. 평균은 "평소 얼마나 빠르게/늦게 치는지"(싱크 보정 후보값),
    /// 표준편차는 "얼마나 일정하게 치는지"를 나타낸다.
    /// </summary>
    public readonly struct TimingStats
    {
        public readonly int Hits;
        public readonly int Misses;
        public readonly int Early;
        public readonly int Late;
        public readonly double MeanDelta;   // 초
        public readonly double StdDev;      // 초

        TimingStats(int hits, int misses, int early, int late, double mean, double std)
        {
            Hits = hits; Misses = misses; Early = early; Late = late; MeanDelta = mean; StdDev = std;
        }

        public static TimingStats From(IEnumerable<JudgeRecord> records)
        {
            int hits = 0, misses = 0, early = 0, late = 0;
            double sum = 0, sumSq = 0;
            foreach (var r in records)
            {
                if (!r.IsHit) { misses++; continue; }
                hits++;
                if (r.IsEarly) early++;
                else if (r.IsLate) late++;
                sum += r.Delta;
                sumSq += r.Delta * r.Delta;
            }
            double mean = hits > 0 ? sum / hits : 0;
            double variance = hits > 0 ? Math.Max(0, sumSq / hits - mean * mean) : 0;
            return new TimingStats(hits, misses, early, late, mean, Math.Sqrt(variance));
        }
    }
}
