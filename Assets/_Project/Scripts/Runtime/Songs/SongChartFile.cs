using System;
using System.Collections.Generic;
using Rhythm.Core;
using UnityEngine;

namespace Rhythm.Songs
{
    /// <summary>
    /// 채보 JSON(Assets/_Project/Songs/Charts/{id}.json). 에디터 메뉴 "Rhythm/곡 분석·채보 생성"이 만들고,
    /// 사람이 직접 고쳐도 된다(노트 시각 t는 음원 기준 초, x는 -1~1).
    /// </summary>
    [Serializable]
    public sealed class SongChartFile
    {
        public string songId;
        public string title;
        public double bpm;
        public double firstBeat;
        /// <summary>재생 구간 안의 박 시각(초). 관객 들썩임 등 연출용. 템포가 흔들리는 곡도 박에 맞춘다.</summary>
        public double[] beats;
        public double playStart;
        public double playEnd;
        public double confidence;
        public SectionDto[] sections;
        public DifficultyDto[] difficulties;
        /// <summary>반복 구절 힌트(선택). 서클 모드 배치가 반복 구간에 같은 이동 모양을 쓴다. 없으면 기존 배치 그대로.</summary>
        public RepeatDto[] repeats;
        /// <summary>서클 배치 규칙(선택, 없으면 1 = 기존). 2 = 동시치기 겹침 회피. Chart.CircleRule.</summary>
        public int circleLayout;

        [Serializable] public struct SectionDto { public string name; public double start, end; public bool isChorus; }
        [Serializable] public struct NoteDto { public double t; public float x; }
        [Serializable] public sealed class DifficultyDto { public string name; public NoteDto[] notes; }
        [Serializable] public struct RepeatDto { public double from, to, length; }

        public static SongChartFile FromJson(string json) => JsonUtility.FromJson<SongChartFile>(json);
        public string ToJson() => JsonUtility.ToJson(this, true);

        public bool HasDifficulty(string name) => Find(name) != null;

        DifficultyDto Find(string name)
        {
            if (difficulties == null) return null;
            foreach (var d in difficulties) if (d.name == name) return d;
            return null;
        }

        /// <summary>판정 코어가 쓰는 Chart로 변환한다. 없는 난이도면 첫 난이도.</summary>
        public Chart ToChart(string difficulty)
        {
            var d = Find(difficulty) ?? difficulties[0];
            var taps = new List<TapNote>(d.notes.Length);
            foreach (var n in d.notes) taps.Add(new TapNote(n.t, n.x));
            var secs = new List<Section>();
            if (sections != null) foreach (var s in sections) secs.Add(new Section(s.name, s.start, s.end, s.isChorus));
            var reps = new List<PhraseRepeat>();
            if (repeats != null) foreach (var r in repeats) reps.Add(new PhraseRepeat(r.from, r.to, r.length));
            return new Chart(taps, secs, reps, circleLayout);
        }
    }
}
