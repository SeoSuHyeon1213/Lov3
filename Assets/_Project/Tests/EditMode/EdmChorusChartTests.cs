using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Rhythm.Core;
using Rhythm.Gameplay;
using Rhythm.Songs;

namespace Rhythm.Tests
{
    /// <summary>
    /// EDM 후렴 난이도별 채보(2026-12-04): 음악 해석 규칙과 반복 구절의 손 이동.
    /// 근거 자료: Reviews/edm_chorus_analysis.txt(구간·리프·화음), Reviews/edm_chorus_evidence.txt(노트별 소리), 생성기 Reviews/chart_tools/edm_chorus_chart.py.
    /// </summary>
    public class EdmChorusChartTests
    {
        static SongChartFile Edm => SongChartFile.FromJson(File.ReadAllText("Assets/_Project/Songs/Charts/edm.json"));
        const int ChorusBeat0 = 30; // beats[30] = 148.7967 = 후렴(드롭) 첫 박

        static double Step(SongChartFile f, int bar, int step)
        {
            int i = ChorusBeat0 + 4 * bar + step / 4;
            return Math.Round(f.beats[i] + (step % 4) / 4.0 * (f.beats[i + 1] - f.beats[i]), 4);
        }

        static List<(int step, float x)> Bar(SongChartFile f, Chart c, int bar)
        {
            var list = new List<(int, float)>();
            for (int s = 0; s < 16; s++)
            {
                double t = Step(f, bar, s);
                foreach (var n in c.Taps) if (Math.Abs(n.Time - t) < 0.0015) list.Add((s, n.X));
            }
            return list;
        }

        [Test]
        public void EveryNote_IsOnTheBeatGrid_EasyOnBeats_HardOnEighths()
        {
            var f = Edm;
            foreach (var (diff, div) in new[] { ("쉬움", 1), ("어려움", 2) })
            {
                var c = f.ToChart(diff);
                foreach (var n in c.Taps)
                {
                    int i = Array.FindLastIndex(f.beats, b => b <= n.Time + 1e-4);
                    double frac = (n.Time - f.beats[i]) / (f.beats[i + 1] - f.beats[i]) * div;
                    Assert.AreEqual(Math.Round(frac), frac, 0.01, $"{diff} {n.Time:0.0000}: 쉬움은 박, 어려움은 8분 위(16분 당김 없음)");
                }
            }
        }

        [Test]
        public void Hard_KeepsEveryChorusBeat_AndContainsEasy()
        {
            var f = Edm;
            var easy = f.ToChart("쉬움"); var hard = f.ToChart("어려움");
            bool Has(Chart c, double t) => c.Taps.Any(n => Math.Abs(n.Time - t) < 0.0015);
            // 공통 강박: 후렴 20마디(bar 0~19)의 모든 4분 박 + 마지막 강박
            for (int bar = 0; bar < 20; bar++)
                for (int s = 0; s < 16; s += 4)
                    Assert.IsTrue(Has(hard, Step(f, bar, s)), $"어려움 bar {bar} step {s}");
            Assert.IsTrue(Has(hard, Step(f, 20, 0)));
            // 쉬움의 모든 노트 시각은 어려움에도 있다(쉬움 = 어려움의 강박 부분집합)
            foreach (var n in easy.Taps) Assert.IsTrue(Has(hard, n.Time), $"쉬움 {n.Time:0.0000}");
            // 쉬움 드롭 구간은 클랩·킥 강박(1·3박) 중심: 드롭 마디마다 1박과 3박이 있다(필·라이저 마디 7·15 제외)
            foreach (int bar in new[] { 0, 1, 2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 14 })
            {
                Assert.IsTrue(Has(easy, Step(f, bar, 0)) && Has(easy, Step(f, bar, 8)), $"쉬움 bar {bar} 1·3박");
                Assert.LessOrEqual(Bar(f, easy, bar).Count, 3, $"쉬움 bar {bar} 밀도");
            }
        }

        [Test]
        public void Hard_ChordsSitOnMeasuredChordChanges()
        {
            // 분석(edm_chorus_analysis.txt)에서 화음이 바뀐 박: 드롭 D(bar 0·4), F(7 beat 4), D→A(8·12 beat 1·3),
            // C(11·19 beat 4), F(15 beat 4), D(16), 마지막 D(20)
            var f = Edm;
            var hard = f.ToChart("어려움");
            var expected = new[] { (0, 0), (4, 0), (7, 12), (8, 0), (8, 8), (11, 12), (12, 0), (12, 8), (15, 12), (16, 0), (19, 12), (20, 0) }
                .Select(p => Step(f, p.Item1, p.Item2)).ToList();
            var chords = hard.Taps.GroupBy(n => n.Time).Where(g => g.Count() == 2).Select(g => g.Key).ToList();
            CollectionAssert.AreEquivalent(expected, chords.Select(t => Math.Round(t, 4)).ToList());
            foreach (var t in chords)
            {
                var xs = hard.Taps.Where(n => n.Time == t).Select(n => n.X).OrderBy(x => x).ToArray();
                Assert.AreEqual(new[] { -0.75f, 0.75f }, xs, "양손 바깥 열");
            }
        }

