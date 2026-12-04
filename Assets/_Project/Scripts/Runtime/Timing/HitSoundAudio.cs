using UnityEngine;

namespace Rhythm.Timing
{
    /// <summary>
    /// 터치 효과음. 파일 대신 코드로 만들어 앞부분 무음이 없음을 보장한다(첫 샘플부터 소리).
    /// 짧고 높은 "틱"이라 킥·베이스와 대역이 덜 겹친다. 시작 시 한 번 만들어 두고 재사용한다.
    /// </summary>
    public static class HitSoundAudio
    {
        public const double Length = 0.035;

        public static AudioClip Create(int sampleRate = 0)
        {
            int rate = sampleRate > 0 ? sampleRate : AudioSettings.outputSampleRate;
            var data = Samples(rate);
            var clip = AudioClip.Create("HitTick", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>효과음 샘플(모노). 코사인으로 시작해 첫 샘플이 최대 진폭 근처다.</summary>
        public static float[] Samples(int rate)
        {
            int n = Mathf.CeilToInt((float)(Length * rate));
            var d = new float[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / rate;
                double env = System.Math.Exp(-t * 140.0);
                double v = 0.65 * System.Math.Cos(2 * System.Math.PI * 2100 * t) + 0.35 * System.Math.Cos(2 * System.Math.PI * 3400 * t);
                // 끝 2ms는 0으로 페이드(잘림 잡음 방지)
                double tail = System.Math.Min(1.0, (n - 1 - i) / (0.002 * rate));
                d[i] = (float)(v * env * tail * 0.9);
            }
            return d;
        }

        /// <summary>절댓값이 threshold 이상인 첫 샘플까지의 길이(초). 앞부분 무음 점검용.</summary>
        public static double LeadingSilence(float[] samples, int rate, float threshold = 0.05f)
        {
            for (int i = 0; i < samples.Length; i++)
                if (Mathf.Abs(samples[i]) >= threshold) return (double)i / rate;
            return (double)samples.Length / rate;
        }
    }
}
