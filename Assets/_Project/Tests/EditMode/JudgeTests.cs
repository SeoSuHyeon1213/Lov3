using NUnit.Framework;
using Rhythm.Core;

namespace Rhythm.Tests
{
    public class JudgeTests
    {
        static readonly JudgeWindows W = JudgeWindows.Default;

        [TestCase(0.000, Grade.Perfect)]
        [TestCase(0.045, Grade.Perfect)]
        [TestCase(-0.045, Grade.Perfect)]
        [TestCase(0.0451, Grade.Great)]
        [TestCase(-0.090, Grade.Great)]
        [TestCase(0.091, Grade.Good)]
        [TestCase(-0.130, Grade.Good)]
        [TestCase(0.131, Grade.Miss)]
        public void GradeOf_UsesSymmetricWindows(double delta, Grade expected)
        {
            Assert.AreEqual(expected, Judge.GradeOf(delta, W));
        }

        [Test]
        public void Press_ReportsEarlyAndLate()
        {
            var chart = new Chart(new[] { new TapNote(1.0), new TapNote(2.0) });
            var s = new TapJudgeSession(chart, W);

            var early = s.Press(0.97).Value;
            var late = s.Press(2.05).Value;

            Assert.IsTrue(early.IsEarly);
            Assert.AreEqual(-0.03, early.Delta, 1e-9);
            Assert.IsTrue(late.IsLate);
            Assert.AreEqual(Grade.Great, late.Grade);
        }

        [Test]
        public void Press_OutsideAnyWindow_IsStrayAndDoesNotConsumeNote()
        {
            var chart = new Chart(new[] { new TapNote(1.0) });
            var s = new TapJudgeSession(chart, W);

            Assert.IsNull(s.Press(0.5));
            Assert.AreEqual(1, s.StrayPresses);
            Assert.AreEqual(Grade.Perfect, s.Press(1.0).Value.Grade);
        }

        [Test]
        public void Press_HitsEarliestPendingNoteInWindow()
        {
            // 0.1초 간격의 두 노트: 둘 다 범위 안이면 먼저 오는 노트를 친다
            var chart = new Chart(new[] { new TapNote(1.0), new TapNote(1.1) });
            var s = new TapJudgeSession(chart, W);

            Assert.AreEqual(0, s.Press(1.08).Value.NoteIndex);
            Assert.AreEqual(1, s.Press(1.10).Value.NoteIndex);
        }

        [Test]
        public void Advance_WaitsForMissGraceBeforeMissing()
        {
            var chart = new Chart(new[] { new TapNote(1.0) });
            var s = new TapJudgeSession(chart, W, missGrace: 0.1);

            s.Advance(1.0 + W.Good + 0.05); // 판정 범위는 지났지만 아직 늦게 도착할 입력을 기다린다
            Assert.IsFalse(s.IsComplete);

            // 1.12초에 눌린 입력이 프레임 지연으로 늦게 도착해도 정상 판정된다
            Assert.AreEqual(Grade.Good, s.Press(1.12).Value.Grade);
        }

        [Test]
        public void Advance_MissesNoteAfterGrace()
        {
            var chart = new Chart(new[] { new TapNote(1.0) });
            var s = new TapJudgeSession(chart, W, missGrace: 0.1);

            s.Advance(1.0 + W.Good + 0.1 + 0.001);
            Assert.IsTrue(s.IsComplete);
            Assert.AreEqual(Grade.Miss, s.ResultsByNote()[0].Grade);
        }

        [Test]
        public void Chart_SortsNotesByTime()
        {
            var chart = new Chart(new[] { new TapNote(2.0), new TapNote(1.0), new TapNote(1.5) });
            Assert.AreEqual(1.0, chart.Taps[0].Time);
            Assert.AreEqual(2.0, chart.Taps[2].Time);
        }

        [Test]
        public void ClickTrack_HasNoAccumulatedDrift()
        {
            var chart = ChartFactory.ClickTrack(bpm: 138, beats: 1000, firstBeat: 2.0);
            Assert.AreEqual(2.0 + 999 * 60.0 / 138, chart.Taps[999].Time, 1e-12);
        }

        [Test]
        public void TimingStats_MeanAndStdDev()
        {
            var records = new[]
            {
                new JudgeRecord(0, Grade.Perfect, -0.02),
                new JudgeRecord(1, Grade.Perfect, 0.02),
                new JudgeRecord(2, Grade.Miss, 0),
            };
            var s = TimingStats.From(records);
            Assert.AreEqual(2, s.Hits);
            Assert.AreEqual(1, s.Misses);
            Assert.AreEqual(0.0, s.MeanDelta, 1e-12);
            Assert.AreEqual(0.02, s.StdDev, 1e-12);
        }
    }
}
