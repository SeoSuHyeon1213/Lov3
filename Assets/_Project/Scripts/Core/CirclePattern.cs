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
    /// - 반복 구절 힌트(Chart.Repeats)가 있고 리듬이 정확히 같으면, 반복 구간에 원래 구간의 위치 모양을 다시 쓴다
    ///   (그 자리 그대로 → 안 되면 같은 모양을 다음 걸음 자리로 옮김 → 좌우 뒤집어 옮김). 힌트가 없으면 이전과 똑같은 배치.
    /// </summary>
    public static class CirclePattern
    {
        public const float MinStep = 0.25f;
        public const float MaxStep = 0.72f;
        const float StepPerSecond = 0.8f;
        const float ChordSpread = 0.42f;
        /// <summary>이 거리보다 가까우면 원이 겹쳐 보인다(원 지름보다 조금 넉넉하게).</summary>
        public const float MinSeparation = 0.24f;

        public static Chart Layout(Chart source, string seedKey, float maxX, float maxY) => Layout(source, seedKey, maxX, maxY, null);

        /// <param name="repeatLog">반복 힌트를 어떻게 썼는지(검수용, null이면 기록 안 함).</param>
        public static Chart Layout(Chart source, string seedKey, float maxX, float maxY, List<string> repeatLog)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var rng = new Random(Fnv(seedKey ?? ""));
            var taps = source.Taps;
            var placed = new List<TapNote>(taps.Count);

            double px = 0, py = 0;
            double angle = rng.NextDouble() * Math.PI * 2;
            int turn = rng.Next(2) == 0 ? 1 : -1;
            double prevT = double.NegativeInfinity;
            var windows = AcceptRepeats(source);

            int i = 0;
            while (i < taps.Count)
            {
                int j = i;
                while (j < taps.Count && taps[j].Time == taps[i].Time) j++;
                int group = j - i;
                double t = taps[i].Time;
                double gap = double.IsNegativeInfinity(prevT) ? 0 : t - prevT;
                windows.TryGetValue(i, out var cands);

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

                List<KeyValuePair<int, int>> win = null; List<TapNote> copied = null; string how = null;
                if (cands != null && placed.Count > 0)
                    foreach (var cand in cands) // 긴 창부터: 안 맞으면 짧은 창
                        if (TryRepeat(placed, taps, cand, px, py, maxX, maxY, out copied, out how)) { win = cand; break; }
                if (win != null)
                {
                    // 반복 구간: 원래 구간의 모양을 다시 쓰고, 끝난 자리·방향에서 걸음을 잇는다
                    repeatLog?.Add($"{t:0.000}s 노트 {win.Count}개 ← {taps[win[0].Value].Time:0.000}s: {how}");
                    placed.AddRange(copied);
                    int last = copied.Count - 1;
                    double lt = copied[last].Time;
                    double cx0 = 0, cy0 = 0; int cn = 0;
                    for (int k = last; k >= 0 && copied[k].Time == lt; k--) { cx0 += copied[k].X; cy0 += copied[k].Y; cn++; }
                    cx0 /= cn; cy0 /= cn;
                    int prevIdx = last - cn;
                    if (prevIdx >= 0) angle = Math.Atan2(cy0 - copied[prevIdx].Y, cx0 - copied[prevIdx].X);
                    px = cx0; py = cy0;
                    prevT = lt;
                    i += win.Count;
                    continue;
                }

                if (group == 1) placed.Add(new TapNote(t, (float)px, (float)py));
                else
                {
                    // 진행 방향에 수직으로 벌린다. 벽에 걸려 서로 겹치지 않도록 중심을 안쪽으로 당긴다.
                    // 규칙 2: 축을 0, ±30°, ±60°, 90° 돌려 보며 모든 원이 아직 보이는 노트와 겹치지 않는 첫 축(없으면 가장 나은 축)
                    var best = ChordAt(px, py, angle, group, maxX, maxY, t);
                    if (source.CircleRule >= 2)
                    {
                        double bestClear = ChordClearance(placed, best);
                        // 중심: 걸음 자리 → 앞 노트 둘레 12방향(같은 걸음 거리). 축: 0, ±30°, ±60°, 90°
                        var last = placed[placed.Count - 1];
                        double stepLen = Math.Min(MaxStep, MinStep + gap * StepPerSecond);
                        for (int ci = 0; ci <= 12 && bestClear < MinSeparation; ci++)
                        {
                            double cx = px, cy = py;
                            if (ci > 0) { double a = ci * Math.PI / 6; cx = Clamp(last.X + Math.Cos(a) * stepLen, maxX); cy = Clamp(last.Y + Math.Sin(a) * stepLen, maxY); }
                            foreach (int rot in new[] { 0, 1, -1, 2, -2, 3 })
                            {
                                if (ci == 0 && rot == 0) continue;
                                var cand = ChordAt(cx, cy, angle + rot * Math.PI / 6, group, maxX, maxY, t);
                                double cl = ChordClearance(placed, cand);
                                if (cl > bestClear) { best = cand; bestClear = cl; if (ci > 0) { px = cx; py = cy; } }
                                if (bestClear >= MinSeparation) break;
                            }
                        }
                    }
                    placed.AddRange(best);
                }
                prevT = t;
                i = j;
            }
            return new Chart(placed, source.Sections, source.Repeats, source.CircleRule);
        }

        /// <summary>
        /// 쓸 수 있는 반복 힌트: 원래·반복 구간의 노트 묶음 수·크기·상대 시각(±20ms)이 같고 반복 구간이 원래 구간보다 뒤인 것.
        /// 키 = 반복 구간 첫 노트 번호, 값 = 그 자리에서 시작하는 후보들(목록 순서 = 긴 창 먼저). 후보 = (반복 노트 번호 → 원래 노트 번호) 쌍.
        /// 배치 중 이미 쓴 반복 구간 안의 후보는 건너뛰어진다(그 노트들은 이미 놓임).
        /// </summary>
        static Dictionary<int, List<List<KeyValuePair<int, int>>>> AcceptRepeats(Chart c)
        {
            var result = new Dictionary<int, List<List<KeyValuePair<int, int>>>>();
            var taps = c.Taps;
            foreach (var r in c.Repeats)
            {
                if (r.Length <= 0 || r.To < r.From + r.Length) continue;
                var src = Range(taps, r.From, r.From + r.Length);
                var dst = Range(taps, r.To, r.To + r.Length);
                if (src.Count == 0 || src.Count != dst.Count) continue;
                bool same = true;
                double t0s = taps[src[0]].Time, t0d = taps[dst[0]].Time;
                for (int k = 0; k < src.Count && same; k++)
                {
                    double ds = taps[src[k]].Time - t0s, dd = taps[dst[k]].Time - t0d;
                    if (Math.Abs(ds - dd) > 0.02) same = false;
                    // 동시치기 묶음 경계도 같아야 한다
                    if (k > 0 && (taps[src[k]].Time == taps[src[k - 1]].Time) != (taps[dst[k]].Time == taps[dst[k - 1]].Time)) same = false;
                }
                if (!same) continue;
                // 반복 구간 바로 앞 노트가 같은 시각(묶음 중간에서 시작)이면 쓰지 않는다
                if (dst[0] > 0 && taps[dst[0] - 1].Time == taps[dst[0]].Time) continue;
                var pairs = new List<KeyValuePair<int, int>>(dst.Count);
                for (int k = 0; k < dst.Count; k++) pairs.Add(new KeyValuePair<int, int>(dst[k], src[k]));
                if (!result.TryGetValue(dst[0], out var list)) result[dst[0]] = list = new List<List<KeyValuePair<int, int>>>();
                list.Add(pairs);
            }
            return result;
        }

        static List<int> Range(IReadOnlyList<TapNote> taps, double from, double to)
        {
            var list = new List<int>();
            for (int k = 0; k < taps.Count; k++) if (taps[k].Time >= from - 1e-6 && taps[k].Time < to) list.Add(k);
            return list;
        }

        /// <summary>
        /// 반복 구간 배치 후보: 원래 자리 그대로(앞 노트에서 너무 멀지 않을 때) → 같은 모양을 다음 걸음 자리(ax, ay)로 옮김 → 좌우 뒤집어 옮김.
        /// 모두 화면 안, 앞서 놓인(아직 보이는) 노트와 겹치지 않아야 한다. 하나도 안 되면 false(평소 걸음).
        /// </summary>
        static bool TryRepeat(List<TapNote> placed, IReadOnlyList<TapNote> taps, List<KeyValuePair<int, int>> win, double ax, double ay, float maxX, float maxY, out List<TapNote> copied, out string how)
        {
            var prev = placed[placed.Count - 1];
            var first = placed[win[0].Value];
            double gap0 = taps[win[0].Key].Time - prev.Time;
            double jumpLimit = Math.Min(MaxStep, MinStep + gap0 * StepPerSecond) * 1.5;
            double step = Math.Min(MaxStep, MinStep + gap0 * StepPerSecond);
            // 후보: 0 = 같은 자리. 그다음 같은 모양(회전 0, ±30°, ±60°, ±90°, 180°) × (그대로, 좌우 뒤집기) × 자리(다음 걸음 자리, 앞 노트 둘레 12방향)
            int[] rots = { 0, 1, -1, 2, -2, 3, -3, 6 };
            int total = 1 + rots.Length * 2 * 13;
            for (int variant = 0; variant < total; variant++)
            {
                int v = variant - 1;
                int slot = variant == 0 ? -1 : v % 13;          // 0 = 다음 걸음 자리, 1~12 = 둘레
                bool mirror = variant > 0 && (v / 13) % 2 == 1;
                int rot = variant == 0 ? 0 : rots[v / 26];
                double sx = mirror ? -1 : 1;
                double ca = Math.Cos(rot * Math.PI / 6), sa = Math.Sin(rot * Math.PI / 6);
                double minX = double.MaxValue, maxXs = double.MinValue, minY = double.MaxValue, maxYs = double.MinValue;
                foreach (var kv in win)
                {
                    var sn = placed[kv.Value];
                    double mx = sx * (sn.X - first.X), my = sn.Y - first.Y;
                    double dx = ca * mx - sa * my, dy = sa * mx + ca * my;
                    minX = Math.Min(minX, dx); maxXs = Math.Max(maxXs, dx); minY = Math.Min(minY, dy); maxYs = Math.Max(maxYs, dy);
                }
                double ox, oy; // 첫 노트 자리
                if (variant == 0) { ox = first.X; oy = first.Y; }
                else
                {
                    // 다음 걸음 자리에 두되, 모양이 화면 밖으로 나가면 가장 가까운 안쪽 자리로 민다
                    if (maxXs - minX > 2 * maxX || maxYs - minY > 2 * maxY) continue;
                    double tx = ax, ty = ay;
                    if (slot > 0) { double a = slot * Math.PI / 6; tx = prev.X + Math.Cos(a) * step; ty = prev.Y + Math.Sin(a) * step; }
                    ox = Math.Max(-maxX - minX, Math.Min(maxX - maxXs, tx));
                    oy = Math.Max(-maxY - minY, Math.Min(maxY - maxYs, ty));
                }
                var list = new List<TapNote>(win.Count);
                bool ok = true;
                foreach (var kv in win)
                {
                    var sn = placed[kv.Value];
                    double mx = sx * (sn.X - first.X), my = sn.Y - first.Y;
                    double x = ox + ca * mx - sa * my, y = oy + sa * mx + ca * my;
                    if (Math.Abs(x) > maxX + 1e-4 || Math.Abs(y) > maxY + 1e-4) { ok = false; break; }
                    list.Add(new TapNote(taps[kv.Key].Time, (float)Clamp(x, maxX), (float)Clamp(y, maxY)));
                }
                if (!ok) continue;
                // 앞 노트에서 한 걸음(1.5배)보다 멀면 쓰지 않는다(갑자기 먼 점프)
                double jump = Math.Sqrt((list[0].X - prev.X) * (list[0].X - prev.X) + (list[0].Y - prev.Y) * (list[0].Y - prev.Y));
                if (jump > jumpLimit) continue;
                // 앞서 놓인 노트(아직 보이는 1.2초 안 + 바로 앞 노트)와 겹치지 않는다
                foreach (var n in list)
                {
                    for (int k = placed.Count - 1; k >= 0 && (n.Time - placed[k].Time < 1.2 || (k == placed.Count - 1 && n.Time == list[0].Time)); k--)
                    {
                        double ddx = placed[k].X - n.X, ddy = placed[k].Y - n.Y;
                        if (Math.Sqrt(ddx * ddx + ddy * ddy) < MinSeparation) { ok = false; break; }
                    }
                    if (!ok) break;
                }
                if (!ok) continue;
                copied = list;
                how = variant == 0 ? "같은 자리" : $"{(mirror ? "좌우 뒤집은 " : "같은 ")}모양{(rot != 0 ? $" {rot * 30}° 회전" : "")}, 옮김";
                return true;
            }
            copied = null; how = null;
            return false;
        }

        /// <summary>진행 방향(angle)에 수직으로 벌린 동시치기. 벽에 걸려 서로 겹치지 않도록 중심을 안쪽으로 당긴다.</summary>
        static List<TapNote> ChordAt(double px, double py, double angle, int group, float maxX, float maxY, double t)
        {
            double nx = -Math.Sin(angle), ny = Math.Cos(angle);
            double half = (group - 1) / 2.0 * ChordSpread;
            double ccx = Math.Max(-(maxX - Math.Abs(nx) * half), Math.Min(maxX - Math.Abs(nx) * half, px));
            double ccy = Math.Max(-(maxY - Math.Abs(ny) * half), Math.Min(maxY - Math.Abs(ny) * half, py));
            var list = new List<TapNote>(group);
            for (int g = 0; g < group; g++)
            {
                double off = (g - (group - 1) / 2.0) * ChordSpread;
                list.Add(new TapNote(t, (float)Clamp(ccx + nx * off, maxX), (float)Clamp(ccy + ny * off, maxY)));
            }
            return list;
        }

        static double ChordClearance(List<TapNote> placed, List<TapNote> chord)
        {
            double best = double.PositiveInfinity;
            foreach (var n in chord) best = Math.Min(best, Clearance(placed, n.X, n.Y, n.Time));
            return best;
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
