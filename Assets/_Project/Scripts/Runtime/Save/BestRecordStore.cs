using System;
using System.IO;
using Rhythm.Core;
using UnityEngine;

namespace Rhythm.Save
{
    /// <summary>곡·난이도(·모드)별 개인 최고 기록. 다음 판의 페이스 비교를 위해 판정 순서별 누적 원점수도 저장한다.</summary>
    [Serializable]
    public sealed class BestRecord
    {
        public string key;
        public int score;
        public int maxCombo;
        public long[] cumulative;
        public string savedAtUtc;
        /// <summary>기록한 채보의 지문(ChartVersion.Of). 비어 있으면 버전 도입 전 기록.</summary>
        public string chartVersion;
        /// <summary>기록할 때의 점수 규칙 버전(ScoreRules.Version). 0이면 버전 도입 전 기록.</summary>
        public int ruleVersion;
    }

    /// <summary>
    /// 개인 최고 기록 저장소. 파일은 채보·점수 규칙 버전별로 나뉜다: best_{곡}__{난이도}[__circle]__c{채보}r{규칙}.json.
    /// - 채보나 점수 규칙이 바뀌면 새 파일에 기록하고, 이전 버전 파일(버전 도입 전 best_{키}.json 포함)은
    ///   읽지도(비교하지 않음) 덮어쓰지도 지우지도 않는다.
    /// - 고스트 기록은 이 저장소를 쓰지 않는다(Core.GhostRecord, 코드로 생성).
    /// - 저장은 임시 파일에 쓴 뒤 교체(File.Replace, 이전 내용은 .bak으로 남김). 중간에 실패해도 기존 파일이 남는다.
    /// </summary>
    public static class BestRecordStore
    {
        public static string KeyOf(string songId, string difficulty) => $"{songId}__{difficulty}";

        /// <summary>저장 폴더(검수 스크립트가 바꿔 쓸 수 있다). 기본은 persistentDataPath.</summary>
        public static string Directory { get; set; }
        static string Dir => string.IsNullOrEmpty(Directory) ? Application.persistentDataPath : Directory;

        public static string PathOf(string key, string chartVersion, int ruleVersion = ScoreRules.Version)
            => Path.Combine(Dir, $"best_{key}__c{chartVersion}r{ruleVersion}.json");

        /// <summary>버전 도입 전 파일 경로(읽기 전용 참고: 지우거나 덮어쓰지 않는다).</summary>
        public static string LegacyPathOf(string key) => Path.Combine(Dir, $"best_{key}.json");

        /// <summary>같은 채보·점수 규칙 버전의 기록. 없거나 버전이 다르거나 손상됐으면 null.</summary>
        public static BestRecord Load(string key, string chartVersion)
        {
            string path = PathOf(key, chartVersion);
            if (!File.Exists(path)) return null;
            try
            {
                var rec = JsonUtility.FromJson<BestRecord>(File.ReadAllText(path));
                return rec != null && rec.key == key && rec.chartVersion == chartVersion && rec.ruleVersion == ScoreRules.Version ? rec : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"최고 기록을 읽지 못했습니다 ({path}): {e.Message}");
                return null;
            }
        }

        /// <summary>비교하지 않는 이전 버전 기록이 남아 있는지(표시용).</summary>
        public static bool HasLegacy(string key) => File.Exists(LegacyPathOf(key));

        /// <summary>같은 버전의 기존 기록보다 높으면 저장하고 true. candidate의 chartVersion이 비어 있으면 저장하지 않는다.</summary>
        public static bool SaveIfBetter(BestRecord candidate)
        {
            if (string.IsNullOrEmpty(candidate.chartVersion)) return false;
            candidate.ruleVersion = ScoreRules.Version;
            var current = Load(candidate.key, candidate.chartVersion);
            if (current != null && current.score >= candidate.score) return false;
            candidate.savedAtUtc = DateTime.UtcNow.ToString("o");
            string path = PathOf(candidate.key, candidate.chartVersion);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(candidate));
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
            else File.Move(tmp, path);
            return true;
        }
    }
}
