using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 프로토타입용 도형 스프라이트를 코드로 만든다. 최종 아트가 들어오면 같은 자리를 교체하면 된다.
    /// 모든 도형은 흰색이므로 SpriteRenderer.color / Image.color로 색을 입힌다.
    /// </summary>
    public static class SpriteFactory
    {
        static Sprite pill, circle, ring, white, rounded, vGradient, softDisc;

        /// <summary>4:1 알약 모양. 1×0.25 유닛.</summary>
        public static Sprite Pill => pill ? pill : pill = Make(256, 64, 256, (x, y, w, h) => RoundedRectAlpha(x, y, w, h, h / 2f));

        public static Sprite Circle => circle ? circle : circle = Make(128, 128, 128, (x, y, w, h) => RoundedRectAlpha(x, y, w, h, w / 2f));

        /// <summary>얇은 고리. 판정 효과용.</summary>
        public static Sprite Ring => ring ? ring : ring = Make(256, 256, 256, (x, y, w, h) =>
        {
            float cx = x - w / 2f + 0.5f, cy = y - h / 2f + 0.5f;
            float d = Mathf.Sqrt(cx * cx + cy * cy);
            float outer = w / 2f - 1f, thick = 10f;
            return Mathf.Clamp01(outer - d + 0.5f) * Mathf.Clamp01(d - (outer - thick) + 0.5f);
        });

        /// <summary>1×1 유닛 흰 사각형(스케일로 크기 지정).</summary>
        public static Sprite White => white ? white : white = Make(4, 4, 4, (x, y, w, h) => 1f);

        /// <summary>UI용 모서리 둥근 사각형(9-slice, 반지름 16px).</summary>
        public static Sprite Rounded
        {
            get
            {
                if (rounded) return rounded;
                var tex = MakeTexture(64, 64, (x, y, w, h) => RoundedRectAlpha(x, y, w, h, 16f));
                rounded = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 64, 0,
                                        SpriteMeshType.FullRect, new Vector4(20, 20, 20, 20));
                return rounded;
            }
        }

        /// <summary>세로 그라데이션: 아래는 불투명, 위로 갈수록 투명. 1×1 유닛. 색은 renderer.color로.</summary>
        public static Sprite FadeUp => vGradient ? vGradient : vGradient = Make(64, 64, 64, (x, y, w, h) => 1f - y / (h - 1f));


        /// <summary>가운데가 불투명하고 가장자리로 부드럽게 사라지는 원. 1×1 유닛. 무대 바닥 빛·접지 그림자·어둡게 덮는 막용.</summary>
        public static Sprite SoftDisc => softDisc ? softDisc : softDisc = Make(128, 128, 128, (x, y, w, h) =>
        {
            float cx = (x + 0.5f) / w * 2f - 1f, cy = (y + 0.5f) / h * 2f - 1f;
            float d = Mathf.Sqrt(cx * cx + cy * cy);
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - 0.25f) / 0.75f));
        });

        public static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            return c;
        }

        delegate float AlphaFn(int x, int y, int w, int h);

        static Sprite Make(int w, int h, float ppu, AlphaFn fn)
            => Sprite.Create(MakeTexture(w, h, fn), new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);

        static Texture2D MakeTexture(int w, int h, AlphaFn fn)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(fn(x, y, w, h)) * 255));
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        /// <summary>둥근 사각형 내부 알파(가장자리 1px 안티에일리어싱).</summary>
        static float RoundedRectAlpha(int x, int y, int w, int h, float r)
        {
            float px = x + 0.5f, py = y + 0.5f;
            float dx = Mathf.Max(r - px, px - (w - r), 0f);
            float dy = Mathf.Max(r - py, py - (h - r), 0f);
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            return Mathf.Clamp01(r - d + 0.5f);
        }
    }
}
