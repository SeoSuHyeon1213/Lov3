using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Rhythm.Core;
using Rhythm.Gameplay;
using Rhythm.Save;
using Rhythm.Songs;

namespace Rhythm.Tests
{
    /// <summary>고스트 대전: 점수 규칙 버전, 채보 지문, 샘플 고스트 재현성, 곡 위치 기반 고스트 점수(되감기·재도전), 기록 분리.</summary>
    public sealed class GhostTests
    {
        static SongChartFile Edm => SongChartFile.FromJson(File.ReadAllText("Assets/_Project/Songs/Charts/edm.json"));

        static Chart Chart(int n, double spacing = 0.5)
        {
            var taps = new List<TapNote>();
            for (int i = 0; i < n; i++) taps.Add(new TapNote(10 + i * spacing, (i % 4) * 0.5f - 0.75f));
            return new Chart(taps);
        }

        [Test]
        public void ScoreRules_Version1_IsPinnedToCurrentRules()
        {
            // 이 값이 바뀌면 ScoreRules.Version을 올리고 이 테스트를 새 값으로 고친다(이전 기록·고스트와 섞이지 않게).
            Assert.AreEqual(1, ScoreRules.Version);
            Assert.AreEqual(new[] { 1000, 700, 300, 0 }, new[] { ScoreKeeper.PointsOf(Grade.Perfect), ScoreKeeper.PointsOf(Grade.Great), ScoreKeeper.PointsOf(Grade.Good), ScoreKeeper.PointsOf(Grade.Miss) });
            var w = JudgeWindows.Default;
            Assert.AreEqual(new[] { 0.045, 0.090, 0.130 }, new[] { w.Perfect, w.Great, w.Good });
            Assert.AreEqual(0.1, ScoreRules.MissGrace);
            Assert.AreEqual(1_000_000, ScoreKeeper.MaxDisplayScore);
        }

        [Test]
        public void ChartVersion_IsStable_AndChangesWithAnyNote()
        {
            var a = Chart(20);
            Assert.AreEqual(ChartVersion.Of(a), ChartVersion.Of(Chart(20)));
            var taps = new List<TapNote>(a.Taps);
            taps[7] = new TapNote(taps[7].Time + 0.001, taps[7].X);
            Assert.AreNotEqual(ChartVersion.Of(a), ChartVersion.Of(new Chart(taps)), "1ms 이동");
            taps = new List<TapNote>(a.Taps);
            taps[3] = new TapNote(taps[3].Time, taps[3].X + 0.5f);
            Assert.AreNotEqual(ChartVersion.Of(a), ChartVersion.Of(new Chart(taps)), "위치 변경");
            Assert.AreNotEqual(ChartVersion.Of(a), ChartVersion.Of(Chart(21)), "노트 추가");
            Assert.AreEqual(8, ChartVersion.Of(a).Length);
        }