        [Test]
        public void RepeatedPhrases_RepeatTheLaneMovement()
        {
            var f = Edm;
            var easy = f.ToChart("쉬움"); var hard = f.ToChart("어려움");
            // 드롭 A 1~3마디 = 5~7마디, 드롭 B 1~3마디 = 5~7마디(쉬움). 어려움은 리듬이 같은 마디끼리 같은 열.
            foreach (var (src, dst) in new[] { (0, 4), (1, 5), (2, 6), (8, 12), (9, 13), (10, 14) })
                CollectionAssert.AreEqual(Bar(f, easy, src), Bar(f, easy, dst), $"쉬움 bar {src}→{dst}");
            foreach (var (src, dst) in new[] { (0, 4), (2, 6), (8, 12), (9, 13), (10, 2) })
                CollectionAssert.AreEqual(Bar(f, hard, src), Bar(f, hard, dst), $"어려움 bar {src}→{dst}");
            // 어려움 bar 5 = bar 1 + 구르는 베이스 6(같은 박의 열은 같음), bar 14 = bar 10에서 6·10 빠짐(라이저)
            foreach (var (src, dst) in new[] { (1, 5), (10, 14) })
            {
                var a = Bar(f, hard, src); var b = Bar(f, hard, dst);
                var common = a.Select(p => p.step).Intersect(b.Select(p => p.step)).ToList();
                Assert.GreaterOrEqual(common.Count, 5);
                foreach (int s in common) Assert.AreEqual(a.First(p => p.step == s).x, b.First(p => p.step == s).x, $"어려움 bar {src}/{dst} step {s}");
            }
        }

        /// <summary>
        /// 도입 익히기(2026-12-05): 쉬움·어려움 공통 정박(bar −5 ~ −1 = 140.80~148.40)에서 한 열 탭 → 인접 열 연속 탭(오른쪽·왼쪽) → 방향 전환 순.
        /// 후렴(드롭 이후) 노트는 도입 추가 전 채보(Reviews/edm.before-intro-teach.json)와 시각·열이 모두 같다.
        /// </summary>
        [Test]
        public void Intro_TeachesTap_ThenAdjacentRuns_ThenReversal_AndChorusIsUnchanged()
        {
            var f = Edm;
            var before = SongChartFile.FromJson(File.ReadAllText("Reviews/edm.before-intro-teach.json"));
            const float a = -0.75f, b = -0.25f, c = 0.25f, d = 0.75f;
            var expect = new Dictionary<int, (int step, float x)[]>
            {
                [-5] = new[] { (0, c), (8, c) },           // 한 열 탭(2박 간격)
                [-4] = new[] { (0, b), (8, b) },           // 옆 열로 옮긴 탭
                [-3] = new[] { (0, a), (4, b), (8, c) },   // 인접 열 연속 → 오른쪽
                [-2] = new[] { (0, d), (4, c), (8, b) },   // 인접 열 연속 ← 왼쪽
                [-1] = new[] { (0, b), (4, c), (8, b) },   // 방향 전환
            };
            double drop = Step(f, 0, 0);
            foreach (var diff in new[] { "쉬움", "어려움" })
            {
                var chart = f.ToChart(diff);
                int intro = chart.Taps.Count(n => n.Time < drop - 1e-3);
                Assert.AreEqual(13, intro, $"{diff}: 도입 노트 수");
                foreach (var kv in expect)
                    CollectionAssert.AreEqual(kv.Value, Bar(f, chart, kv.Key), $"{diff} bar {kv.Key}");
                Assert.AreEqual(f.beats[ChorusBeat0 - 20], chart.Taps[0].Time, 0.0015, $"{diff}: 첫 노트 = 도입 첫 박(140.80)");
                // 후렴 이후는 그대로(시각·열)
                var now = chart.Taps.Where(n => n.Time >= drop - 1e-3).Select(n => (Math.Round(n.Time, 4), n.X)).ToList();
                var old = before.ToChart(diff).Taps.Where(n => n.Time >= drop - 1e-3).Select(n => (Math.Round(n.Time, 4), n.X)).ToList();
                CollectionAssert.AreEqual(old, now, $"{diff}: 후렴 패턴 유지");
            }
        }

