using System.Collections.Generic;
using NUnit.Framework;
using Rhythm.Core;
using Rhythm.Gameplay;
using Rhythm.UI;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>결과 화면 분석(RunReport), 판정 글자(JudgeText), 한글 글꼴 로드.</summary>
    public sealed class ResultUiTests
    {
        static Chart Chart(int n, double spacing = 0.5, IEnumerable<Section> sections = null)
        {
            var taps = new List<TapNote>();
            for (int i = 0; i < n; i++) taps.Add(new TapNote(10 + i * spacing, 0));
            return new Chart(taps, sections);
        }

        [Test]
        public void Report_SplitsEarlyLateExact_ByRoundedMs()
        {
            var c = Chart(6);
            var recs = new[]
            {
                new JudgeRecord(0, Grade.Perfect, -0.020),
                new JudgeRecord(1, Grade.Perfect, -0.0004), // 0ms로 반올림 → 정확
                new JudgeRecord(2, Grade.Perfect, 0.0004),
                new JudgeRecord(3, Grade.Great, 0.060),
                new JudgeRecord(4, Grade.Good, 0.120),
                new JudgeRecord(5, Grade.Miss, 0),
            };
            var r = RunReport.From(c, recs);
            Assert.AreEqual(5, r.Hits); Assert.AreEqual(1, r.Misses);
            Assert.AreEqual(1, r.Early); Assert.AreEqual(2, r.Late); Assert.AreEqual(2, r.Exact);
            Assert.AreEqual(0.0004, r.MedianDelta, 1e-9);
            Assert.AreEqual((-0.020 - 0.0004 + 0.0004 + 0.060 + 0.120) / 5, r.MeanDelta, 1e-9);
            int sum = 0; foreach (var v in r.Histogram) sum += v;
            Assert.AreEqual(5, sum, "히트만 분포에 들어간다");
            Assert.AreEqual(2, r.Histogram[RunReport.HistogramBins / 2], "가운데 칸 = −10~+10ms");
            Assert.AreEqual(1, r.Histogram[RunReport.HistogramBins - 1], "+120ms는 마지막 칸");
        }

        [Test]
        public void Report_NoSamples_IsHandled()
        {
            var c = Chart(4);
            var allMiss = RunReport.From(c, new[] { new JudgeRecord(0, Grade.Miss, 0), new JudgeRecord(1, Grade.Miss, 0) });
            Assert.IsFalse(allMiss.HasTimingSample);
            Assert.IsTrue(double.IsNaN(allMiss.MeanDelta));
            Assert.IsTrue(allMiss.MostMissed.HasValue);

            var clean = RunReport.From(c, new[] { new JudgeRecord(0, Grade.Perfect, 0.001) });
            Assert.IsTrue(clean.HasTimingSample);
            Assert.IsFalse(clean.MostMissed.HasValue, "Miss가 없으면 놓친 구간 없음");

            var empty = RunReport.From(c, new JudgeRecord[0]);
            Assert.IsFalse(empty.HasTimingSample);
            Assert.IsFalse(empty.MostMissed.HasValue);
        }

        [Test]
        public void Report_FindsDensestMissWindow_WithSection()
        {
            // 노트 0.5초 간격(10.0 ~ 29.5초). 구간: 도입 10~20, 후렴 20~30
            var c = Chart(40, 0.5, new[] { new Section("도입", 10, 20), new Section("후렴", 20, 30, true) });
            var recs = new List<JudgeRecord>();
            var missIdx = new HashSet<int> { 2, 3, 24, 25, 26, 27, 30 }; // 11.0, 11.5 / 22.0~23.5, 25.0
            for (int i = 0; i < 40; i++) recs.Add(missIdx.Contains(i) ? new JudgeRecord(i, Grade.Miss, 0) : new JudgeRecord(i, Grade.Perfect, 0));
            var w = RunReport.From(c, recs, windowSeconds: 4.0).MostMissed.Value;
            Assert.AreEqual(22.0, w.Start, 1e-9);
            Assert.AreEqual(25.0, w.End, 1e-9);
            Assert.AreEqual(5, w.Misses);
            Assert.AreEqual(7, w.Notes, "22.0~25.0 사이 노트 7개");
            Assert.AreEqual("후렴", w.Section);
        }

        [Test]
        public void Report_TiePicksEarliestWindow()
        {
            var c = Chart(40);
            var recs = new[] { new JudgeRecord(2, Grade.Miss, 0), new JudgeRecord(30, Grade.Miss, 0) };
            Assert.AreEqual(11.0, RunReport.From(c, recs).MostMissed.Value.Start, 1e-9);
        }

        [Test]
        public void JudgeText_ZeroMsHasNoDirection()
        {
            Assert.AreEqual("0ms", JudgeText.Delta(0.0004));
            Assert.AreEqual("0ms", JudgeText.Delta(-0.0004));
            Assert.AreEqual(0, JudgeText.Direction(-0.0004));
            Assert.AreEqual("빠름 −23ms", JudgeText.Delta(-0.023));
            Assert.AreEqual("늦음 +31ms", JudgeText.Delta(0.031));
            Assert.AreEqual(-1, JudgeText.Direction(-0.0006));
            Assert.AreEqual(1, JudgeText.Direction(0.0006));
            Assert.AreEqual("+18ms", JudgeText.Signed(0.018));
            Assert.AreEqual("−7ms", JudgeText.Signed(-0.007));
            Assert.AreEqual("0ms", JudgeText.Signed(0));
        }

        [Test]
        public void KoreanFont_IsBundled_AndHasHangul()
        {
            Assert.IsTrue(UiKit.HasProjectFont, "Pretendard가 Resources/Fonts에 있어야 한다");
            Assert.AreNotSame(UiKit.Font, UiKit.BoldFont, "본문·강조 글꼴이 따로 있다");
            foreach (var f in new[] { UiKit.Font, UiKit.BoldFont })
            {
                f.RequestCharactersInTexture("다시 도전 빠름 늦음 놓친 구간 쉬움 어려움 설정", 32);
                Assert.IsTrue(f.HasCharacter('놓'), $"{f.name}: 한글 글리프");
                Assert.IsTrue(f.GetCharacterInfo('도', out _, 32), $"{f.name}: '도' 렌더 정보");
            }
            Assert.IsNotNull(Resources.Load<TextAsset>("Fonts/OFL-Pretendard"), "라이선스가 빌드에 포함된다");
        }

        /// <summary>히트 n개: early개는 −d, late개는 +d, 나머지는 정확(0).</summary>
        static RunReport Hits(int early, int late, int exact, double d)
        {
            int n = early + late + exact;
            var recs = new List<JudgeRecord>();
            for (int i = 0; i < n; i++)
                recs.Add(new JudgeRecord(i, Grade.Perfect, i < early ? -d : i < early + late ? d : 0));
            return RunReport.From(Chart(n), recs);
        }

        [Test]
        public void Advice_UsesJudgementLine_InLaneMode_AndShrinkingRing_InCircleMode()
        {
            var late = Hits(3, 9, 2, 0.015);   // 중앙값 +15ms(<25): 늦음 쪽 경향
            var early = Hits(9, 3, 2, 0.015);  // 중앙값 −15ms: 빠름 쪽 경향
            Assert.AreEqual("조금 늦게 치는 편입니다. 노트가 판정선에 닿는 박자에 쳐 보세요.", ResultScreen.Advice(late, PlayStyle.Lane));
            Assert.AreEqual("조금 늦게 치는 편입니다. 수축 링이 원에 겹치는 박자에 쳐 보세요.", ResultScreen.Advice(late, PlayStyle.Circle));
            Assert.AreEqual("조금 빠르게 치는 편입니다. 노트가 판정선에 닿을 때까지 기다려 보세요.", ResultScreen.Advice(early, PlayStyle.Lane));
            Assert.AreEqual("조금 빠르게 치는 편입니다. 수축 링이 원에 겹칠 때까지 기다려 보세요.", ResultScreen.Advice(early, PlayStyle.Circle));

            // 서클 문구에는 판정선이, 기본 문구에는 수축 링이 나오지 않는다
            foreach (var r in new[] { late, early })
            {
                StringAssert.DoesNotContain("판정선", ResultScreen.Advice(r, PlayStyle.Circle));
                StringAssert.DoesNotContain("수축 링", ResultScreen.Advice(r, PlayStyle.Lane));
            }
        }

        [Test]
        public void Advice_SharedBranches_AndNoScreenOverSoundWording()
        {
            var cases = new[]
            {
                Hits(2, 2, 1, 0.015),   // 표본 부족
                Hits(1, 10, 1, 0.040),  // 중앙값 +40ms → 싱크 보정 권유(늦음)
                Hits(10, 1, 1, 0.040),  // 중앙값 −40ms → 싱크 보정 권유(빠름)
                Hits(5, 5, 2, 0.015),   // 고르게 섞임
                Hits(3, 9, 2, 0.015), Hits(9, 3, 2, 0.015),
            };
            foreach (var style in new[] { PlayStyle.Lane, PlayStyle.Circle })
            {
                Assert.AreEqual("표본이 적어 경향을 판단하지 않습니다.", ResultScreen.Advice(cases[0], style));
                Assert.AreEqual("대체로 늦게 칩니다. 설정의 싱크 보정을 측정해 보세요.", ResultScreen.Advice(cases[1], style));
                Assert.AreEqual("대체로 빠르게 칩니다. 설정의 싱크 보정을 측정해 보세요.", ResultScreen.Advice(cases[2], style));
                Assert.AreEqual("빠름·늦음이 고르게 섞였습니다.", ResultScreen.Advice(cases[3], style));
                foreach (var r in cases)
                {
                    var text = ResultScreen.Advice(r, style);
                    StringAssert.DoesNotContain("소리보다", text);
                    StringAssert.DoesNotContain("보세요.", text.Replace("측정해 보세요.", "").Replace("쳐 보세요.", "").Replace("기다려 보세요.", ""),
                        "화면을 '보라'는 지시가 없다");
                }
            }
        }

        [Test]
        public void UiKit_ClockFormat()
        {
            Assert.AreEqual("0:00", UiKit.Clock(0));
            Assert.AreEqual("0:09", UiKit.Clock(9.99));
            Assert.AreEqual("1:05", UiKit.Clock(65.2));
            Assert.AreEqual("0:00", UiKit.Clock(-3));
        }
    }
}
