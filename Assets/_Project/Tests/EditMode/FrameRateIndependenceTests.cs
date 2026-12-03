using System.Collections.Generic;
using NUnit.Framework;
using Rhythm.Core;

namespace Rhythm.Tests
{
    /// <summary>
    /// 기획서의 타이밍 검증 항목: "클릭 트랙으로 프레임률이 달라도 같은 입력의 판정이 일치하는지 확인한다."
    /// </summary>
    public class FrameRateIndependenceTests
    {
        static Chart ClickTrack() => ChartFactory.ClickTrack(bpm: 120, beats: 64, firstBeat: 2.0);

        // 빠른 곡 (16분음표 간격 약 0.11초 < 판정 범위 지름 0.26초): 노트 선택 규칙까지 검증
        static Chart DenseTrack() => ChartFactory.ClickTrack(bpm: 540, beats: 128, firstBeat: 2.0);

        [TestCase(30), TestCase(60), TestCase(90), TestCase(120), TestCase(144)]
        public void SameInputs_SameResults_AtAnyFrameRate(int fps)
        {
            var chart = ClickTrack();
            var presses = PlaySimulator.HumanLikePresses(chart, seed: 42);

            CollectionAssert.AreEqual(PlaySimulator.Baseline(chart, presses),
                                      PlaySimulator.RunAtFps(chart, presses, fps));
        }

        [TestCase(30), TestCase(60), TestCase(120)]
        public void SameInputs_SameResults_WhenEventsArriveOneFrameLate(int fps)
        {
            var chart = ClickTrack();
            var presses = PlaySimulator.HumanLikePresses(chart, seed: 7);

            CollectionAssert.AreEqual(PlaySimulator.Baseline(chart, presses),
                                      PlaySimulator.RunAtFps(chart, presses, fps, deliveryLag: 1.0 / fps));
        }

        [TestCase(30), TestCase(60), TestCase(144)]
        public void DenseChart_SameResults_AtAnyFrameRate(int fps)
        {
            var chart = DenseTrack();
            var presses = PlaySimulator.HumanLikePresses(chart, seed: 99, spread: 0.04);

            CollectionAssert.AreEqual(PlaySimulator.Baseline(chart, presses),
                                      PlaySimulator.RunAtFps(chart, presses, fps, deliveryLag: 1.0 / fps));
        }

        [Test]
        public void SameResults_WithIrregularFramesAndHitch()
        {
            var chart = ClickTrack();
            var presses = PlaySimulator.HumanLikePresses(chart, seed: 2026);

            // 16~33ms 사이로 흔들리는 프레임 + 중간에 90ms 끊김
            var rng = new System.Random(5);
            var frames = new List<double>();
            for (double t = -1.0; t < chart.EndTime + 1.0;)
            {
                frames.Add(t);
                t += (frames.Count == 400) ? 0.090 : 0.016 + rng.NextDouble() * 0.017;
            }

            CollectionAssert.AreEqual(PlaySimulator.Baseline(chart, presses),
                                      PlaySimulator.Run(chart, presses, frames));
        }

        [Test]
        public void WithoutMissGrace_LateEventsAreLost()
        {
            // 비교용: Miss 확정에 여유를 두지 않으면, 한 프레임 늦게 도착한 입력의 노트가 먼저 Miss 처리된다.
            var chart = ClickTrack();
            var presses = PlaySimulator.HumanLikePresses(chart, seed: 7);
            var frames = PlaySimulator.FixedFrames(30, chart.EndTime + 1.0);

            CollectionAssert.AreNotEqual(PlaySimulator.Baseline(chart, presses),
                                         PlaySimulator.Run(chart, presses, frames, deliveryLag: 1.0 / 30, missGrace: 0));
        }

        [Test]
        public void FrameTimeJudging_WouldFail_ThisIsWhyWeUseEventTimestamps()
        {
            // 비교용: 입력을 이벤트 시각이 아닌 "처리된 프레임 시각"으로 판정하면 30fps에서 결과가 달라진다.
            var chart = ClickTrack();
            var presses = PlaySimulator.HumanLikePresses(chart, seed: 42);
            var frames = PlaySimulator.FixedFrames(30, chart.EndTime + 1.0);

            var quantized = new List<double>();
            foreach (double p in presses)
                foreach (double f in frames)
                    if (f >= p) { quantized.Add(f); break; }

            CollectionAssert.AreNotEqual(PlaySimulator.Baseline(chart, presses),
                                         PlaySimulator.Baseline(chart, quantized));
        }
    }
}
