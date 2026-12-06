using System.Collections.Generic;
using UnityEngine;

namespace Rhythm.UI
{
    /// <summary>
    /// 곡 아트·무대 비트맵(GPT 제작, Resources/Art). 파일이 없으면 null을 돌려주고 화면은 기존 그라데이션·단색 무대로 그린다.
    /// 텍스처 가져오기 형식(Default/Sprite)과 무관하게 Texture2D로 읽어 스프라이트를 만든다(한 번만).
    /// </summary>
    public static class SongArt
    {
        public const string NeonEdmCover = "Art/NeonEdmCover";
        public const string NeonEdmStage = "Art/NeonEdmStage";

        static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>();

        /// <summary>곡 커버(글자 없는 정사각 그림). 지금은 EDM만 있다.</summary>
        public static Sprite CoverOf(string songId) => songId == "edm" ? Load(NeonEdmCover) : null;

        /// <summary>라이브 무대 배경. 곡마다 따로 생기기 전까지 모든 곡이 같은 네온 무대를 쓴다.</summary>
        public static Sprite Stage() => Load(NeonEdmStage);

        public static Sprite Load(string resource)
        {
            if (cache.TryGetValue(resource, out var s) && s != null) return s;
            var tex = Resources.Load<Texture2D>(resource);
            s = tex == null ? null : Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            if (s != null) { s.name = resource; cache[resource] = s; }
            return s;
        }
    }
}
