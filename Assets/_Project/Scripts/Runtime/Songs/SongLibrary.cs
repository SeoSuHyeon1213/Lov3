using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rhythm.Songs
{
    /// <summary>플레이할 수 있는 곡 목록. 에디터 메뉴 "Rhythm/곡 분석·채보 생성"이 Music 폴더를 읽어 채운다.</summary>
    [CreateAssetMenu(menuName = "Rhythm/Song Library", fileName = "SongLibrary")]
    public sealed class SongLibrary : ScriptableObject
    {
        [Serializable]
        public sealed class Entry
        {
            public string id;
            public string title;
            public AudioClip clip;
            public TextAsset chart;

            [NonSerialized] SongChartFile parsed;
            public SongChartFile Chart => parsed ??= SongChartFile.FromJson(chart.text);
            public bool IsPlayable => clip != null && chart != null && !string.IsNullOrEmpty(chart.text);
        }

        public List<Entry> songs = new List<Entry>();

        public List<Entry> Playable()
        {
            var list = new List<Entry>();
            foreach (var s in songs) if (s != null && s.IsPlayable) list.Add(s);
            return list;
        }
    }

    /// <summary>
    /// 곡 무작위 선택. 방금 한 곡은 다시 고르지 않고(곡이 2개 이상일 때),
    /// 한 바퀴를 다 돌기 전에는 이미 나온 곡을 피한다(셔플 재생과 같은 느낌).
    /// </summary>
    public sealed class SongPicker
    {
        readonly System.Random rng;
        readonly List<string> played = new List<string>();

        public SongPicker(int? seed = null) { rng = seed.HasValue ? new System.Random(seed.Value) : new System.Random(); }

        public T Pick<T>(IReadOnlyList<T> items, Func<T, string> idOf, string current)
        {
            if (items == null || items.Count == 0) return default;
            if (items.Count == 1) return items[0];

            var fresh = new List<T>();
            foreach (var it in items) if (!played.Contains(idOf(it)) && idOf(it) != current) fresh.Add(it);
            if (fresh.Count == 0)
            {
                played.Clear();
                foreach (var it in items) if (idOf(it) != current) fresh.Add(it);
            }
            var pick = fresh[rng.Next(fresh.Count)];
            played.Add(idOf(pick));
            return pick;
        }
    }
}
