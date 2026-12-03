using System;
using System.Linq;
using NUnit.Framework;
using Rhythm.Core;

namespace Rhythm.Tests
{
    /// <summary>서클 모드(osu 스타일): 2D 위치 판정과 원 배치 규칙.</summary>
    public class CircleModeTests
    {
        static readonly JudgeWindows W = JudgeWindows.Default;
        const float MaxX = 0.8f, MaxY = 0.45f;

        [Test]
        public void Press2D_UsesDistanceNotJustX()
        {
            var chart = new Chart(new[] { new TapNote(1.0, 0.2f, 0.3f) });
            var s = new TapJudgeSession(chart, W, positionTolerance: 0.13f);

            Assert.IsNull(s.Press(1.0, 0.2f, -0.3f));          // X는 같지만 위아래가 다르다
            Assert.AreEqual(1, s.StrayPresses);
            Assert.AreEqual(Grade.Perfect, s.Press(1.005, 0.28f, 0.35f).Value.Grade); // 거리 ≈ 0.094
        }

        [Test]
        public void Press2D_TimingRulesMatchLaneMode()
        {
            // 같은 시각 차이면 두 모드의 등급이 같다(위치만 다르게 판정)
            foreach (double delta in new[] { -0.12, -0.06, 0.0, 0.03, 0.07, 0.11 })
            {
                var lane = new TapJudgeSession(new Chart(new[] { new TapNote(1.0, 0.5f) }), W, positionTolerance: 0.22f);
                var circ = new TapJudgeSession(new Chart(new[] { new TapNote(1.0, 0.5f, -0.2f) }), W, positionTolerance: 0.13f);
                var a = lane.Press(1.0 + delta, 0.5f);
                var b = circ.Press(1.0 + delta, 0.5f, -0.2f);
                Assert.AreEqual(a.HasValue, b.HasValue, $"delta {delta}");
                if (a.HasValue) Assert.AreEqual(a.Value.Grade, b.Value.Grade, $"delta {delta}");
            }
        }

        [Test]
        public void Press2D_ChordFingersHitTheirOwnCircle()
        {
            var chart = new Chart(new[] { new TapNote(1.0, -0.2f, 0.1f), new TapNote(1.0, 0.2f, 0.1f) });
            var s = new TapJudgeSession(chart, W, positionTolerance: 0.13f);
            Assert.AreEqual(1, s.Press(0.996, 0.21f, 0.12f).Value.NoteIndex);
            Assert.AreEqual(0, s.Press(1.003, -0.18f, 0.08f).Value.NoteIndex);
        }

        static Chart Source() => ChartFactory.Demo(120, 2.0);

        [Test]
        public void Layout_KeepsTimesAndCount()
        {
            var src = Source();
            var c = CirclePattern.Layout(src, "demo", MaxX, MaxY);
            Assert.AreEqual(src.Taps.Count, c.Taps.Count);
            for (int i = 0; i < c.Taps.Count; i++) Assert.AreEqual(src.Taps[i].Time, c.Taps[i].Time);
            Assert.AreEqual(src.Sections.Count, c.Sections.Count);
        }

        [Test]
        public void Layout_IsDeterministicPerSong()
        {
            var a = CirclePattern.Layout(Source(), "dance", MaxX, MaxY);
            var b = CirclePattern.Layout(Source(), "dance", MaxX, MaxY);
            var other = CirclePattern.Layout(Source(), "wave", MaxX, MaxY);
            Assert.IsTrue(a.Taps.SequenceEqual(b.Taps));
            Assert.IsFalse(a.Taps.SequenceEqual(other.Taps));
        }

        [Test]
        public void Layout_StaysInBounds_AndSeparatesNotes()
        {
            foreach (var key in new[] { "demo", "dance", "dnb", "edm", "intro", "wave" })
            {
                var c = CirclePattern.Layout(Source(), key, MaxX, MaxY);
                for (int i = 0; i < c.Taps.Count; i++)
                {
                    var n = c.Taps[i];
                    Assert.LessOrEqual(Math.Abs(n.X), MaxX + 1e-5, key);
                    Assert.LessOrEqual(Math.Abs(n.Y), MaxY + 1e-5, key);
                    if (i == 0) continue;
                    var p = c.Taps[i - 1];
                    double d = Math.Sqrt((n.X - p.X) * (n.X - p.X) + (n.Y - p.Y) * (n.Y - p.Y));
                    // 이어지는 노트(동시치기 포함)는 원이 겹치지 않을 만큼 떨어져 있다
                    Assert.GreaterOrEqual(d, CirclePattern.MinSeparation - 1e-4, $"{key} #{i}");
                }
            }
        }

        [Test]
        public void Layout_SpreadsAcrossTheField()
        {
            var c = CirclePattern.Layout(Source(), "demo", MaxX, MaxY);
            Assert.Greater(c.Taps.Max(n => n.X) - c.Taps.Min(n => n.X), MaxX);   // 좌우로 충분히 움직인다
            Assert.Greater(c.Taps.Max(n => n.Y) - c.Taps.Min(n => n.Y), MaxY * 0.6);
        }
    }
}
