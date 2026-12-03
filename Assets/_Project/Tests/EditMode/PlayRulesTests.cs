using System.Linq;
using NUnit.Framework;
using Rhythm.Core;

namespace Rhythm.Tests
{
    /// <summary>플레이 화면용 규칙: 위치 판정, 동시치기, 점수·페이스, 데모 채보.</summary>
    public class PlayRulesTests
    {
        static readonly JudgeWindows W = JudgeWindows.Default;

        [Test]
        public void PressWithPosition_IgnoresNotesOutsideTolerance()
        {
            var chart = new Chart(new[] { new TapNote(1.0, -0.75f) });
            var s = new TapJudgeSession(chart, W, positionTolerance: 0.22f);

            Assert.IsNull(s.Press(1.0, 0.75f));          // 반대편을 눌렀다
            Assert.AreEqual(1, s.StrayPresses);
            Assert.AreEqual(Grade.Perfect, s.Press(1.01, -0.6f).Value.Grade);
        }

        [Test]
        public void Chord_EachFingerHitsItsOwnNote()
        {
            var chart = new Chart(new[] { new TapNote(1.0, -0.75f), new TapNote(1.0, 0.75f) });
            var s = new TapJudgeSession(chart, W, positionTolerance: 0.22f);

            // 오른쪽 손가락이 아주 조금 먼저 닿아도 오른쪽 노트를 친다
            Assert.AreEqual(1, s.Press(0.995, 0.7f).Value.NoteIndex);
            Assert.AreEqual(0, s.Press(1.002, -0.8f).Value.NoteIndex);
        }

        [Test]
        public void PressWithoutPosition_StillIgnoresPosition()
        {
            var chart = new Chart(new[] { new TapNote(1.0, -0.75f) });
            var s = new TapJudgeSession(chart, W, positionTolerance: 0.22f);
            Assert.IsNotNull(s.Press(1.0));
        }

        [Test]
        public void Score_PerfectRunIsMillion_AndComboResetsOnMiss()
        {
            var k = new ScoreKeeper(4);
            k.Add(new JudgeRecord(0, Grade.Perfect, 0));
            k.Add(new JudgeRecord(1, Grade.Perfect, 0));
            k.Add(new JudgeRecord(2, Grade.Miss, 0));
            k.Add(new JudgeRecord(3, Grade.Great, 0.05));

            Assert.AreEqual(675_000, k.DisplayScore);   // (1000+1000+0+700) / 4000
            Assert.AreEqual(1, k.Combo);
            Assert.AreEqual(2, k.MaxCombo);
            Assert.AreEqual(1, k.CountOf(Grade.Miss));

            var perfect = new ScoreKeeper(2);
            perfect.Add(new JudgeRecord(0, Grade.Perfect, 0));
            perfect.Add(new JudgeRecord(1, Grade.Perfect, 0));
            Assert.AreEqual(ScoreKeeper.MaxDisplayScore, perfect.DisplayScore);
        }

        [Test]
        public void Pace_ComparesAtSameJudgedCount()
        {
            var best = new ScoreKeeper(4);
            foreach (var g in new[] { Grade.Great, Grade.Great, Grade.Great, Grade.Great })
                best.Add(new JudgeRecord(0, g, 0.05));

            var now = new ScoreKeeper(4);
            Assert.IsNull(now.PaceAgainst(best.Cumulative));        // 아직 판정 없음
            now.Add(new JudgeRecord(0, Grade.Perfect, 0));
            Assert.AreEqual(75_000, now.PaceAgainst(best.Cumulative)); // (1000-700)/4000
            now.Add(new JudgeRecord(1, Grade.Miss, 0));
            Assert.AreEqual(-100_000, now.PaceAgainst(best.Cumulative)); // (1000-1400)/4000
            Assert.IsNull(now.PaceAgainst(null));
        }

        [Test]
        public void DemoChart_IsDeterministicAndWellFormed()
        {
            var a = ChartFactory.Demo(120, 2.0);
            var b = ChartFactory.Demo(120, 2.0);

            CollectionAssert.AreEqual(a.Taps.Select(n => (n.Time, n.X)), b.Taps.Select(n => (n.Time, n.X)));
            Assert.That(a.Taps.All(n => n.X >= -1f && n.X <= 1f));
            Assert.AreEqual(1, a.Sections.Count(s => s.IsChorus));
            Assert.That(a.EndTime, Is.LessThan(2.0 + ChartFactory.DemoBeats * 0.5));

            // 같은 시각의 두 노트는 동시치기용이므로 위치 허용 거리(0.22)보다 충분히 떨어져 있어야 한다
            foreach (var g in a.Taps.GroupBy(n => n.Time).Where(g => g.Count() > 1))
                Assert.That(System.Math.Abs(g.First().X - g.Last().X), Is.GreaterThan(0.44f));
        }

        [TestCase(30), TestCase(60), TestCase(144)]
        public void DemoChart_PositionalJudging_IsFrameRateIndependent(int fps)
        {
            var chart = ChartFactory.Demo(120, 2.0);
            var rng = new System.Random(3);
            var presses = chart.Taps
                .Where(_ => rng.NextDouble() > 0.1)
                .Select(n => (t: n.Time + (rng.NextDouble() - 0.5) * 0.2, x: n.X + (float)(rng.NextDouble() - 0.5) * 0.4f))
                .OrderBy(p => p.t).ToList();

            JudgeRecord[] Run(double frameDt)
            {
                var s = new TapJudgeSession(chart, W, 0.1, 0.22f);
                int i = 0;
                for (double f = -1; f < chart.EndTime + 1; f += frameDt)
                {
                    while (i < presses.Count && presses[i].t + frameDt <= f) { s.Press(presses[i].t, presses[i].x); i++; }
                    s.Advance(f);
                }
                while (i < presses.Count) { s.Press(presses[i].t, presses[i].x); i++; }
                s.Finish();
                return s.ResultsByNote();
            }

            CollectionAssert.AreEqual(Run(1e-4), Run(1.0 / fps));
        }
    }
}
