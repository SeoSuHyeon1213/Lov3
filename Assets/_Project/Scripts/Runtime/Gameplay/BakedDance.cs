using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// NOVA 리그에 리타게팅한 Humanoid 클립을 근육 값으로 미리 구운 것(30fps, 클립 끝 = 처음).
    /// 박(실수) → 자세가 순수 함수라서 같은 곡 시각은 언제나 같은 자세다(일시정지·되감기·재도전·프레임률과 무관).
    /// </summary>
    public sealed class BakedDance
    {
        public const float Fps = 30f;

        public readonly double Length, SecondsPerBeat, Phase;
        public readonly int Beats;
        public readonly string Name;
        /// <summary>구운 프레임 전체의 몸 위치 평균 수평 위치(무대 가운데로 되돌릴 기준).</summary>
        public readonly Vector2 MeanXZ;
        readonly float[][] muscles;
        readonly Vector3[] body;
        readonly Quaternion[] rot;

        public int FrameCount => muscles.Length;

        public BakedDance(string name, double length, int beats, double phase, float[][] muscles, Vector3[] body, Quaternion[] rot)
        {
            Name = name; Length = length; Beats = beats; Phase = phase;
            SecondsPerBeat = length / beats;
            this.muscles = muscles; this.body = body; this.rot = rot;
            Vector2 s = Vector2.zero;
            foreach (var b in body) s += new Vector2(b.x, b.z);
            MeanXZ = s / Mathf.Max(1, body.Length);
        }

        /// <summary>프레임 수(클립 끝 포함): 0..round(길이×fps).</summary>
        public static int FramesFor(double length) => Mathf.RoundToInt((float)(length * Fps)) + 1;

        /// <summary>클립 박(실수, 음수 가능) → 클립 시각 [0, Length).</summary>
        public double ClipTime(double clipBeat)
        {
            double u = clipBeat - System.Math.Floor(clipBeat / Beats) * Beats; // [0, Beats)
            double t = Phase + u * SecondsPerBeat;
            t -= System.Math.Floor(t / Length) * Length;
            return t;
        }

        /// <summary>클립 박의 자세: 이웃 두 프레임의 근육·몸 위치 선형 보간, 몸 회전 구면 보간.</summary>
        public void Sample(double clipBeat, float[] outMuscles, out Vector3 bodyPosition, out Quaternion bodyRotation)
        {
            double f = ClipTime(clipBeat) * Fps;
            int last = muscles.Length - 1;
            int i0 = Mathf.Clamp((int)System.Math.Floor(f), 0, last);
            int i1 = Mathf.Min(i0 + 1, last);
            float w = Mathf.Clamp01((float)(f - i0));
            var a = muscles[i0]; var b = muscles[i1];
            int n = Mathf.Min(outMuscles.Length, a.Length);
            for (int i = 0; i < n; i++) outMuscles[i] = a[i] + (b[i] - a[i]) * w;
            bodyPosition = Vector3.Lerp(body[i0], body[i1], w);
            bodyRotation = Quaternion.Slerp(rot[i0], rot[i1], w);
        }

        /// <summary>
        /// 곡 박 몇 개를 클립 박 하나로 쓸지(1 또는 2): 재생 속도(클립 박 간격 ÷ 곡 박 간격)가 1배에 더 가까운 쪽.
        /// 예: 150 BPM(0.4초)에 0.59초 박 클립은 2박에 한 번(0.74배), 123 BPM은 1박에 한 번(1.21배).
        /// </summary>
        public static int SongBeatsPerClipBeat(double songBpm, double clipSecondsPerBeat)
        {
            if (songBpm <= 0 || clipSecondsPerBeat <= 0) return 1;
            double songSpb = 60.0 / songBpm;
            double r1 = System.Math.Abs(System.Math.Log(clipSecondsPerBeat / songSpb));
            double r2 = System.Math.Abs(System.Math.Log(clipSecondsPerBeat / (2 * songSpb)));
            return r2 < r1 ? 2 : 1;
        }

        /// <summary>재생 속도(1 = 원래 클립 속도).</summary>
        public static double PlaybackRate(double songBpm, double clipSecondsPerBeat)
            => clipSecondsPerBeat / (SongBeatsPerClipBeat(songBpm, clipSecondsPerBeat) * 60.0 / songBpm);
    }
}