        [Test]
        public void EdmChartVersion_IsDifferentPerDifficulty_AndFromPreReviewChart()
        {
            var f = Edm;
            string easy = ChartVersion.Of(f.ToChart("쉬움")), hard = ChartVersion.Of(f.ToChart("어려움"));
            Assert.AreNotEqual(easy, hard);
            // 싱크 검수 전 EDM 채보(Reviews/)와 버전이 다르다 → 그때의 기록은 지금 채보와 비교되지 않는다
            var before = SongChartFile.FromJson(File.ReadAllText("../Lov3/Reviews/edm.before-sync-review.json"));
            Assert.AreNotEqual(ChartVersion.Of(before.ToChart("어려움")), hard);
            Assert.AreNotEqual(ChartVersion.Of(before.ToChart("쉬움")), easy);
            // 후렴 개편 전 채보(2026-12-04)와도 버전이 다르다 → 개편 전 최고 기록 파일은 그대로 남고 새 채보와 비교되지 않는다
            var beforeRework = SongChartFile.FromJson(File.ReadAllText("../Lov3/Reviews/edm.before-chorus-rework.json"));
            Assert.AreEqual("f76ed77b", ChartVersion.Of(beforeRework.ToChart("쉬움")), "개편 전 쉬움 버전(기록 파일 이름)");
            Assert.AreEqual("faa77290", ChartVersion.Of(beforeRework.ToChart("어려움")), "개편 전 어려움 버전");
            Assert.AreNotEqual(ChartVersion.Of(beforeRework.ToChart("어려움")), hard);
            Assert.AreNotEqual(ChartVersion.Of(beforeRework.ToChart("쉬움")), easy);
            // 도입 익히기 추가 전 채보(2026-12-05)와도 다르다 → 그 버전(09a12bf2/c77f9bd6)의 최고 기록 파일은 남고 새 채보와 비교되지 않는다
            var beforeIntro = SongChartFile.FromJson(File.ReadAllText("../Lov3/Reviews/edm.before-intro-teach.json"));
            Assert.AreEqual("09a12bf2", ChartVersion.Of(beforeIntro.ToChart("쉬움")), "도입 추가 전 쉬움 버전");
            Assert.AreEqual("c77f9bd6", ChartVersion.Of(beforeIntro.ToChart("어려움")), "도입 추가 전 어려움 버전");
            Assert.AreNotEqual(ChartVersion.Of(beforeIntro.ToChart("쉬움")), easy);
            Assert.AreNotEqual(ChartVersion.Of(beforeIntro.ToChart("어려움")), hard);
        }

        [Test]
        public void SampleGhost_IsReproducible_AndExplicitlySample()
        {
            var c = Chart(80, 0.2);
            string v = ChartVersion.Of(c);
            var g1 = GhostFactory.Sample(c, "edm", "어려움", "lane", v);
            var g2 = GhostFactory.Sample(c, "edm", "어려움", "lane", v);
            Assert.AreEqual(g1.grades, g2.grades);
            Assert.AreEqual(g1.deltas, g2.deltas);
            Assert.IsTrue(g1.isSample);
            Assert.AreEqual(GhostFactory.SampleName, g1.name);
            Assert.AreEqual(ScoreRules.Version, g1.ruleVersion);
            var other = GhostFactory.Sample(c, "edm", "어려움", "circle", v);
            Assert.AreNotEqual(g1.deltas, other.deltas, "모드마다 다른 기록");

            // 등급은 오차와 판정 범위로부터(Miss 제외)
            for (int i = 0; i < g1.grades.Length; i++)
                if (g1.grades[i] != (int)Grade.Miss)
                    Assert.AreEqual((int)Judge.GradeOf(g1.deltas[i], JudgeWindows.Default), g1.grades[i]);
        }

        [Test]
        public void Ghost_MatchesOnlySameSongDifficultyStyleChartAndRules()
        {
            var c = Chart(10);
            string v = ChartVersion.Of(c);
            var g = GhostFactory.Sample(c, "edm", "쉬움", "lane", v);
            Assert.IsTrue(g.Matches("edm", "쉬움", "lane", v));
            Assert.IsFalse(g.Matches("edm", "어려움", "lane", v));
            Assert.IsFalse(g.Matches("edm", "쉬움", "circle", v));
            Assert.IsFalse(g.Matches("dance", "쉬움", "lane", v));
            Assert.IsFalse(g.Matches("edm", "쉬움", "lane", "deadbeef"));
            g.ruleVersion = ScoreRules.Version + 1;
            Assert.IsFalse(g.Matches("edm", "쉬움", "lane", v), "다른 점수 규칙");
        }

