using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Rhythm.Core;
using Rhythm.Gameplay;
using Rhythm.Songs;
using Rhythm.UI;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>
    /// 놓친 구간 연습: 결과의 가장 많이 놓친 구간(RunReport.MostMissed)을 원래 채보에서 그대로 잘라(배치 유지) 약 2박 전부터 준비하고,
    /// 마지막 판정 유예까지 판정한다. 결과 화면 버튼(이 구간 연습 / 다시 연습 / 전체 판 다시).
    /// </summary>
    public sealed class PracticeTests
    {
        static SongChartFile Edm() => SongChartFile.FromJson(File.ReadAllText("Assets/_Project/Songs/Charts/edm.json"));

        static RunReport ReportWithMisses(Chart c, params int[] missed)
        {
            var set = new HashSet<int>(missed);
            var recs = new List<JudgeRecord>();
            for (int i = 0; i < c.Taps.Count; i++) recs.Add(set.Contains(i) ? new JudgeRecord(i, Grade.Miss, 0) : new JudgeRecord(i, Grade.Perfect, 0.004));
            return RunReport.From(c, recs);
        }

        [Test]
        public void Plan_CopiesTheLaidOutCircleNotes_WithoutRelayout([Values("쉬움", "어려움")] string diff)
        {
            var f = Edm();
            var laid = CirclePattern.Layout(f.ToChart(diff), "edm", CircleLayout.MaxX, CircleLayout.MaxY);
            // 후렴 가운데 몇 노트를 놓쳤다고 하자
            int a = laid.Taps.Count / 2, b = a + 3;
            var w = ReportWithMisses(laid, a, a + 1, b).MostMissed.Value;
            var plan = PracticePlan.Make(laid, w.Start, w.End, f.beats, f.bpm, f.firstBeat, JudgeWindows.Default, 0.1);
            Assert.IsNotNull(plan);
            Assert.AreEqual(w.Notes, plan.NoteCount, "구간 안 전체 노트(놓친 것 사이의 노트 포함)");
            for (int k = 0; k < plan.NoteCount; k++)
            {
                var src = laid.Taps[plan.SourceIndices[k]];
                var n = plan.Chart.Taps[k];
                Assert.AreEqual(src.Time, n.Time, 0, "시각 그대로");
                Assert.AreEqual(src.X, n.X, 0, "원 위치 그대로(다시 배치 안 함)");
                Assert.AreEqual(src.Y, n.Y, 0);
            }
            CollectionAssert.AreEqual(Enumerable.Range(plan.SourceIndices[0], plan.NoteCount), plan.SourceIndices, "연속 구간");
            Assert.AreEqual(laid.Sections.Count, plan.Chart.Sections.Count, "구간(후렴 조명)은 원래 곡 그대로");
            Assert.AreEqual(laid.CircleRule, plan.Chart.CircleRule);
        }

        [Test]
        public void Plan_PrepStartsTwoBeatsEarly_OnTheSongBeatGrid_AndKeepsTheLastGrace()
        {
            var f = Edm();
            var chart = f.ToChart("어려움");
            int i = 40;
            var n = chart.Taps[i];
            var plan = PracticePlan.Make(chart, n.Time, n.Time, f.beats, f.bpm, f.firstBeat, JudgeWindows.Default, 0.1);
            double beatAtFirst = PracticePlan.BeatAt(n.Time, f.beats, f.bpm, f.firstBeat);
            Assert.AreEqual(beatAtFirst - 2, PracticePlan.BeatAt(plan.PrepStart, f.beats, f.bpm, f.firstBeat), 1e-6, "곡 박 격자로 2박 전");
            Assert.That(n.Time - plan.PrepStart, Is.InRange(2 * 60 / f.bpm * 0.9, 2 * 60 / f.bpm * 1.1), "약 2박(150 BPM ≈ 0.8초)");
            Assert.AreEqual(n.Time + JudgeWindows.Default.Good + 0.1, plan.JudgeEnd, 1e-9, "마지막 판정 유예(Good + Miss 유예) 그대로");
            // 박 위치 ↔ 시각은 서로 역(격자 안·밖)
            foreach (var t in new[] { f.beats[0] - 3.0, f.beats[5] + 0.123, f.beats[f.beats.Length - 1] + 2.0 })
                Assert.AreEqual(t, PracticePlan.TimeAtBeat(PracticePlan.BeatAt(t, f.beats, f.bpm, f.firstBeat), f.beats, f.bpm, f.firstBeat), 1e-9);
        }

        [Test]
        public void Plan_SingleMiss_PracticesThatNote_AndItsChordPartner()
        {
            var taps = new List<TapNote> { new TapNote(1.0, -0.5f), new TapNote(1.5, -0.5f), new TapNote(1.5, 0.5f), new TapNote(2.0, 0f) };
            var c = new Chart(taps);
            var w = ReportWithMisses(c, 1).MostMissed.Value;
            Assert.AreEqual(w.Start, w.End, 0, "한 노트만 놓침");
            var plan = PracticePlan.Make(c, w.Start, w.End, null, 120, 0.5, JudgeWindows.Default, 0.1);
            Assert.AreEqual(2, plan.NoteCount, "같은 시각 동시치기는 함께");
            CollectionAssert.AreEqual(new[] { 1, 2 }, plan.SourceIndices);
            Assert.AreEqual(0.5, plan.PrepStart, 1e-9, "120 BPM 2박 = 1초 전");
        }

        [Test]
        public void Plan_FirstNotes_KeepSilentLeadIn_BeforeAudioStart()
        {
            // 첫 노트가 곡 0.6초: 2박(1초) 전은 음수 → 원래 판처럼 무음 앞부분으로 시작(음원은 0초부터 그대로)
            var c = ChartFactory.Demo(120, 0.6);
            var plan = PracticePlan.Make(c, c.Taps[0].Time, c.Taps[0].Time, null, 120, 0.6, JudgeWindows.Default, 0.1);
            Assert.Less(plan.PrepStart, 0);
            Assert.AreEqual(c.Taps[0].Time - 1.0, plan.PrepStart, 1e-9);
            Assert.IsNull(PracticePlan.Make(c, 100, 101, null, 120, 0.6, JudgeWindows.Default, 0.1), "구간에 노트가 없으면 연습 없음");
        }

        [Test]
        public void ResultScreen_OffersPractice_OnlyWithMisses_AndPracticeResultOffersFullRun()
        {
            var canvasGo = new GameObject("PracticeTestCanvas", typeof(Canvas));
            try
            {
                var rs = new GameObject("Result").AddComponent<ResultScreen>();
                rs.transform.SetParent(canvasGo.transform, false);
                rs.Build(rs.transform);
                var c = new Chart(new[] { new TapNote(10), new TapNote(10.5), new TapNote(11) });
                var info = new ResultScreen.Info { Caption = "EDM", NoteCount = 3, Miss = 1, Style = PlayStyle.Lane, SongStart = 9, SongEnd = 11, Report = ReportWithMisses(c, 1), CanPractice = true, GhostName = "NOVA", GhostScore = 1 };
                rs.Show(info);
                Assert.IsTrue(rs.PracticeOffered, "놓친 구간이 있으면 '이 구간 연습'");
                Assert.IsFalse(rs.FullRunOffered);
                StringAssert.Contains("같은 상대", rs.RetryText);

                info.Report = ReportWithMisses(c); info.Miss = 0;
                rs.Show(info);
                Assert.IsFalse(rs.PracticeOffered, "놓친 노트가 없으면 버튼 없음");

                info = new ResultScreen.Info { Caption = "구간 연습", NoteCount = 1, Report = ReportWithMisses(c, 1), IsPractice = true, FullRunLabel = "같은 상대와 전체 대전  (F)", SongStart = 9, SongEnd = 11 };
                rs.Show(info);
                Assert.IsFalse(rs.PracticeOffered, "연습 결과에서는 '다시 연습'이 주 버튼");
                Assert.IsTrue(rs.FullRunOffered);
                Assert.AreEqual("같은 상대와 전체 대전  (F)", rs.FullRunText);
                StringAssert.Contains("다시 연습", rs.RetryText);
                StringAssert.Contains("저장 안 함", rs.BestChipText, "연습임과 기록 미저장을 분명히");
                Assert.AreEqual("", rs.VersusText, "연습 판에는 승패 없음");
            }
            finally { Object.DestroyImmediate(canvasGo); }
        }

        static List<JudgeRecord> PracticeRecords(int count, params int[] missedPracticeIdx)
        {
            var set = new HashSet<int>(missedPracticeIdx);
            var recs = new List<JudgeRecord>();
            for (int i = 0; i < count; i++) recs.Add(set.Contains(i) ? new JudgeRecord(i, Grade.Miss, 0) : new JudgeRecord(i, Grade.Great, 0.05));
            return recs;
        }

        /// <summary>
        /// 같은 대상 노트 비교: 연습 채보 번호를 SourceIndices로 원래 번호에 맞춘다. 개선·악화·동일, 원래 Miss 0개인 노트(새로 놓침),
        /// 대상 밖 원래 Miss는 세지 않음, 다시 연습해도 기준(원래 판)이 그대로.
        /// </summary>
        [Test]
        public void Comparison_MatchesSameTargetNotes_AgainstTheOriginalRun()
        {
            // 원래 채보 10노트, 연습 대상 = 원래 3·4·5·6(4·5 동시치기). 원래 판 Miss = 1(대상 밖)·3·4·6
            var src = new[] { 3, 4, 5, 6 };
            int[] origMiss = { 1, 3, 4, 6 };

            var better = PracticeComparison.Of(src, origMiss, PracticeRecords(4, 1));      // 원래 4번만 다시 놓침
            Assert.AreEqual(4, better.Targets); Assert.AreEqual(3, better.OriginalMisses, "대상 밖 1번은 세지 않음");
            Assert.AreEqual(1, better.PracticeMisses); Assert.AreEqual(1, better.StillMissed); Assert.AreEqual(0, better.NewlyMissed);
            Assert.AreEqual(2, better.Recovered); Assert.AreEqual(-2, better.Change); Assert.AreEqual("개선", ResultScreen.CompareWord(better));

            var worse = PracticeComparison.Of(src, origMiss, PracticeRecords(4, 0, 1, 2, 3)); // 원래 5번(원래 Miss 0개인 노트)까지 놓침
            Assert.AreEqual(4, worse.PracticeMisses); Assert.AreEqual(3, worse.StillMissed); Assert.AreEqual(1, worse.NewlyMissed);
            Assert.AreEqual(1, worse.Change); Assert.AreEqual("악화", ResultScreen.CompareWord(worse));

            var same = PracticeComparison.Of(src, origMiss, PracticeRecords(4, 0, 2, 3));    // 수는 같다: 원래 5번 새로 놓침, 4번 회복
            Assert.AreEqual(3, same.PracticeMisses); Assert.AreEqual(0, same.Change); Assert.AreEqual(1, same.NewlyMissed); Assert.AreEqual(1, same.Recovered);
            Assert.AreEqual("동일", ResultScreen.CompareWord(same));

            var clean = PracticeComparison.Of(src, origMiss, PracticeRecords(4));
            Assert.AreEqual(0, clean.PracticeMisses); Assert.AreEqual(3, clean.Recovered);

            // 실제 계획: 원래 판 Miss 집합 → 연습 판 판정. 두 번째 연습도 같은 원래 기준과 비교한다.
            var c = Edm().ToChart("쉬움");
            var orig = ReportWithMisses(c, 20, 22);
            var w = orig.MostMissed.Value;
            var plan = PracticePlan.Make(c, w.Start, w.End, null, 150, 0, JudgeWindows.Default, 0.15);
            int[] originalMissed = { 20, 22 };
            var first = plan.Compare(originalMissed, PracticeRecords(plan.NoteCount, plan.SourceIndices.ToList().IndexOf(22)));
            var second = plan.Compare(originalMissed, PracticeRecords(plan.NoteCount));
            Assert.AreEqual(plan.NoteCount, first.Targets);
            Assert.AreEqual(2, first.OriginalMisses); Assert.AreEqual(1, first.PracticeMisses); Assert.AreEqual(1, first.StillMissed);
            Assert.AreEqual(2, second.OriginalMisses, "다시 연습해도 기준은 원래 판"); Assert.AreEqual(0, second.PracticeMisses);
        }

        [Test]
        public void ResultScreen_PracticeShowsMissComparison_InsteadOfVersus()
        {
            var canvasGo = new GameObject("PracticeCompareCanvas", typeof(Canvas));
            try
            {
                var rs = new GameObject("Result").AddComponent<ResultScreen>();
                rs.transform.SetParent(canvasGo.transform, false);
                rs.Build(rs.transform);
                var c = new Chart(new[] { new TapNote(10), new TapNote(10.5), new TapNote(11) });
                var info = new ResultScreen.Info { Caption = "구간 연습", NoteCount = 3, Miss = 1, Report = ReportWithMisses(c, 1), IsPractice = true, SongStart = 9, SongEnd = 11,
                    Comparison = new PracticeComparison(3, 3, 1, 1, 0) };
                rs.Show(info);
                StringAssert.StartsWith("개선 | Miss 3 → 1", rs.VersusText);
                StringAssert.Contains("원래 판 → 이번", rs.VersusText);
                StringAssert.Contains("같은 노트 3개 · 2개 줄임", rs.VersusText);
                Assert.IsFalse(rs.VersusText.Contains("승리") || rs.VersusText.Contains("패배"), "연습은 승패 없음");
                StringAssert.Contains("다시 놓침 1 · 새로 놓침 0", rs.MissNoteText);

                info.Comparison = new PracticeComparison(3, 1, 2, 1, 1); info.Miss = 2; info.Report = ReportWithMisses(c, 0, 1);
                rs.Show(info);
                StringAssert.StartsWith("악화 | Miss 1 → 2", rs.VersusText);
                StringAssert.Contains("1개 늘어남", rs.VersusText);
                StringAssert.Contains("새로 놓침 1", rs.MissNoteText);

                info.Comparison = new PracticeComparison(3, 2, 0, 0, 0); info.Miss = 0; info.Report = ReportWithMisses(c);
                rs.Show(info);
                StringAssert.StartsWith("개선 | Miss 2 → 0", rs.VersusText);
                Assert.IsFalse(rs.MissNoteText.Contains("다시 놓침"), "놓친 노트가 없으면 둘째 줄 없음");

                info.Comparison = new PracticeComparison(3, 1, 1, 0, 1); info.Miss = 1; info.Report = ReportWithMisses(c, 2);
                rs.Show(info);
                StringAssert.StartsWith("동일 | Miss 1 → 1", rs.VersusText);
                StringAssert.Contains("변화 없음", rs.VersusText);
            }
            finally { Object.DestroyImmediate(canvasGo); }
        }
    }
}
