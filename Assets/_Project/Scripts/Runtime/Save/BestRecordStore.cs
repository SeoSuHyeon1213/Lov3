using System;
using System.IO;
using UnityEngine;

namespace Rhythm.Save
{
    /// <summary>곡·난이도별 최고 기록. 다음 판의 페이스 비교를 위해 판정 순서별 누적 원점수도 저장한다.</summary>
    [Serializable]
    public sealed class BestRecord
    {
        public string key;
        public int score;
        public int maxCombo;
        public long[] cumulative;
        public string savedAtUtc;
    }

    public static class BestRecordStore
    {
        public static string KeyOf(string songId, string difficulty) => $"{songId}__{difficulty}";

        static string PathOf(string key) => Path.Combine(Application.persistentDataPath, $"best_{key}.json");

        public static BestRecord Load(string key)
        {
            string path = PathOf(key);
            if (!File.Exists(path)) return null;
            try
            {
                var rec = JsonUtility.FromJson<BestRecord>(File.ReadAllText(path));
                return rec != null && rec.key == key ? rec : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"최고 기록을 읽지 못했습니다 ({path}): {e.Message}");
                return null;
            }
        }

        /// <summary>기존 기록보다 높으면 저장하고 true.</summary>
        public static bool SaveIfBetter(BestRecord candidate)
        {
            var current = Load(candidate.key);
            if (current != null && current.score >= candidate.score) return false;
            candidate.savedAtUtc = DateTime.UtcNow.ToString("o");
            string path = PathOf(candidate.key);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(candidate));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            return true;
        }
    }
}