        [Test]
        public void GhostRun_ScoreFollowsSongPosition_IgnoresRewind_AndResetsOnRetry()
        {
            var c = Chart(40);
            var rec = GhostFactory.Sample(c, "edm", "쉬움", "lane", ChartVersion.Of(c));
            var run = new GhostRun(rec, c);
            Assert.AreEqual(0, run.Score);

            int prev = 0;
            for (double t = 9; t <= 31; t += 0.05)
            {
                run.Advance(t);
                Assert.GreaterOrEqual(run.Score, prev, "곡이 앞으로 갈수록 줄지 않는다");
                Assert.AreEqual(run.ScoreAt(t), run.Score, "곡 위치만으로 정해진다");
                prev = run.Score;
            }
            // 일시정지 재개의 1초 되감기: 점수가 줄거나 다시 더해지지 않는다
            run.Reset();
            run.Advance(20.0);
            int at20 = run.Score, judged = run.JudgedCount;
            run.Advance(19.0);
            Assert.AreEqual(at20, run.Score);
            run.Advance(20.0);
            Assert.AreEqual(at20, run.Score);
            Assert.AreEqual(judged, run.JudgedCount);
            run.Advance(20.6);
            Assert.GreaterOrEqual(run.Score, at20);

            // 끝 = 고스트 기록 전체를 ScoreKeeper로 채점한 값과 같다
            run.Finish();
            var keeper = new ScoreKeeper(c.Taps.Count);
            for (int i = 0; i < rec.grades.Length; i++) keeper.Add(new JudgeRecord(i, (Grade)rec.grades[i], rec.deltas[i]));
            Assert.AreEqual(keeper.DisplayScore, run.Score);
            Assert.AreEqual(keeper.DisplayScore, run.FinalScore);

            // 다시 도전
            run.Reset();
            Assert.AreEqual(0, run.Score);
            run.Advance(20.0);
            Assert.AreEqual(at20, run.Score, "재도전에서도 같은 위치면 같은 점수");
        }

        [Test]
        public void GhostRun_MissIsCountedWhenPlayersMissWouldBeFinal()
        {
            var c = Chart(1);
            var rec = GhostFactory.Sample(c, "x", "쉬움", "lane", ChartVersion.Of(c));
            rec.grades[0] = (int)Grade.Miss; rec.deltas[0] = 0;
            var run = new GhostRun(rec, c);
            run.Advance(10 + ScoreRules.MissGrace + JudgeWindows.Default.Good - 0.001);
            Assert.AreEqual(0, run.JudgedCount);
            run.Advance(10 + ScoreRules.MissGrace + JudgeWindows.Default.Good + 0.001);
            Assert.AreEqual(1, run.JudgedCount);

            rec.grades[0] = (int)Grade.Great; rec.deltas[0] = 0.06f;
            run = new GhostRun(rec, c);
            run.Advance(10.059);
            Assert.AreEqual(0, run.Score);
            run.Advance(10.061);
            Assert.AreEqual(700_000, run.Score, "히트는 노트 + 오차 시각에");
        }

        [Test]
        public void EdmSampleGhosts_AreBeatableButNotTrivial_InBothModesAndDifficulties()
        {
            var f = Edm;
            foreach (var diff in new[] { "쉬움", "어려움" })
                foreach (var style in new[] { PlayStyle.Lane, PlayStyle.Circle })
                {
                    var c = f.ToChart(diff);
                    string v = ChartVersion.Of(c);
                    if (style == PlayStyle.Circle) c = CirclePattern.Layout(c, "edm", CircleLayout.MaxX, CircleLayout.MaxY);
                    var run = new GhostRun(GhostFactory.Sample(c, "edm", diff, PlayStyles.StyleName(style), v), c);
                    TestContext.WriteLine($"{diff} {style}: 고스트 {run.FinalScore:N0}, 채보 {v}");
                    Assert.That(run.FinalScore, Is.InRange(780_000, 960_000));
                    Assert.AreEqual(run.FinalScore, new GhostRun(GhostFactory.Sample(c, "edm", diff, PlayStyles.StyleName(style), v), c).FinalScore);
                }
        }

