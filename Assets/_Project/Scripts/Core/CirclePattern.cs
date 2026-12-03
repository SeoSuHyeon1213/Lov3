using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>
    /// 서클 모드(osu 스타일)용 배치. 기본 모드 채보의 시각은 그대로 두고, 노트마다 2D 위치(X, Y)를 정한다.
    ///
    /// - 좌표 단위: X와 Y 모두 "플레이필드 반폭 = 1". 그래서 거리 계산이 화면에서의 실제 거리와 같다.
    /// - 커서가 부드럽게 휘며 이동하는 경로를 따라 놓는다. 간격이 길수록 멀리, 짧을수록 가까이(최소 원 하나 이상).
    /// - 아직 화면에 남아 있을 직전 노트들과 겹치지 않게 방향을 돌린다.
    /// - 동시치기는 진행 방향에 수직으로 벌려 둔다.
    /// - 곡 id로 시드를 정하므로 같은 곡이면 항상 같은 배치가 나온다.
    /// </summary>
    public static class CirclePattern
    {
        public const float MinStep = 0.25f;
        public const float MaxStep = 0.72f;
        const float StepPerSecond = 0.8f;
        const float ChordSpread = 0.42f;
        /// <summary>이 거리보다 가까우면 원이 겹쳐 보인다(원 지름보다 조금 넉넉하게).</summary>
        public const float MinSeparation = 0.24f;

        public static Chart Layout(Chart source, string seedKey, float maxX, float maxY)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var rng = new Random(Fnv(seedKey ?? ""));
            var taps = source.Taps;
            var placed = new List<TapNote>(taps.Count);

            double px = 0, py = 0;
            double angle = rng.NextDouble() * Math.PI * 2;
            int turn = rng.Next(2) == 0 ? 1 : -1;
            double prevT = double.NegativeInfinity;

            int i = 0;
            while (i < taps.Count)
            {
                int j = i;
                while (j < taps.Count && taps[j].Time == taps[i].Time) j++;
                int group = j - i;
                double t = taps[i].Time;
                double gap = double.IsNegativeInfinity(prevT) ? 0 : t - prevT;

                if (placed.Count > 0)
                {
                    double dist = Math.Min(MaxStep, MinStep + gap * StepPerSecond);
                    if (rng.NextDouble() < 0.18) turn = -turn;
                    angle += turn * (0.3 + rng.NextDouble() * 0.6);

                    // 벽에 닿으면 반사하고, 남아 있는 노트와 겹치면 방향을 돌린다
                    double bx = px, by = py, bestScore = double.NegativeInfinity;
                    for (int k = 0; k < 24; k++)
                    {
                        // 12방향을 먼저, 그래도 막히면 1.5배 거리로 다시
                        double a = angle + (k % 2 == 0 ? 1 : -1) * ((k % 12 + 1) / 2) * (Math.PI / 6);
                        double r = k < 12 ? dist : Math.Min(dist * 1.5, MaxStep * 1.5);
                        double cx = px + Math.Cos(a) * r, cy = py + Math.Sin(a) * r;
                        if (Math.Abs(cx) > maxX) cx = Math.Sign(cx) * (2 * maxX - Math.Abs(cx));
                        if (Math.Abs(cy) > maxY) cy = Math.Sign(cy) * (2 * maxY - Math.Abs(cy));
                        cx = Clamp(cx, maxX); cy = Clamp(cy, maxY);
                        double clear = Clearance(placed, cx, cy, t);
                        if (clear >= MinSeparation) { bx = cx; by = cy; angle = Math.Atan2(cy - py, cx - px); bestScore = clear; break; }
                        if (clear > bestScore) { bestScore = clear; bx = cx; by = cy; }
                    }
                    px = bx; py = by;
                }

                if (group == 1) placed.Add(new TapNote(t, (float)px, (float)py));
                else
                {
                    // 진행 방향에 수직으로 벌린다. 벽에 걸려 서로 겹치지 않도록 중심을 안쪽으로 당긴다.
                    double nx = -Math.Sin(angle), ny = Math.Cos(angle);
                    double half = (group - 1) / 2.0 * ChordSpread;
                    double ccx = Math.Max(-(maxX - Math.Abs(nx) * half), Math.Min(maxX - Math.Abs(nx) * half, px));
                    double ccy = Math.Max(-(maxY - Math.Abs(ny) * half), Math.Min(maxY - Math.Abs(ny) * half, py));
                    for (int g = 0; g < group; g++)
                    {
                        double off = (g - (group - 1) / 2.0) * ChordSpread;
                        double cx = Clamp(ccx + nx * off, maxX), cy = Clamp(ccy + ny * off, maxY);
                        placed.Add(new TapNote(t, (float)cx, (float)cy));
                    }
                }
                prevT = t;
                i = j;
            }
            return new Chart(placed, source.Sections);
        }

        /// <summary>아직 화면에 남아 있을(최근 1.2초) 노트와 바로 앞 노트(묶음)까지의 최소 거리.</summary>
        static double Clearance(List<TapNote> placed, double x, double y, double t)
        {
            double best = double.PositiveInfinity;
            // 바로 앞 노트는 쉼표가 길어도 포함한다(벽 반사로 제자리에 되돌아오는 것 방지)
            for (int k = placed.Count - 1; k >= 0 && (t - placed[k].Time < 1.2 || placed[k].Time == placed[placed.Count - 1].Time); k--)
            {
                double dx = placed[k].X - x, dy = placed[k].Y - y;
                best = Math.Min(best, Math.Sqrt(dx * dx + dy * dy));
            }
            return best;
        }

        static double Clamp(double v, float max) => Math.Max(-max, Math.Min(max, v));

        static int Fnv(string s)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in s) { h ^= c; h *= 16777619; }
                return (int)(h & 0x7fffffff);
            }
        }
    }
}
