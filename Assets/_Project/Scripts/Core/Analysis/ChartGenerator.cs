using System;
using System.Collections.Generic;

namespace Rhythm.Core.Analysis
{
    /// <summary>자동 생성한 한 곡의 채보(두 난이도)와 재생 구간.</summary>
    public sealed class GeneratedSong
    {
        public double Bpm;
        public double FirstBeat;
        /// <summary>음악 재생을 시작하는 곡 시간(노트 전 여유 포함).</summary>
        public double PlayStart;
        /// <summary>음악을 끝내는 곡 시간.</summary>
        public double PlayEnd;
        public Section[] Sections;
        public TapNote[] Easy;
        public TapNote[] Hard;
    }

    /// <summary>
    /// 분석 결과로 하이라이트 구간을 고르고 쉬움·어려움 채보를 만든다. 같은 입력이면 항상 같은 결과.
    ///
    /// 구간: 마디 RMS 평균이 가장 큰 약 30초(4마디 단위)를 후렴으로 보고, 앞에 2~4마디 도입, 뒤에 2마디 마무리.
    /// 배치: 8분음표 칸마다 온셋 강도를 구간 안 순위(0~1)로 바꿔, 강한 칸에 노트를 둔다.
    ///   어려움 = 박 + 강한 엇박 + 강박 동시치기, 쉬움 = 박만(간격 넉넉히). 기획서 기준: 판정 범위는 같고
    ///   어려움에 엇박이 더해진다. (슬라이드 방향 전환은 M2)
    /// 위치: 간격이 짧으면 옆 칸으로 걷고, 길면 무작위, 아주 강한 소리는 반대편으로 크게 이동.
    /// </summary>
    public static class ChartGenerator
    {
        public const string Easy = "쉬움";
        public const string Hard = "어려움";

        static readonly float[] Lanes = { -0.75f, -0.25f, 0.25f, 0.75f };

        public static GeneratedSong Generate(AnalysisResult a, string songId, double chorusSeconds = 30, double preroll = 3,
                                             bool fullSong = false)
        {
            double bar = a.BarPeriod;
            int nBars = a.BarCount;
            if (nBars < 6) throw new ArgumentException("곡이 너무 짧습니다.");

            int chorusBars, introBars, outroBars = 2, chorusStart;
            if (fullSong)
            {
                introBars = 0;
                chorusStart = 0;
                chorusBars = nBars - outroBars;
            }
            else
            {
                chorusBars = Clamp((int)Math.Round(chorusSeconds / bar / 4) * 4, 8, 32);
                introBars = Clamp((int)Math.Floor(8.0 / bar), 2, 4);
                chorusStart = PickChorus(a.BarRms, chorusBars, introBars, outroBars);
                if (chorusStart < 0) { introBars = 0; chorusStart = 0; chorusBars = Math.Max(4, nBars - outroBars); }
            }

            double segStart = a.BarStart(chorusStart - introBars);
            double chorusT0 = a.BarStart(chorusStart);
            double chorusT1 = a.BarStart(chorusStart + chorusBars);
            double segEnd = a.BarStart(Math.Min(nBars, chorusStart + chorusBars + outroBars));

            var sections = new List<Section>();
            if (introBars > 0) sections.Add(new Section("도입", segStart, chorusT0));
            sections.Add(new Section(fullSong ? "곡 전체" : "후렴", chorusT0, chorusT1, isChorus: !fullSong));
            sections.Add(new Section("마무리", chorusT1, segEnd));

            double lastSlot = segEnd - bar; // 마지막 마디의 강박에서 끝낸다
            var slots = BuildSlots(a, segStart, lastSlot);

            return new GeneratedSong
            {
                Bpm = a.Bpm,
                FirstBeat = a.FirstBeat,
                PlayStart = Math.Max(0, segStart - preroll),
                PlayEnd = Math.Min(a.Duration, segEnd + 1.0),
                Sections = sections.ToArray(),
                Hard = Place(slots, chorusT0, chorusT1, lastSlot, hard: true, seed: Fnv(songId + "|" + Hard)),
                Easy = Place(slots, chorusT0, chorusT1, lastSlot, hard: false, seed: Fnv(songId + "|" + Easy)),
            };
        }

        /// <summary>RMS 평균이 가장 큰 후렴 시작 마디(4마디 단위). 자리가 없으면 -1.</summary>
        static int PickChorus(double[] barRms, int chorusBars, int introBars, int outroBars)
        {
            int best = -1; double bestMean = double.NegativeInfinity;
            for (int c = 0; c + chorusBars + outroBars <= barRms.Length; c += 4)
            {
                if (c < introBars) continue;
                double sum = 0;
                for (int i = c; i < c + chorusBars; i++) sum += barRms[i];
                double mean = sum / chorusBars;
                if (mean > bestMean + 1e-9) { bestMean = mean; best = c; }
            }
            return best;
        }

