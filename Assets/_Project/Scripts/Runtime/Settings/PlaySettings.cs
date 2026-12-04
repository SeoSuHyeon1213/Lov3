using Rhythm.Core;
using UnityEngine;

namespace Rhythm.Settings
{
    /// <summary>
    /// 사용자 설정(PlayerPrefs, 앱을 다시 실행해도 유지). 바꿀 때마다 바로 저장한다.
    /// - 입력 오프셋(ms, 정수): 판정 시각 = 탭 곡 시간 − 오프셋. 탭이 늦게 인식되는 기기는 양수.
    ///   노트 표시와 음악 재생 시각은 바꾸지 않는다(판정에만 적용).
    /// - 터치 효과음 켜기/끄기(기본 켜짐).
    /// </summary>
    public static class PlaySettings
    {
        public const string OffsetKey = "sync_input_offset_ms";
        public const string HitSoundKey = "hit_sound_on";
        public static readonly int MaxOffsetMs = (int)System.Math.Round(SyncCalibration.MaxOffset * 1000);

        public static int InputOffsetMs
        {
            get => ClampMs(PlayerPrefs.GetInt(OffsetKey, 0));
            set { PlayerPrefs.SetInt(OffsetKey, ClampMs(value)); PlayerPrefs.Save(); }
        }

        public static double InputOffsetSeconds => InputOffsetMs / 1000.0;

        public static bool HitSoundOn
        {
            get => PlayerPrefs.GetInt(HitSoundKey, 1) != 0;
            set { PlayerPrefs.SetInt(HitSoundKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static int ClampMs(int ms) => Mathf.Clamp(ms, -MaxOffsetMs, MaxOffsetMs);

        /// <summary>"+12ms" / "0ms" / "−8ms"</summary>
        public static string Format(int ms) => ms > 0 ? $"+{ms}ms" : ms < 0 ? $"−{-ms}ms" : "0ms";
    }
}
