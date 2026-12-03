using UnityEngine;

namespace Rhythm.Timing
{
    /// <summary>검증용 클릭 트랙 오디오를 코드로 만든다. 음원 파일 없이 정확한 박자 위치를 보장한다.</summary>
    public static class ClickTrackAudio
    {
        /// <param name="bpm">템포</param>
        /// <param name="beats">클릭 개수</param>
        /// <param name="firstBeat">첫 클릭의 곡 시간(초)</param>
        /// <param name="beatsPerBar">강박 간격 (첫 박을 높은 음으로)</param>
        public static AudioClip Create(double bpm, int beats, double firstBeat, int beatsPerBar = 4)
        {
            int rate = AudioSettings.outputSampleRate;
            double spb = 60.0 / bpm;
            double length = firstBeat + beats * spb + 0.5;
            int total = Mathf.CeilToInt((float)(length * rate));
            var data = new float[total];

            int clickLen = (int)(0.03 * rate); // 30ms 클릭
            for (int b = 0; b < beats; b++)
            {
                int start = (int)System.Math.Round((firstBeat + b * spb) * rate);
                double freq = b % beatsPerBar == 0 ? 1760.0 : 1320.0;
                for (int i = 0; i < clickLen && start + i < total; i++)
                {
                    double t = (double)i / rate;
                    double env = System.Math.Exp(-t * 180.0); // 날카로운 어택 → 시작 지점이 곧 박자 위치
                    data[start + i] += (float)(System.Math.Sin(2 * System.Math.PI * freq * t) * env * 0.8);
                }
            }

            var clip = AudioClip.Create($"Click_{bpm}bpm_{beats}", total, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