        struct Slot { public double T; public bool OnBeat; public bool Downbeat; public double Rank; }

        /// <summary>추적한 박과 그 사이 가운데(8분음표 엇박)를 칸으로 만든다. 박 간격이 흔들려도 칸이 따라간다.</summary>
        static List<Slot> BuildSlots(AnalysisResult a, double from, double to)
        {
            var slots = new List<Slot>();
            int first = 0;
            while (a.BeatAt(first) < from - 1e-6) first++;
            for (int k = first; a.BeatAt(k) <= to + 1e-6; k++)
            {
                double t = a.BeatAt(k), next = a.BeatAt(k + 1);
                bool down = ((k - a.DownbeatPhase) % 4 + 4) % 4 == 0;
                slots.Add(new Slot { T = t, OnBeat = true, Downbeat = down, Rank = a.OnsetAt(t) });
                double mid = (t + next) / 2;
                if (mid <= to + 1e-6) slots.Add(new Slot { T = mid, OnBeat = false, Downbeat = false, Rank = a.OnsetAt(mid) });
            }

            // 온셋 강도 → 구간 안 순위(0~1)
            var order = new List<int>();
            for (int i = 0; i < slots.Count; i++) order.Add(i);
            order.Sort((x, y) => slots[x].Rank != slots[y].Rank ? slots[x].Rank.CompareTo(slots[y].Rank) : x.CompareTo(y));
            for (int r = 0; r < order.Count; r++)
            {
                var s = slots[order[r]];
                s.Rank = order.Count > 1 ? r / (double)(order.Count - 1) : 1;
                slots[order[r]] = s;
            }
            return slots;
        }

        static TapNote[] Place(List<Slot> slots, double chorusT0, double chorusT1, double lastSlot, bool hard, uint seed)
        {
            var rng = new Random((int)seed);
            var notes = new List<TapNote>();
            double minGap = hard ? 0.18 : 0.38;
            double lastT = double.NegativeInfinity;
            int lane = 1, dir = 1;
            int lastChordBar = -10, barIndex = -1;
            bool barHasNote = true;
            double barStartT = 0;

            for (int i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                bool final = Math.Abs(s.T - lastSlot) < 1e-6;
                bool chorus = s.T >= chorusT0 - 1e-6 && s.T < chorusT1 - 1e-6;

                if (s.Downbeat)
                {
                    // 후렴 마디에 노트가 하나도 없었다면 그 마디 강박에 하나 넣는다
                    if (!barHasNote && barIndex >= 0 && barStartT >= chorusT0 - 1e-6 && barStartT < chorusT1 - 1e-6 && barStartT - lastT >= minGap)
                    {
                        notes.Add(new TapNote(barStartT, Lanes[lane]));
                        lastT = barStartT;
                    }
                    barIndex++; barHasNote = false; barStartT = s.T;
                }

                if (final)
                {
                    if (s.T - lastT >= minGap) { notes.Add(new TapNote(s.T, -0.5f)); notes.Add(new TapNote(s.T, 0.5f)); }
                    break;
                }

                double thrBeat = chorus ? (hard ? 0.30 : 0.45) : (hard ? 0.55 : 0.65);
                double thrOff = chorus ? 0.80 : 2.0; // 도입·마무리에는 엇박 없음
                bool place = s.OnBeat ? s.Rank >= thrBeat : hard && s.Rank >= thrOff;
                if (!place || s.T - lastT < minGap) continue;

                if (hard && chorus && s.Downbeat && s.Rank >= 0.85 && barIndex - lastChordBar >= 2)
                {
                    bool wide = rng.Next(2) == 0;
                    notes.Add(new TapNote(s.T, wide ? -0.75f : -0.25f));
                    notes.Add(new TapNote(s.T, wide ? 0.25f : 0.75f));
                    lastChordBar = barIndex;
                    lane = rng.Next(Lanes.Length);
                }
                else
                {
                    double gap = s.T - lastT;
                    if (gap < 0.3)
                    {
                        if (lane + dir < 0 || lane + dir >= Lanes.Length) dir = -dir;
                        lane += dir;                                   // 빠른 연타는 옆 칸으로 걷기
                    }
                    else if (s.Rank >= 0.9)
                        lane = lane < 2 ? 3 : 0;                       // 강한 소리는 반대편으로
                    else
                    {
                        int next = rng.Next(Lanes.Length - 1);
                        lane = next >= lane ? next + 1 : next;          // 같은 칸 반복 피하기
                        dir = rng.Next(2) == 0 ? -1 : 1;
                    }
                    notes.Add(new TapNote(s.T, Lanes[lane]));
                }
                lastT = s.T;
                barHasNote = true;
            }
            return notes.ToArray();
        }

        static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        /// <summary>문자열 해시(FNV-1a). 실행 환경과 관계없이 같은 값.</summary>
        public static uint Fnv(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) { h ^= c; h *= 16777619; }
            return h;
        }
    }
}
