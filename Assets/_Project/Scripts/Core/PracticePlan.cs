using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>
    /// 놓친 구간 연습 판의 계획: 결과 화면의 "가장 많이 놓친 구간"(RunReport.MostMissed)을 원래 채보에서 그대로 잘라 낸다.
    ///
    /// - 대상 노트: 원래 판에 쓴 채보(서클이면 배치까지 끝난 채보)에서 구간 [Start, End] 안의 노트. 위치(X·Y)·시각을 그대로 복사하고
    ///   다시 배치하지 않는다. 한 노트만 놓쳤으면 Start = End인 그 노트(같은 시각 동시치기 포함)가 대상이다.
    /// - 준비: 첫 대상 노트 약 2박 전(곡의 박 격자 기준)부터 음악을 튼다. 곡 시각 0보다 앞이면 그대로 음수(원래 판처럼 무음 앞부분)로 둔다.
    /// - 끝: 마지막 대상 노트 + Good 판정 폭 + Miss 유예(원래 판의 마지막 판정 유예와 같다). 그 뒤에 판을 끝낸다.
    /// 곡 시각·난이도·모드·싱크 보정은 원래 판과 같게 쓴다(이 계획은 시각만 정한다).
    /// </summary>
    public sealed class PracticePlan
    {
        public const double PrepBeats = 2.0;

        /// <summary>대상 노트만 담은 채보(원래 채보의 구간·서클 규칙 그대로).</summary>
        public Chart Chart { get; }
        /// <summary>대상 노트의 원래 채보 번호(오름차순).</summary>
        public IReadOnlyList<int> SourceIndices { get; }
        /// <summary>대상 구간(원래 MostMissed의 첫·마지막 Miss 시각).</summary>
        public double TargetStart { get; }
        public double TargetEnd { get; }
        /// <summary>음악을 시작할 곡 시각(첫 대상 노트 약 2박 전).</summary>
        public double PrepStart { get; }
        /// <summary>마지막 판정이 확정되는 곡 시각(마지막 대상 노트 + Good + Miss 유예).</summary>
        public double JudgeEnd { get; }
        /// <summary>구간 이름(없으면 "").</summary>
        public string Section { get; }
        public int NoteCount => Chart.Taps.Count;

        PracticePlan(Chart chart, int[] idx, double start, double end, double prep, double judgeEnd, string section)
        {
            Chart = chart; SourceIndices = idx; TargetStart = start; TargetEnd = end; PrepStart = prep; JudgeEnd = judgeEnd; Section = section;
        }

        /// <summary>
        /// laidOut: 원래 판의 채보(서클이면 배치 뒤). start·end: 연습할 구간(곡 시각). beatTimes: 박 시각(없으면 bpm·firstBeat 격자).
        /// 구간 안에 노트가 없으면 null.
        /// </summary>
        public static PracticePlan Make(Chart laidOut, double start, double end, double[] beatTimes, double bpm, double firstBeat,
                                        JudgeWindows windows, double missGrace)
        {
            if (laidOut == null) throw new ArgumentNullException(nameof(laidOut));
            if (end < start) { var t = start; start = end; end = t; }
            const double eps = 1e-6;
            var idx = new List<int>();
            var taps = new List<TapNote>();
            for (int i = 0; i < laidOut.Taps.Count; i++)
            {
                var n = laidOut.Taps[i];
                if (n.Time >= start - eps && n.Time <= end + eps) { idx.Add(i); taps.Add(n); }
            }
            if (taps.Count == 0) return null;
            double first = taps[0].Time, last = taps[taps.Count - 1].Time;
            double prep = TimeAtBeat(BeatAt(first, beatTimes, bpm, firstBeat) - PrepBeats, beatTimes, bpm, firstBeat);
            if (!(prep < first)) prep = first - PrepBeats * 60.0 / Math.Max(1.0, bpm); // 격자가 이상해도 반드시 앞에서 시작
            double judgeEnd = last + windows.Good + missGrace;
            string section = "";
            foreach (var s in laidOut.Sections) if (first >= s.Start - eps && first < s.End - eps) { section = s.Name; break; }
            var chart = new Chart(taps, laidOut.Sections, laidOut.Repeats, laidOut.CircleRule);
            return new PracticePlan(chart, idx.ToArray(), start, end, prep, judgeEnd, section);
        }

        /// <summary>
        /// 같은 대상 노트의 원래 판 → 이번 연습 Miss 비교. originalMissed: 원래 판에서 Miss인 원래 채보 번호(대상 밖 번호는 무시).
        /// practiceRecords: 연습 판 판정(NoteIndex = 연습 채보 번호 → SourceIndices로 원래 번호). 기준은 언제나 원래 판이다.
        /// </summary>
        public PracticeComparison Compare(IEnumerable<int> originalMissed, IEnumerable<JudgeRecord> practiceRecords)
            => PracticeComparison.Of(SourceIndices, originalMissed, practiceRecords);

        /// <summary>곡 시각 → 박 위치(박 시각 사이 선형, 밖이면 bpm 격자).</summary>
        public static double BeatAt(double t, double[] beats, double bpm, double firstBeat)
        {
            if (beats != null && beats.Length > 1 && t >= beats[0] && t < beats[beats.Length - 1])
            {
                int i = Array.BinarySearch(beats, t);
                if (i < 0) i = ~i - 1;
                return i + (t - beats[i]) / (beats[i + 1] - beats[i]);
            }
            if (beats != null && beats.Length > 1)
            {
                // 격자 밖: 가장 가까운 끝의 박 간격으로 이어 붙인다(BeatAt·TimeAtBeat가 서로 역함수가 되게)
                if (t < beats[0]) return (t - beats[0]) / (beats[1] - beats[0]);
                int n = beats.Length - 1;
                return n + (t - beats[n]) / (beats[n] - beats[n - 1]);
            }
            return (t - firstBeat) / (60.0 / Math.Max(1.0, bpm));
        }

        /// <summary>박 위치 → 곡 시각(BeatAt의 역).</summary>
        public static double TimeAtBeat(double b, double[] beats, double bpm, double firstBeat)
        {
            if (beats != null && beats.Length > 1)
            {
                int n = beats.Length - 1;
                if (b < 0) return beats[0] + b * (beats[1] - beats[0]);
                if (b >= n) return beats[n] + (b - n) * (beats[n] - beats[n - 1]);
                int i = (int)Math.Floor(b);
                return beats[i] + (b - i) * (beats[i + 1] - beats[i]);
            }
            return firstBeat + b * 60.0 / Math.Max(1.0, bpm);
        }
    }

    /// <summary>
    /// 구간 연습 결과의 Miss 비교: 같은 대상 노트(원래 채보 번호로 맞춤)에서 원래 판과 이번 연습의 Miss 수.
    /// StillMissed = 원래도 이번에도 놓침, NewlyMissed = 원래 판에서는 쳤는데 이번에 놓침(원래 Miss 0개인 노트).
    /// </summary>
    public readonly struct PracticeComparison
    {
        public readonly int Targets, OriginalMisses, PracticeMisses, StillMissed, NewlyMissed;

        public PracticeComparison(int targets, int original, int practice, int still, int newly)
        {
            Targets = targets; OriginalMisses = original; PracticeMisses = practice; StillMissed = still; NewlyMissed = newly;
        }

        /// <summary>원래 판에서 놓쳤고 이번에 친 노트 수.</summary>
        public int Recovered => OriginalMisses - StillMissed;
        /// <summary>음수 = 줄임(개선), 0 = 같음, 양수 = 늘어남(악화).</summary>
        public int Change => PracticeMisses - OriginalMisses;

        public static PracticeComparison Of(IReadOnlyList<int> sourceIndices, IEnumerable<int> originalMissed, IEnumerable<JudgeRecord> practiceRecords)
        {
            if (sourceIndices == null) throw new ArgumentNullException(nameof(sourceIndices));
            var targets = new HashSet<int>(sourceIndices);
            var orig = new HashSet<int>();
            if (originalMissed != null) foreach (var i in originalMissed) if (targets.Contains(i)) orig.Add(i);
            var now = new HashSet<int>();
            if (practiceRecords != null)
                foreach (var r in practiceRecords)
                    if (!r.IsHit && r.NoteIndex >= 0 && r.NoteIndex < sourceIndices.Count) now.Add(sourceIndices[r.NoteIndex]);
            int still = 0;
            foreach (var i in now) if (orig.Contains(i)) still++;
            return new PracticeComparison(targets.Count, orig.Count, now.Count, still, now.Count - still);
        }
    }
}
