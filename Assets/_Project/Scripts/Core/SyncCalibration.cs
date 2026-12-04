using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>싱크 보정 측정 결과. Offset은 판정 입력 오프셋(초): 탭이 늦게 인식되면 양수.</summary>
    public readonly struct SyncEstimate
    {
        /// <summary>측정에 쓴 탭 수.</summary>
        public readonly int Count;
        /// <summary>권장 입력 오프셋(초, ms 단위로 반올림, ±MaxOffset으로 제한). 탭 오차의 중앙값.</summary>
        public readonly double Offset;
        /// <summary>흩어짐(초): 사분위 범위의 절반. 작을수록 일정하게 쳤다.</summary>
        public readonly double Spread;
        /// <summary>적용해도 되는 결과인지(탭 수 MinTaps 이상, 흩어짐 MaxSpread 이하).</summary>
        public readonly bool Reliable;

        public SyncEstimate(int count, double offset, double spread, bool reliable)
        {
            Count = count; Offset = offset; Spread = spread; Reliable = reliable;
        }
    }

    /// <summary>
    /// 클릭 트랙 싱크 보정. 클릭 시각(곡 시간)과 탭 시각(같은 시계, 입력 오프셋 적용 전)을 받아
    /// 탭마다 가장 가까운 클릭과의 차이를 모으고, 중앙값을 입력 오프셋으로 제안한다.
    ///
    /// - 처음 countIn개 클릭은 준비 박이라 받지 않는다.
    /// - 클릭 하나에는 첫 탭만 쓴다(같은 클릭에 두 번 친 것은 버림).
    /// - 클릭 간격의 절반 또는 MaxOffset보다 먼 탭은 버린다(박을 놓친 탭).
    /// - 중앙값을 쓰므로 가끔 크게 빗나간 탭에 끌려가지 않는다.
    /// 결과는 PlayController.InputOffset과 같은 뜻: 판정 시각 = 탭 곡 시간 − Offset.
    /// </summary>
    public sealed class SyncCalibration
    {
        /// <summary>입력 오프셋 허용 범위(초). 이보다 큰 지연은 박 하나를 건너뛴 것과 구분할 수 없다.</summary>
        public const double MaxOffset = 0.300;
        public const int MinTaps = 8;
        public const double MaxSpread = 0.040;

        readonly double[] clicks;
        readonly int countIn;
        readonly double radius;
        readonly bool[] used;
        readonly List<double> errors = new List<double>();

        public SyncCalibration(IReadOnlyList<double> clickTimes, int countIn)
        {
            if (clickTimes == null || clickTimes.Count <= countIn) throw new ArgumentException("측정할 클릭이 없습니다.");
            clicks = new double[clickTimes.Count];
            for (int i = 0; i < clicks.Length; i++) clicks[i] = clickTimes[i];
            Array.Sort(clicks);
            this.countIn = Math.Max(0, countIn);
            double minGap = double.PositiveInfinity;
            for (int i = 1; i < clicks.Length; i++) minGap = Math.Min(minGap, clicks[i] - clicks[i - 1]);
            radius = Math.Min(MaxOffset, double.IsInfinity(minGap) ? MaxOffset : minGap / 2);
            used = new bool[clicks.Length];
        }

        /// <summary>탭 오차(초, 탭 − 클릭) 목록. 받은 순서.</summary>
        public IReadOnlyList<double> Errors => errors;
        public int Count => errors.Count;
        /// <summary>측정하는 클릭 수(준비 박 제외).</summary>
        public int MeasuredClicks => clicks.Length - countIn;
        public IReadOnlyList<double> Clicks => clicks;
        public int CountIn => countIn;

        /// <summary>탭 하나를 넣는다. 받았으면 true와 오차.</summary>
        public bool Add(double pressSongTime, out double error)
        {
            error = 0;
            int k = Nearest(pressSongTime);
            if (k < countIn || used[k]) return false;
            double e = pressSongTime - clicks[k];
            if (Math.Abs(e) > radius) return false;
            used[k] = true;
            errors.Add(e);
            error = e;
            return true;
        }

        public bool Add(double pressSongTime) => Add(pressSongTime, out _);

        public SyncEstimate Estimate()
        {
            int n = errors.Count;
            if (n == 0) return new SyncEstimate(0, 0, 0, false);
            var s = new List<double>(errors);
            s.Sort();
            double median = Quantile(s, 0.5);
            double spread = (Quantile(s, 0.75) - Quantile(s, 0.25)) / 2;
            double offset = Clamp(Math.Round(median * 1000) / 1000);
            return new SyncEstimate(n, offset, spread, n >= MinTaps && spread <= MaxSpread);
        }

        public static double Clamp(double offset) => Math.Max(-MaxOffset, Math.Min(MaxOffset, offset));

        int Nearest(double t)
        {
            int i = Array.BinarySearch(clicks, t);
            if (i >= 0) return i;
            i = ~i;
            if (i == 0) return 0;
            if (i >= clicks.Length) return clicks.Length - 1;
            return t - clicks[i - 1] <= clicks[i] - t ? i - 1 : i;
        }

        /// <summary>선형 보간 분위수(정렬된 목록).</summary>
        static double Quantile(List<double> sorted, double q)
        {
            if (sorted.Count == 1) return sorted[0];
            double pos = q * (sorted.Count - 1);
            int lo = (int)Math.Floor(pos);
            int hi = Math.Min(sorted.Count - 1, lo + 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
        }
    }
}
