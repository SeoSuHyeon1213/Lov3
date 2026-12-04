using System;
using System.Collections.Generic;

namespace Rhythm.Core
{
    /// <summary>
    /// 탭 노트 하나. Time은 곡 시간(초), X는 플레이필드 정규화 좌표(-1 ~ 1).
    /// Y는 서클 모드에서만 쓰는 세로 위치(X와 같은 단위, 0이 중앙). 기본 모드에서는 무시된다.
    /// </summary>
    public readonly struct TapNote
    {
        public readonly double Time;
        public readonly float X;
        public readonly float Y;

        public TapNote(double time, float x = 0f, float y = 0f)
        {
            Time = time;
            X = x;
            Y = y;
        }
    }

    /// <summary>
    /// 한 곡·한 난이도의 채보. 노트는 항상 시간순으로 정렬되어 있다.
    /// (슬라이드는 M2에서 추가)
    /// </summary>
    /// <summary>곡의 구간(도입, 후렴 등). 진행 막대 표시와 구간별 성과(관객 반응)에 쓴다.</summary>
    public readonly struct Section
    {
        public readonly string Name;
        public readonly double Start;
        public readonly double End;
        public readonly bool IsChorus;

        public Section(string name, double start, double end, bool isChorus = false)
        {
            if (end < start) throw new ArgumentException("end < start");
            Name = name; Start = start; End = end; IsChorus = isChorus;
        }
    }

    /// <summary>
    /// 반복 구절 힌트: [From, From+Length) 구간의 노트 묶음이 [To, To+Length)에서 같은 리듬으로 다시 나온다.
    /// 서클 배치(CirclePattern)가 반복 구간에 같은 손 이동(원 위치 모양)을 다시 쓰는 데만 쓴다. 판정·시각과 무관.
    /// </summary>
    public readonly struct PhraseRepeat
    {
        public readonly double From, To, Length;
        public PhraseRepeat(double from, double to, double length) { From = from; To = to; Length = length; }
    }

    public sealed class Chart
    {
        public IReadOnlyList<TapNote> Taps { get; }
        public IReadOnlyList<Section> Sections { get; }
        /// <summary>반복 구절 힌트(없으면 빈 목록). 채보 파일의 repeats.</summary>
        public IReadOnlyList<PhraseRepeat> Repeats { get; }
        /// <summary>
        /// 서클 배치 규칙 번호. 1 = 기존(모든 곡의 기본), 2 = 동시치기도 아직 보이는 노트와 겹치지 않게 축을 돌림.
        /// 채보 파일의 circleLayout(없으면 1). 바꾸면 서클 배치가 바뀌므로 채보 지문에 들어간다(1이면 지문 그대로).
        /// </summary>
        public int CircleRule { get; }

        public Chart(IEnumerable<TapNote> taps, IEnumerable<Section> sections = null, IEnumerable<PhraseRepeat> repeats = null, int circleRule = 1)
        {
            CircleRule = circleRule < 1 ? 1 : circleRule;
            Sections = sections == null ? Array.Empty<Section>() : new List<Section>(sections).ToArray();
            Repeats = repeats == null ? Array.Empty<PhraseRepeat>() : new List<PhraseRepeat>(repeats).ToArray();
            if (taps == null) throw new ArgumentNullException(nameof(taps));
            var list = new List<TapNote>(taps);
            // 같은 시각의 노트끼리 순서가 바뀌지 않도록 안정 정렬
            var indexed = new List<KeyValuePair<int, TapNote>>(list.Count);
            for (int i = 0; i < list.Count; i++) indexed.Add(new KeyValuePair<int, TapNote>(i, list[i]));
            indexed.Sort((a, b) =>
            {
                int c = a.Value.Time.CompareTo(b.Value.Time);
                return c != 0 ? c : a.Key.CompareTo(b.Key);
            });
            var sorted = new TapNote[indexed.Count];
            for (int i = 0; i < sorted.Length; i++) sorted[i] = indexed[i].Value;
            Taps = sorted;
        }

        public double EndTime => Taps.Count == 0 ? 0 : Taps[Taps.Count - 1].Time;
    }

    public static class ChartFactory
    {
        /// <summary>박마다 탭 노트를 하나씩 두는 검증용 클릭 트랙 채보.</summary>
        public static Chart ClickTrack(double bpm, int beats, double firstBeat)
        {
            if (bpm <= 0) throw new ArgumentOutOfRangeException(nameof(bpm));
            if (beats < 0) throw new ArgumentOutOfRangeException(nameof(beats));

            double spb = 60.0 / bpm;
            var notes = new TapNote[beats];
            for (int i = 0; i < beats; i++)
                notes[i] = new TapNote(firstBeat + i * spb); // 누적 오차가 없도록 곱셈으로 계산
            return new Chart(notes);
        }

        /// <summary>
        /// 음원이 정해지기 전까지 쓰는 데모 채보(클릭 트랙에 맞춤). 4/4박, 총 14마디:
        /// 도입 4마디(4분음표) → 후렴 8마디(8분음표·동시치기·엇박) → 마무리 2마디.
        /// 같은 인자면 항상 같은 채보가 나온다.
        /// </summary>
        public static Chart Demo(double bpm, double firstBeat)
        {
            double spb = 60.0 / bpm;
            double T(double beat) => firstBeat + beat * spb;

            var notes = new List<TapNote>();
            float[] walk = { -0.75f, -0.25f, 0.25f, 0.75f };

            // 도입: 4분음표로 왼쪽→오른쪽을 오간다
            for (int b = 0; b < 16; b++)
            {
                int k = b % 6; // 0 1 2 3 2 1 …
                int idx = k < 4 ? k : 6 - k;
                notes.Add(new TapNote(T(b), walk[idx]));
            }

            // 후렴: 마디마다 좌우를 뒤집는 8분음표 패턴
            for (int bar = 0; bar < 8; bar++)
            {
                double b0 = 16 + bar * 4;
                float m = bar % 2 == 0 ? 1f : -1f;
                notes.Add(new TapNote(T(b0 + 0.0), -0.5f * m));
                notes.Add(new TapNote(T(b0 + 0.5), 0.5f * m));
                notes.Add(new TapNote(T(b0 + 1.0), -0.75f));          // 동시치기
                notes.Add(new TapNote(T(b0 + 1.0), 0.75f));
                notes.Add(new TapNote(T(b0 + 2.0), 0.0f));
                notes.Add(new TapNote(T(b0 + 2.5), -0.25f * m));      // 엇박
                notes.Add(new TapNote(T(b0 + 3.0), 0.25f * m));
                if (bar % 4 == 3) notes.Add(new TapNote(T(b0 + 3.5), 0.75f * m));
            }

            // 마무리
            for (int b = 48; b < 55; b++) notes.Add(new TapNote(T(b), walk[(b - 48) % 4]));
            notes.Add(new TapNote(T(55), -0.5f));
            notes.Add(new TapNote(T(55), 0.5f));

            var sections = new[]
            {
                new Section("도입", T(0) - spb, T(16) - spb / 2),
                new Section("후렴", T(16) - spb / 2, T(48) - spb / 2, isChorus: true),
                new Section("마무리", T(48) - spb / 2, T(56)),
            };
            return new Chart(notes, sections);
        }

        /// <summary>Demo 채보의 마지막 박 번호 + 1 (클릭 트랙 길이 계산용).</summary>
        public const int DemoBeats = 56;
    }
}
