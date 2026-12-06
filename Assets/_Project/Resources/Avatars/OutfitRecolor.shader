// 의상 색 바꾸기(한 번 굽기용 Blit, 한 패스): 원본 색 텍스처 × 의상 마스크(같은 UV, R = 상의, G = 하의) → 부위마다 고른 색으로.
// 명암 유지: 고른 색 × (그 텍셀 밝기 / 의상 평균 밝기). 평균보다 밝은 하이라이트는 조금 하얗게 남긴다.
// _TopOn/_BottomOn이 0인 부위(기본 색)와 마스크 0인 피부·머리·눈·신발은 원본 그대로. 결과는 인스턴스 머티리얼의 _BaseMap으로만 쓴다.
Shader "Hidden/Lov3/OutfitRecolor"
{
    Properties
    {
        _MainTex ("Base", 2D) = "white" {}
        _MaskTex ("Outfit Mask (R top, G bottom)", 2D) = "black" {}
        _TopColor ("Top Color", Color) = (1,1,1,1)
        _BottomColor ("Bottom Color", Color) = (1,1,1,1)
        _TopOn ("Top On", Float) = 1
        _BottomOn ("Bottom On", Float) = 1
        _RefLuma ("Outfit Mean Luma (linear)", Float) = 0.2
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            sampler2D _MaskTex;
            float4 _TopColor, _BottomColor;
            float _TopOn, _BottomOn;
            float _RefLuma;

            float3 Tint(float3 color, float k, float refLuma)
            {
                float3 t = color * min(k, 1.0);
                t += saturate(k - 1.0) * lerp(color, 1.0, 0.5) * refLuma; // 하이라이트
                return saturate(t);
            }

            float4 frag (v2f_img i) : SV_Target
            {
                float4 c = tex2D(_MainTex, i.uv);
                float2 m = tex2D(_MaskTex, i.uv).rg * float2(_TopOn, _BottomOn);
                float l = dot(c.rgb, float3(0.2126, 0.7152, 0.0722));
                float k = l / max(_RefLuma, 0.002);
                float3 rgb = lerp(c.rgb, Tint(_TopColor.rgb, k, _RefLuma), m.x);
                rgb = lerp(rgb, Tint(_BottomColor.rgb, k, _RefLuma), m.y);
                return float4(rgb, c.a);
            }
            ENDCG
        }
    }
}
