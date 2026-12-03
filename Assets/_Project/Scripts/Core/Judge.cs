using System;

namespace Rhythm.Core
{
    public enum Grade { Perfect, Great, Good, Miss }

    /// <summary>판정 허용 범위(초, 절댓값). 기획서에 따라 모든 난이도가 같은 값을 쓴다.</summary>
    public readonly struct JudgeWindows
    {
        public readonly double Perfect;
        public readonly double Great;
        public readonly double Good;

        public JudgeWindows(double perfect, double great, double good)
        {
            if (!(0 < perfect && perfect <= great && great <= good))
                throw new ArgumentException("0 < perfect <= great <= good 이어야 합니다.");
            Perfect = perfect;
            Great = great;
            Good = good;
        }

        public static JudgeWindows Default => new JudgeWindows(0.045, 0.090, 0.130);
    }

    /// <summary>노트 하나의 판정 결과.</summary>
    public readonly struct JudgeRecord : IEquatable<JudgeRecord>
    {
        public readonly int NoteIndex;
        public readonly Grade Grade;
        /// <summary>입력 시각 - 노트 시각(초). 음수 = 빠름, 양수 = 늦음. Miss이면 0.</summary>
        public readonly double Delta;

        public JudgeRecord(int noteIndex, Grade grade, double delta)
        {
            NoteIndex = noteIndex;
            Grade = grade;
            Delta = grade == Grade.Miss ? 0 : delta;
        }

        public bool IsHit => Grade != Grade.Miss;
        public bool IsEarly => IsHit && Delta < 0;
        public bool IsLate => IsHit && Delta > 0;

        public bool Equals(JudgeRecord o) => NoteIndex == o.NoteIndex && Grade == o.Grade && Delta == o.Delta;
        public override bool Equals(object obj) => obj is JudgeRecord o && Equals(o);
        public override int GetHashCode() => (NoteIndex * 397) ^ ((int)Grade * 31) ^ Delta.GetHashCode();

        public override string ToString() =>
            IsHit ? $"#{NoteIndex} {Grade} {(Delta < 0 ? "빠름" : Delta > 0 ? "늦음" : "정확")} {Delta * 1000:+0.0;-0.0;0.0}ms"
                  : $"#{NoteIndex} Miss";
    }

    public static class Judge
    {
        /// <summary>노트 시각과 입력 시각으로 등급을 매긴다. 범위 밖이면 Miss.</summary>
        public static Grade GradeOf(double delta, in JudgeWindows w)
        {
            double a = Math.Abs(delta);
            if (a <= w.Perfect) return Grade.Perfect;
            if (a <= w.Great) return Grade.Great;
            if (a <= w.Good) return Grade.Good;
            return Grade.Miss;
        }
    }
}
