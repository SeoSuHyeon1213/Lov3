using System;
using System.Collections.Generic;
using Rhythm.Core;

namespace Rhythm.Tests
{
    /// <summary>
    /// 실제 게임 루프를 흉내 낸다: 입력은 발생 후 deliveryLag가 지난 다음 첫 프레임에 한꺼번에 전달되고,
    /// 매 프레임 끝에 Advance(frameTime)이 호출된다.
    /// </summary>
    public static class PlaySimulator
    {
        public static JudgeRecord[] Run(Chart chart, IReadOnlyList<double> pressTimes,
                                        IReadOnlyList<double> frameTimes, double deliveryLag = 0,
                                        double missGrace = 0.1)
        {
            var sorted = new List<double>(pressTimes);
            sorted.Sort();

            var session = new TapJudgeSession(chart, JudgeWindows.Default, missGrace);
            int next = 0;
            foreach (double frame in frameTimes)
            {
                while (next < sorted.Count && sorted[next] + deliveryLag <= frame)
                    session.Press(sorted[next++]);
                session.Advance(frame);
            }
            while (next < sorted.Count) session.Press(sorted[next++]);
            session.Finish();
            return session.ResultsByNote();
        }

        public static JudgeRecord[] RunAtFps(Chart chart, IReadOnlyList<double> pressTimes, int fps,
                                             double deliveryLag = 0)
            => Run(chart, pressTimes, FixedFrames(fps, chart.EndTime + 1.0), deliveryLag);

        /// <summary>이상적인 처리: 입력이 발생하는 순간 바로 판정한다.</summary>
        public static JudgeRecord[] Baseline(Chart chart, IReadOnlyList<double> pressTimes)
        {
            var sorted = new List<double>(pressTimes);
            sorted.Sort();
            var session = new TapJudgeSession(chart, JudgeWindows.Default);
            foreach (double t in sorted) session.Press(t);
            session.Finish();
            return session.ResultsByNote();
        }

        public static List<double> FixedFrames(int fps, double until, double start = -1.0)
        {
            var frames = new List<double>();
            double dt = 1.0 / fps;
            for (int k = 0; start + k * dt <= until; k++) frames.Add(start + k * dt); // 누적 오차 없이
            return frames;
        }

        /// <summary>
        /// 사람이 친 것 같은 입력: 노트마다 오차를 주고, 일부는 놓치고, 가끔 빈 입력을 섞는다. 시드 고정.
        /// </summary>
        public static List<double> HumanLikePresses(Chart chart, int seed, double spread = 0.08,
                                                    double skipRate = 0.1, double strayRate = 0.05)
        {
            var rng = new Random(seed);
            var presses = new List<double>();
            foreach (var n in chart.Taps)
            {
                if (rng.NextDouble() < skipRate) continue;
                // 평균 0, 표준편차 spread 근처의 정규분포 (Box-Muller)
                double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
                double gauss = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
                presses.Add(n.Time + gauss * spread);
                if (rng.NextDouble() < strayRate) presses.Add(n.Time + 0.25 + rng.NextDouble() * 0.1);
            }
            return presses;
        }
    }
}