        [Test]
        public void Versus_OutcomeAndDiffText()
        {
            Assert.AreEqual(VersusOutcome.Win, Versus.Outcome(900_001, 900_000));
            Assert.AreEqual(VersusOutcome.Lose, Versus.Outcome(1, 2));
            Assert.AreEqual(VersusOutcome.Draw, Versus.Outcome(5, 5));
            Assert.AreEqual("+12,340 앞섬", Versus.DiffText(12340));
            Assert.AreEqual("−3,200 뒤짐", Versus.DiffText(-3200));
            Assert.AreEqual("동점", Versus.DiffText(0));
        }

        // ---------- 개인 최고 기록: 버전 분리 ----------

        string dir;

        [SetUp]
        public void UseTempDir()
        {
            dir = Path.Combine(Path.GetTempPath(), "lov3_best_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            BestRecordStore.Directory = dir;
        }

        [TearDown]
        public void RestoreDir()
        {
            BestRecordStore.Directory = null;
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void BestRecord_IsVersioned_LegacyFileIsNeverReadOrTouched()
        {
            string key = BestRecordStore.KeyOf("edm", "어려움");
            string legacy = BestRecordStore.LegacyPathOf(key);
            string legacyJson = "{\"key\":\"" + key + "\",\"score\":999999,\"maxCombo\":91,\"cumulative\":[],\"savedAtUtc\":\"old\"}";
            File.WriteAllText(legacy, legacyJson);

            Assert.IsTrue(BestRecordStore.HasLegacy(key));
            Assert.IsNull(BestRecordStore.Load(key, "aaaa1111"), "버전 없는 이전 기록은 비교하지 않는다");

            Assert.IsTrue(BestRecordStore.SaveIfBetter(new BestRecord { key = key, score = 500_000, cumulative = new long[0], chartVersion = "aaaa1111" }));
            Assert.AreEqual(legacyJson, File.ReadAllText(legacy), "이전 파일은 그대로");
            Assert.AreEqual(500_000, BestRecordStore.Load(key, "aaaa1111").score);

            // 채보가 바뀌면 다른 파일: 이전 채보 기록이 섞이지 않는다
            Assert.IsNull(BestRecordStore.Load(key, "bbbb2222"));
            Assert.IsTrue(BestRecordStore.SaveIfBetter(new BestRecord { key = key, score = 400_000, cumulative = new long[0], chartVersion = "bbbb2222" }));
            Assert.AreEqual(500_000, BestRecordStore.Load(key, "aaaa1111").score);
            Assert.AreEqual(400_000, BestRecordStore.Load(key, "bbbb2222").score);

            // 낮은 점수는 저장하지 않고, 높은 점수는 교체(이전 내용은 .bak)
            Assert.IsFalse(BestRecordStore.SaveIfBetter(new BestRecord { key = key, score = 450_000, cumulative = new long[0], chartVersion = "aaaa1111" }));
            Assert.IsTrue(BestRecordStore.SaveIfBetter(new BestRecord { key = key, score = 600_000, cumulative = new long[0], chartVersion = "aaaa1111" }));
            Assert.AreEqual(600_000, BestRecordStore.Load(key, "aaaa1111").score);
            Assert.IsTrue(File.Exists(BestRecordStore.PathOf(key, "aaaa1111") + ".bak"));
            Assert.IsFalse(File.Exists(BestRecordStore.PathOf(key, "aaaa1111") + ".tmp"));

            // 버전이 비면 저장하지 않는다
            Assert.IsFalse(BestRecordStore.SaveIfBetter(new BestRecord { key = key, score = 1, cumulative = new long[0] }));
            Assert.AreEqual(legacyJson, File.ReadAllText(legacy));
        }

        [Test]
        public void BestRecord_OtherRuleVersionInFile_IsNotCompared()
        {
            string key = BestRecordStore.KeyOf("edm", "쉬움");
            string path = BestRecordStore.PathOf(key, "cccc3333");
            File.WriteAllText(path, "{\"key\":\"" + key + "\",\"score\":5,\"chartVersion\":\"cccc3333\",\"ruleVersion\":0}");
            Assert.IsNull(BestRecordStore.Load(key, "cccc3333"));
        }
    }
}
