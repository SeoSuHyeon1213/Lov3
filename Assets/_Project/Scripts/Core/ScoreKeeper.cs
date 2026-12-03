using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>
    /// 점수, 콤보, 판정별 개수, 그리고 최고 기록과의 페이스 비교.
    ///
    /// 점수는 노트당 원점수(Perfect 1000 / Great 700 / Good 300 / Miss 0)를 더한 뒤
    /// 만점 1,000,000점으로 환산해 표시한다. 콤보 보너스는 없다 — 그래서 "같은 개수의 노트를
    /// 판정한 시점"의 누적 원점수끼리 비교하면 공정한 페이스가 된다.
    /// </summary>
    public sealed class ScoreKeeper
    {
        public const int MaxDisplayScore = 1_000_000;

        readonly int noteCount;
        readonly List<long> cumulative = new List<long>();
        readonly int[] gradeCounts = new int[4];

        public long RawScore { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public int JudgedCount => cumulative.Count;

        /// <summary>판정 순서대로의 누적 원점수. 최고 기록으로 저장해 다음 판의 페이스 기준이 된다.</summary>
        public IReadOnlyList<long> Cumulative => cumulative;

        public ScoreKeeper(int noteCount)
        {
            if (noteCount < 0) throw new ArgumentOutOfRangeException(nameof(noteCount));
            this.noteCount = noteCount;
        }

        public static int PointsOf(Grade g)
        {
            switch (g)
            {
                case Grade.Perfect: return 1000;
                case Grade.Great: return 700;
                case Grade.Good: return 300;
                default: return 0;
            }
        }

        public int CountOf(Grade g) => gradeCounts[(int)g];

        public int DisplayScore => ToDisplay(RawScore, noteCount);

        public static int ToDisplay(long raw, int noteCount)
            => noteCount == 0 ? 0 : (int)Math.Round(raw * (double)MaxDisplayScore / (noteCount * 1000.0));

        public void Add(JudgeRecord r)
        {
            RawScore += PointsOf(r.Grade);
            gradeCounts[(int)r.Grade]++;
            cumulative.Add(RawScore);

            if (r.IsHit)
            {
                Combo++;
                if (Combo > MaxCombo) MaxCombo = Combo;
            }
            else Combo = 0;
        }

        /// <summary>
        /// 최고 기록의 같은 판정 개수 시점과 비교한 점수 차(표시 점수 단위).
        /// 기록이 없거나 아직 판정이 없으면 null.
        /// </summary>
        public int? PaceAgainst(IReadOnlyList<long> bestCumulative)
        {
            if (bestCumulative == null || bestCumulative.Count == 0 || JudgedCount == 0) return null;
            int i = Math.Min(JudgedCount, bestCumulative.Count) - 1;
            return DisplayScore - ToDisplay(bestCumulative[i], noteCount); // 결과 화면의 "점수 차"와 같은 반올림
        }
    }
}
