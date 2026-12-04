using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// NOVA가 출 Humanoid 클립 두 개(도입·마무리용 작은 동작, 후렴용 큰 동작)와 각 클립의 박 정보.
    /// Resources/Avatars/lov3_dance_set에 둔다. 없거나 클립이 비면 GhostAvatarView는 코드로 만든 기존 8박 루프를 춘다.
    /// 클립 박: 클립 시각 = Phase + 박 × (Length / Beats). 정수 박 = 골반이 가장 낮은 순간(박에 내려앉는 춤과 같은 기준).
    /// </summary>
    [CreateAssetMenu(menuName = "Lov3/NOVA Dance Set")]
    public sealed class NovaDanceSet : ScriptableObject
    {
        public const string Resource = "Avatars/lov3_dance_set";

        [System.Serializable]
        public struct Move
        {
            public AnimationClip clip;
            [Tooltip("클립 첫 박(골반이 가장 낮은 순간)의 클립 시각(초)")] public float phase;
            [Tooltip("클립 한 바퀴의 박 수(클립 길이 ÷ 박 수 = 박 간격)")] public int beats;
            [Tooltip("출처 파일 이름(검수 기록용)")] public string source;

            public bool Valid => clip != null && clip.humanMotion && beats > 0 && clip.length > 0.1f;
            public double SecondsPerBeat => clip.length / (double)beats;
        }

        public Move intro;
        public Move chorus;

        public bool Valid => intro.Valid && chorus.Valid;
    }
}