        [Test]
        public void CircleLayout_ReusesRepeatedPhraseShapes_AndStaysPlayable()
        {
            var f = Edm;
            Assert.Greater(f.repeats.Length, 0);
            foreach (var diff in new[] { "쉬움", "어려움" })
            {
                var c = f.ToChart(diff);
                var log = new List<string>();
                var laid = CirclePattern.Layout(c, "edm", CircleLayout.MaxX, CircleLayout.MaxY, log);
                TestContext.WriteLine($"{diff}: {string.Join(" | ", log)}");
                Assert.GreaterOrEqual(log.Count, 2, $"{diff}: 반복 구간 두 곳 이상");
                Assert.AreEqual(c.Taps.Count, laid.Taps.Count);
                for (int i = 0; i < laid.Taps.Count; i++)
                {
                    var n = laid.Taps[i];
                    Assert.AreEqual(c.Taps[i].Time, n.Time, "시각 그대로");
                    Assert.LessOrEqual(Math.Abs(n.X), CircleLayout.MaxX + 1e-4);
                    Assert.LessOrEqual(Math.Abs(n.Y), CircleLayout.MaxY + 1e-4);
                    // 아직 보이는(1.2초 안) 노트와 겹치지 않는다
                    for (int k = i - 1; k >= 0 && n.Time - laid.Taps[k].Time < 1.2; k--)
                    {
                        var p = laid.Taps[k];
                        double d = Math.Sqrt((n.X - p.X) * (n.X - p.X) + (n.Y - p.Y) * (n.Y - p.Y));
                        Assert.GreaterOrEqual(d, CirclePattern.MinSeparation - 1e-3, $"{diff} #{i} vs #{k}");
                    }
                }
                // 반복 구간의 모양: 원래 구간과 합동(노트끼리 거리가 모두 같음 = 옮김·회전·좌우 뒤집기만). 쉬움 드롭 A는 같은 자리.
                double t0 = Step(f, diff == "쉬움" ? 4 : 6, 0), s0 = Step(f, diff == "쉬움" ? 0 : 2, 0);
                var dst = laid.Taps.Where(n => n.Time >= t0 - 1e-4 && n.Time < t0 + 1.55).ToList();
                var src = laid.Taps.Where(n => n.Time >= s0 - 1e-4 && n.Time < s0 + 1.55).ToList();
                Assert.AreEqual(src.Count, dst.Count);
                for (int p = 0; p < src.Count; p++)
                    for (int q = p + 1; q < src.Count; q++)
                    {
                        double ds = Math.Sqrt(Math.Pow(src[p].X - src[q].X, 2) + Math.Pow(src[p].Y - src[q].Y, 2));
                        double dd = Math.Sqrt(Math.Pow(dst[p].X - dst[q].X, 2) + Math.Pow(dst[p].Y - dst[q].Y, 2));
                        Assert.AreEqual(ds, dd, 2e-3, $"{diff}: 반복 구간 모양 {p}-{q}");
                    }
                if (diff == "쉬움")
                    for (int p = 0; p < src.Count; p++) { Assert.AreEqual(src[p].X, dst[p].X, 1e-4); Assert.AreEqual(src[p].Y, dst[p].Y, 1e-4); }
            }
        }

        [Test]
        public void RepeatHints_OnlyEdm_AndWithoutHintsLayoutIsUnchanged()
        {
            foreach (var id in new[] { "dance", "dnb", "intro", "wave" })
            {
                var f = SongChartFile.FromJson(File.ReadAllText($"Assets/_Project/Songs/Charts/{id}.json"));
                Assert.IsTrue(f.repeats == null || f.repeats.Length == 0, $"{id}: 다른 곡 채보는 그대로(힌트 없음)");
                Assert.AreEqual(1, f.ToChart(f.difficulties[0].name).CircleRule, $"{id}: 기존 서클 배치 규칙");
            }
            Assert.AreEqual(2, Edm.ToChart("어려움").CircleRule, "EDM: 동시치기 겹침 회피 규칙");
            // 힌트를 뺀 같은 채보: 첫 반복 구간 전까지는 힌트가 있을 때와 배치가 같고, 지문은 힌트가 있을 때만 바뀐다
            var e = Edm.ToChart("쉬움");
            var plain = new Chart(e.Taps, e.Sections, null, e.CircleRule);
            var a = CirclePattern.Layout(e, "edm", CircleLayout.MaxX, CircleLayout.MaxY);
            var b = CirclePattern.Layout(plain, "edm", CircleLayout.MaxX, CircleLayout.MaxY);
            double firstRepeat = Edm.repeats.Min(r => r.to);
            for (int i = 0; i < a.Taps.Count && a.Taps[i].Time < firstRepeat - 1e-4; i++)
            {
                Assert.AreEqual(a.Taps[i].X, b.Taps[i].X);
                Assert.AreEqual(a.Taps[i].Y, b.Taps[i].Y);
            }
            Assert.AreNotEqual(ChartVersion.Of(e), ChartVersion.Of(plain));
            var noRepeat = new Chart(new[] { new TapNote(1, 0.1f), new TapNote(2, -0.3f) });
            var withEmpty = new Chart(noRepeat.Taps, null, new PhraseRepeat[0]);
            Assert.AreEqual(ChartVersion.Of(noRepeat), ChartVersion.Of(withEmpty));
        }
    }
}
