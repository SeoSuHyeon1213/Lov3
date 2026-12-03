using System;
using System.Collections.Generic;
using NUnit.Framework;
using Rhythm.Core;
using Rhythm.Core.Analysis;
using Rhythm.Songs;

namespace Rhythm.Tests
{
    public class SongAnalysisTests
    {
        const int Rate = 22050;

        /// <summary>합성 곡: 박마다 킥(저음 감쇠 사인) + 엇박마다 하이햇(잡음). drift가 있으면 템포가 서서히 바뀐다.</summary>
        static (float[] pcm, List<double> beats) Synth(double bpm, double seconds, double offset, double driftPerMin = 0, int seed = 1)
        {
            var x = new float[(int)(seconds * Rate)];
            var rng = new Random(seed);
            var beats = new List<double>();
            double t = offset;
            int k = 0;
            while (t < seconds - 0.5)
            {
                beats.Add(t);
                double curBpm = bpm + driftPerMin * t / 60.0;
                double spb = 60.0 / curBpm;
                AddKick(x, t, k % 4 == 0 ? 1.0 : 0.7);
                AddHat(x, t + spb / 2, rng);
                t += spb; k++;
            }
            return (x, beats);
        }

        static void AddKick(float[] x, double t, double amp)
        {
            int s0 = (int)(t * Rate);
            for (int i = 0; i < Rate / 8 && s0 + i < x.Length; i++)
            {
                double tt = i / (double)Rate;
                double f = 60 + 90 * Math.Exp(-tt * 40);
                x[s0 + i] += (float)(amp * 0.8 * Math.Exp(-tt * 18) * Math.Sin(2 * Math.PI * f * tt));
            }
        }

        static void AddHat(float[] x, double t, Random rng)
        {
            int s0 = (int)(t * Rate);
            for (int i = 0; i < Rate / 30 && s0 + i < x.Length; i++)
                x[s0 + i] += (float)(0.25 * Math.Exp(-i / (double)Rate * 120) * (rng.NextDouble() * 2 - 1));
        }

        static double MedianError(AnalysisResult a, List<double> truth)
        {
            var errs = new List<double>();
            foreach (double b in truth)
            {
                if (b < 2 || b > a.Duration - 2) continue;
                double best = double.MaxValue;
                foreach (double e in a.Beats) best = Math.Min(best, Math.Abs(e - b));
                errs.Add(best);
            }
            errs.Sort();
            return errs[errs.Count / 2];
        }

        [TestCase(128.0)]
        [TestCase(100.0)]
        [TestCase(150.0)]
        public void SteadyTempo_IsFoundAndBeatsAlign(double bpm)
        {
            var (pcm, truth) = Synth(bpm, 40, 0.37);
            var a = SongAnalyzer.Analyze(pcm, Rate);
            Assert.That(a.Bpm, Is.EqualTo(bpm).Within(bpm * 0.01));
            Assert.That(MedianError(a, truth), Is.LessThan(0.015), "박 위치 오차 중앙값 15ms 미만");
        }

        [Test]
        public void FastTempo_IsFoldedIntoPlayableRange()
        {
            var (pcm, _) = Synth(180, 40, 0.2);
            var a = SongAnalyzer.Analyze(pcm, Rate);
            Assert.That(a.Bpm, Is.InRange(80.0, 160.0));
            Assert.That(a.Bpm * 2, Is.EqualTo(180).Within(2.0));
        }

        [Test]
        public void DriftingTempo_IsFollowed()
        {
            // 40초 동안 120 → 124 BPM으로 서서히 빨라지는 곡(고정 격자라면 끝에서 박 반 개 이상 어긋난다)
            var (pcm, truth) = Synth(120, 40, 0.5, driftPerMin: 6);
            var a = SongAnalyzer.Analyze(pcm, Rate);
            Assert.That(MedianError(a, truth), Is.LessThan(0.02));
            Assert.That(a.TempoWobble, Is.GreaterThan(0.002));
        }

        [Test]
        public void Generator_IsDeterministic_AndHardIsDenser()
        {
            var (pcm, _) = Synth(128, 90, 0.3);
            var a = SongAnalyzer.Analyze(pcm, Rate);
            var g1 = ChartGenerator.Generate(a, "synthetic");
            var g2 = ChartGenerator.Generate(a, "synthetic");
            Assert.That(g1.Hard.Length, Is.EqualTo(g2.Hard.Length));
            for (int i = 0; i < g1.Hard.Length; i++) Assert.That(g1.Hard[i], Is.EqualTo(g2.Hard[i]));
            Assert.That(g1.Hard.Length, Is.GreaterThan(g1.Easy.Length));
            Assert.That(g1.Sections, Has.Some.Matches<Section>(s => s.IsChorus));

            // 노트는 모두 재생 구간 안, 같은 시각 노트는 서로 다른 위치(동시치기)
            foreach (var n in g1.Hard) Assert.That(n.Time, Is.InRange(g1.PlayStart, g1.PlayEnd));
            var chart = new Chart(g1.Hard);
            for (int i = 1; i < chart.Taps.Count; i++)
                if (Math.Abs(chart.Taps[i].Time - chart.Taps[i - 1].Time) < 1e-9)
                    Assert.That(chart.Taps[i].X, Is.Not.EqualTo(chart.Taps[i - 1].X));
        }

        [Test]
        public void Picker_NeverRepeatsCurrent_AndCyclesAllSongs()
        {
            var ids = new[] { "a", "b", "c", "d", "e" };
            var picker = new SongPicker(seed: 7);
            string current = null;
            var firstRound = new HashSet<string>();
            for (int i = 0; i < 50; i++)
            {
                string next = picker.Pick(ids, s => s, current);
                Assert.That(next, Is.Not.EqualTo(current));
                if (i < ids.Length) firstRound.Add(next);
                current = next;
            }
            Assert.That(firstRound.Count, Is.EqualTo(ids.Length), "한 바퀴 안에 모든 곡이 한 번씩 나온다");
        }

        [Test]
        public void ChartFile_RoundTripsThroughJson()
        {
            var f = new SongChartFile
            {
                songId = "x", title = "X", bpm = 120, firstBeat = 0.1, playStart = 1, playEnd = 30,
                sections = new[] { new SongChartFile.SectionDto { name = "후렴", start = 4, end = 20, isChorus = true } },
                difficulties = new[]
                {
                    new SongChartFile.DifficultyDto { name = "쉬움", notes = new[] { new SongChartFile.NoteDto { t = 5, x = -0.25f } } },
                    new SongChartFile.DifficultyDto { name = "어려움", notes = new[] { new SongChartFile.NoteDto { t = 5, x = -0.75f }, new SongChartFile.NoteDto { t = 5, x = 0.75f } } },
                },
            };
            var back = SongChartFile.FromJson(f.ToJson());
            var hard = back.ToChart("어려움");
            Assert.That(hard.Taps.Count, Is.EqualTo(2));
            Assert.That(hard.Sections[0].IsChorus, Is.True);
            Assert.That(back.ToChart("없는 난이도").Taps.Count, Is.EqualTo(1), "없는 난이도는 첫 난이도로");
        }
    }
}
