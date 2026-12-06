using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 의상 전용 색 바꾸기: 원본 색 텍스처와 같은 UV의 의상 마스크(Resources, R = 상의, G = 하의)로 GPU에서 한 번(한 패스) 구운 텍스처를 만든다.
    /// 피부·머리·눈(마스크 0)은 원본 그대로다. 결과는 호출자의 인스턴스 머티리얼에만 넣는다(원본 머티리얼·텍스처 에셋은 그대로).
    /// 실패(셰이더·마스크·원본 없음)하면 null → 원본 모습을 쓴다.
    /// </summary>
    public static class OutfitTinter
    {
        public const string ShaderResource = "Avatars/OutfitRecolor";
        /// <summary>구운 텍스처 한 변의 최대 크기(모바일 메모리: 1024² RGBA + 밉 ≈ 5.3MB).</summary>
        public const int MaxSize = 1024;

        static Material blit;

        public static RenderTexture Bake(Texture source, CharacterDef character, OutfitLook outfit)
        {
            if (source == null || character == null || outfit.Original) return null;
            var mask = Resources.Load<Texture2D>(character.MaskResource);
            if (mask == null) return null;
            if (blit == null)
            {
                var shader = Resources.Load<Shader>(ShaderResource);
                if (shader == null || !shader.isSupported) return null;
                blit = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            int w = Mathf.Min(MaxSize, source.width), h = Mathf.Min(MaxSize, source.height);
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = $"{character.Id}_{outfit.Id.Replace('/', '-')}_outfit",
                useMipMap = true,
                autoGenerateMips = true,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 2,
            };
            rt.Create();
            float luma = character.OutfitLuma;
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) luma = Mathf.GammaToLinearSpace(luma);
            blit.SetTexture("_MaskTex", mask);
            blit.SetColor("_TopColor", outfit.Top.Color);
            blit.SetColor("_BottomColor", outfit.Bottom.Color);
            blit.SetFloat("_TopOn", outfit.Top.Original ? 0f : 1f);
            blit.SetFloat("_BottomOn", outfit.Bottom.Original ? 0f : 1f);
            blit.SetFloat("_RefLuma", luma);
            Graphics.Blit(source, rt, blit);
            return rt;
        }

        /// <summary>머티리얼의 색 텍스처(URP Lit은 _BaseMap).</summary>
        public static Texture BaseMapOf(Material m)
        {
            if (m == null) return null;
            if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) return m.GetTexture("_BaseMap");
            return m.mainTexture;
        }

        public static void SetBaseMap(Material m, Texture t)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", t);
        }

        public static void Release(ref RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            if (Application.isPlaying) Object.Destroy(rt); else Object.DestroyImmediate(rt);
            rt = null;
        }
    }
}
