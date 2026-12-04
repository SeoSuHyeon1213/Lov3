using UnityEngine;

namespace Rhythm.QA
{
    /// <summary>
    /// QA 신고함(S-QATools) 연결 값. 게임에는 비밀 값이 필요 없다(주소와 프로젝트 id만).
    /// 프로젝트는 신고함 관리자 페이지 → 게임 · 연결 탭에서 같은 id로 만들고, 허용 주소에 native 를 넣는다
    /// (Android·에디터의 UnityWebRequest는 Origin 헤더를 보내지 않는다).
    /// </summary>
    public static class QaConfig
    {
        public const string DefaultEndpoint = "https://s-qatools.giornogiobana1234.workers.dev";
        public const string Project = "lov3";
        /// <summary>서버가 받는 값: toss · gamejolt · web · other. 설치형 Unity 빌드는 other.</summary>
        public const string Platform = "other";

        /// <summary>개발 빌드·에디터에서만: 이 PlayerPrefs 키에 주소를 넣으면 그쪽으로 보낸다(로컬 신고함 시험용).</summary>
        public const string EndpointOverrideKey = "qa_endpoint";

        public static string Endpoint
        {
            get
            {
                if (Debug.isDebugBuild)
                {
                    var o = PlayerPrefs.GetString(EndpointOverrideKey, "");
                    if (!string.IsNullOrWhiteSpace(o)) return o.Trim().TrimEnd('/');
                }
                return DefaultEndpoint;
            }
        }

        /// <summary>개발 빌드·에디터는 test, 출시 빌드는 prod.</summary>
        public static string Channel => Debug.isDebugBuild ? "test" : "prod";

        /// <summary>화면 사진 한도(서버 700KB보다 조금 작게, SDK와 같음)와 긴 변 길이.</summary>
        public const int MaxShotBytes = 650 * 1024, ShotMaxEdge = 1280;
        /// <summary>인터넷이 끊겼을 때 기기에 쌓아 둘 신고 수(SDK와 같음).</summary>
        public const int QueueMax = 3;
    }
}
