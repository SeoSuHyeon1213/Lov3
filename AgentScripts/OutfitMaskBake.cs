using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
// 의상 마스크 굽기(메시 기반). 출력 채널: R = 상의, G = 하의(둘은 겹치지 않는다).: 삼각형마다 가장 큰 스킨 가중치의 뼈로 몸 부위를 정해 UV 공간에 래스터화한다.
//  - 지키는 부위(마스크 0): 머리·목·턱·눈, 손·손가락, 발·발가락(운동화) — 색과 무관하게 원본 유지.
//  - 의상 후보: 그 밖(몸통·팔·다리). 후보 안에서 색으로 피부(발목·목선)·트림을 뺀다.
//  - 상의/하의: 묶기 자세에서 모델별로 잰 실제 옷 경계 높이(아래 waistY)보다 낮으면 하의, 높으면 상의.
//  - 이음매: 의상 영역을 지키는 부위가 아닌 빈 텍셀로 3px 넓혀 쌍선형·밉 샘플에서 원본색이 새지 않게.
// 실행: unity command script eval --file AgentScripts/OutfitMaskBake.cs   (결과: Resources/Avatars/*_outfit_mask.png, Reviews/outfit_masks/*_region.png)
const int N = 1024;
const string dir = "Assets/_Project/Resources/Avatars/";
var log = new System.Text.StringBuilder();
var keepBones = new HashSet<HumanBodyBones> { HumanBodyBones.Head, HumanBodyBones.Neck, HumanBodyBones.Jaw, HumanBodyBones.LeftEye, HumanBodyBones.RightEye,
    HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes };
for (var b = HumanBodyBones.LeftThumbProximal; b <= HumanBodyBones.RightLittleDistal; b++) keepBones.Add(b);

float Ramp(float x, float a, float b) => Mathf.Clamp01((x - a) / (b - a));

foreach (var (id, fbxName, texName) in new[] { ("nova", "lov3_dancer_v1", "lov3_dancer_v1_color.jpg"), ("rio", "lov3_dancer_v2", "lov3_dancer_v2_color.jpg") })
{
    var go = AssetDatabase.LoadAssetAtPath<GameObject>(dir + fbxName + ".fbx");
    var inst = Object.Instantiate(go);
    try
    {
        var animator = inst.GetComponentInChildren<Animator>();
        var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>();
        var mesh = smr.sharedMesh;
        // 뼈 → 지키는 부위인지(휴머노이드가 아닌 뼈는 가장 가까운 휴머노이드 조상으로)
        var human = new Dictionary<Transform, HumanBodyBones>();
        for (var hb = HumanBodyBones.Hips; hb < HumanBodyBones.LastBone; hb++) { var t = animator.GetBoneTransform(hb); if (t != null) human[t] = hb; }
        HumanBodyBones? HumanOf(Transform t) { for (var c = t; c != null; c = c.parent) if (human.TryGetValue(c, out var hb)) return hb; return null; }
        bool[] boneKeep = smr.bones.Select(t => HumanOf(t) is HumanBodyBones hb && keepBones.Contains(hb)).ToArray();
        float hipsY = animator.GetBoneTransform(HumanBodyBones.Hips).position.y;
        // 상의/하의 경계 = 실제 옷 경계 높이(묶기 자세, 모델별로 잰 값). 뼈 가중치로는 나누지 않는다:
        //   Tripo 자동 스키닝이 재킷·이너 아랫부분에 허벅지·엉덩이 가중치를 크게 줘서 뼈로 나누면 재킷 앞 밑단·이너 아래·등 아래가 하의 색이 된다.
        //   NOVA 0.468: 재킷 시보리 밑단 y≈0.505, 그 아래 이너(검정 티) 밑단 립이 앞·옆·뒤 모두 y≈0.47, 바지는 그 아래에서만 보인다
        //     (OutfitLookShots.cs zoom 캡처로 확인, Reviews/outfit_parts/look_nova_original_original_zoom_*.png).
        //   RIO 0.476: 재킷 시보리(남색 허리 밴드, y 0.48~0.51) 아래 끝. 바지는 그 아래에서 보인다(look_rio_*_zoom 캡처).
        //   팔·소매는 묶기 자세에서 어깨 높이라 경계와 무관하다.
        float waistY = id == "rio" ? 0.476f : 0.468f;
        // RIO 허리띠: 열린 재킷 앞 사이로만 보이는 밝은 회색 벨트(y 0.48~0.515)가 재킷 남색 시보리(옆·뒤 y 0.48~0.51)와 같은 높이다.
        //   → 앞쪽 가운데 틈(|좌우| < 0.056, 이너 밑단 0.517까지)은
        //     하의로 하되, 남색 시보리 텍셀(채도 > 0.24이고 명도 < 0.42, 회색 벨트·바지는 채도 0.1~0.2)은 상의로 둔다. 그 밖(재킷 앞판·옆·뒤)은 waistY 그대로.
        bool hasBelt = id == "rio";
        const float beltTop = 0.517f, beltHalf = 0.056f, ribSat = 0.24f, ribDark = 0.42f;
        var beltZone = new bool[N * N];
        var hipsPos = animator.GetBoneTransform(HumanBodyBones.Hips).position;
        var lArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm).position; var rArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position;
        var bodyFwd = Vector3.Cross(rArm - lArm, animator.GetBoneTransform(HumanBodyBones.Head).position - hipsPos); bodyFwd.y = 0; bodyFwd.Normalize();
        var bodySide = Vector3.Cross(Vector3.up, bodyFwd);
        var verts = mesh.vertices;
        var uv = mesh.uv; var bw = mesh.boneWeights; var tris = mesh.triangles;
        // 정점별 지키는 부위 가중치 합
        var vKeep = new float[uv.Length];
        var footBones = new HashSet<HumanBodyBones> { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightToes };
        bool[] boneFoot = smr.bones.Select(t => HumanOf(t) is HumanBodyBones hb && footBones.Contains(hb)).ToArray();
        var vFoot = new float[uv.Length];
        var vY = new float[uv.Length]; // 묶기 자세 높이
        var vSide = new float[uv.Length]; var vFwd = new float[uv.Length]; // 엉덩이 기준 좌우·앞 거리
        for (int v = 0; v < uv.Length; v++)
        {
            var w = bw[v];
            float Sum(bool[] f) => (f[w.boneIndex0] ? w.weight0 : 0) + (f[w.boneIndex1] ? w.weight1 : 0) + (f[w.boneIndex2] ? w.weight2 : 0) + (f[w.boneIndex3] ? w.weight3 : 0);
            vKeep[v] = Sum(boneKeep);
            vFoot[v] = Sum(boneFoot);
            var wp = smr.transform.TransformPoint(verts[v]);
            vY[v] = wp.y;
            vSide[v] = Vector3.Dot(wp - hipsPos, bodySide); vFwd[v] = Vector3.Dot(wp - hipsPos, bodyFwd);
        }
        var part = new byte[N * N]; // 1 상의, 2 하의
        var region = new byte[N * N]; // 0 빈칸, 1 의상 후보, 2 지키는 부위
        int keepTris = 0, garmentTris = 0;
        for (int i = 0; i < tris.Length; i += 3)
        {
            int a = tris[i], b = tris[i + 1], c = tris[i + 2];
            bool keep = (vKeep[a] + vKeep[b] + vKeep[c]) / 3f > 0.5f
                        || (id == "rio" && Mathf.Max(vFoot[a], Mathf.Max(vFoot[b], vFoot[c])) > 0.25f); // RIO: 발목 이음새(종아리·발 가중치 섞임)도 원본
            if (keep) keepTris++; else garmentTris++;
            byte val = keep ? (byte)2 : (byte)1;
            Vector2 A = uv[a] * N, B = uv[b] * N, C = uv[c] * N;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.x, Mathf.Min(B.x, C.x)))), x1 = Mathf.Min(N - 1, Mathf.CeilToInt(Mathf.Max(A.x, Mathf.Max(B.x, C.x))));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.y, Mathf.Min(B.y, C.y)))), y1 = Mathf.Min(N - 1, Mathf.CeilToInt(Mathf.Max(A.y, Mathf.Max(B.y, C.y))));
            float area = (B.x - A.x) * (C.y - A.y) - (C.x - A.x) * (B.y - A.y);
            if (Mathf.Abs(area) < 1e-6f) continue;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    float w0 = ((B.x - p.x) * (C.y - p.y) - (C.x - p.x) * (B.y - p.y)) / area;
                    float w1 = ((C.x - p.x) * (A.y - p.y) - (A.x - p.x) * (C.y - p.y)) / area;
                    float w2 = 1 - w0 - w1;
                    const float e = -0.02f; // 가장자리 텍셀 포함
                    if (w0 < e || w1 < e || w2 < e) continue;
                    int k = y * N + x;
                    // 상의/하의는 텍셀마다: 삼각형 안에서 높이를 보간해 경계선이 삼각형 톱니가 아니라 옷 밑단 높이를 따라가게
                    float ty = w0 * vY[a] + w1 * vY[b] + w2 * vY[c];
                    float tx = Mathf.Abs(w0 * vSide[a] + w1 * vSide[b] + w2 * vSide[c]);
                    bool belt = hasBelt && ty >= waistY && w0 * vFwd[a] + w1 * vFwd[b] + w2 * vFwd[c] > 0f
                                && tx < beltHalf && ty < beltTop;
                    byte prt = ty < waistY ? (byte)2 : (byte)1;
                    if (val == 1 && (region[k] == 0 || region[k] == 1)) beltZone[k] = belt;
                    if (val == 2 || region[k] == 0) { region[k] = val; part[k] = prt; } // 지키는 부위가 우선
                }
        }
        // 색: 원본 jpg를 N×N으로
        var src = new Texture2D(2, 2); src.LoadImage(File.ReadAllBytes(dir + texName));
        var mask = new float[N * N];
        int garmentPx = 0, skinCut = 0, trimCut = 0;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int k = y * N + x;
                if (region[k] != 1) continue;
                garmentPx++;
                var col = src.GetPixelBilinear((x + 0.5f) / N, (y + 0.5f) / N);
                Color.RGBToHSV(col, out float h, out float s, out float v); h *= 360f;
                if (beltZone[k]) part[k] = s > ribSat && v < ribDark ? (byte)1 : (byte)2; // RIO 앞 허리: 벨트·바지 = 하의, 남색 시보리 = 상의
                // 피부(주황·분홍, 채도 있음): 발목·목선·손목
                float skin = (h < 24f || h > 330f) ? Ramp(s, 0.30f, 0.38f) * Ramp(v, 0.25f, 0.32f) : 0f;
                float trim;
                if (id == "nova")
                    trim = Mathf.Max((h > 150f && h < 210f) ? Ramp(s, 0.22f, 0.30f) : 0f,        // 청록 장식
                           Mathf.Max(Ramp(v, 0.84f, 0.90f) * Ramp(0.20f - s, 0f, 0.05f),            // 흰 패널
                                     (h > 245f && h < 300f) ? Ramp(s, 0.40f, 0.48f) : 0f));          // 머리카락이 칼라에 닿은 곳
                else
                    trim = Ramp(0.26f - v, 0f, 0.06f);                                             // 검정 이너·벨트·소매 시보리
                float m = (1f - skin) * (1f - trim);
                if (skin > 0.5f) skinCut++; else if (trim > 0.5f) trimCut++;
                mask[k] = m;
            }
        Object.DestroyImmediate(src);
        // 이음매 넓히기: 의상 값을 빈 텍셀로 3px(지키는 부위에는 넣지 않음)
        for (int it = 0; it < 3; it++)
        {
            var next = (float[])mask.Clone();
            for (int y = 1; y < N - 1; y++)
                for (int x = 1; x < N - 1; x++)
                {
                    int k = y * N + x;
                    if (region[k] != 0) continue;
                    float best = 0; byte bp = 0;
                    foreach (int d in new[] { -1, 1, -N, N }) if (mask[k + d] > best) { best = mask[k + d]; bp = part[k + d]; }
                    if (best > 0) { next[k] = best; region[k] = 3; part[k] = bp; }
                }
            mask = next;
        }
        // 1px 부드럽게(지키는 부위는 0 유지)
        var soft = (float[])mask.Clone();
        for (int y = 1; y < N - 1; y++)
            for (int x = 1; x < N - 1; x++)
            {
                int k = y * N + x;
                if (region[k] == 2) { soft[k] = 0; continue; }
                soft[k] = (mask[k] * 4 + mask[k - 1] + mask[k + 1] + mask[k - N] + mask[k + N]) / 8f;
            }
        var outTex = new Texture2D(N, N, TextureFormat.RGB24, false, true);
        var regTex = new Texture2D(N, N, TextureFormat.RGB24, false);
        var px = new Color[N * N]; var rpx = new Color[N * N];
        for (int k = 0; k < px.Length; k++)
        {
            float m = region[k] == 2 ? 0 : soft[k];
            px[k] = part[k] == 2 ? new Color(0, m, 0) : new Color(m, 0, 0);
            rpx[k] = region[k] == 2 ? new Color(0.9f, 0.4f, 0.2f) : region[k] == 0 ? Color.black : (part[k] == 2 ? new Color(0.15f, 0.25f + 0.7f * m, 0.2f) : new Color(0.2f, 0.25f, 0.3f + 0.7f * m));
        }
        outTex.SetPixels(px); outTex.Apply(); regTex.SetPixels(rpx); regTex.Apply();
        File.WriteAllBytes(dir + fbxName + "_outfit_mask.png", outTex.EncodeToPNG());
        File.WriteAllBytes($"Reviews/outfit_masks/{fbxName}_region.png", regTex.EncodeToPNG());
        Object.DestroyImmediate(outTex); Object.DestroyImmediate(regTex);
        int topPx = 0, botPx = 0; for (int k = 0; k < px.Length; k++) { if (px[k].r > 0.5f) topPx++; if (px[k].g > 0.5f) botPx++; }
        log.AppendLine($"{id}: 상의 텍셀 {topPx}, 하의 텍셀 {botPx}, 허리 높이 {waistY:0.000}(엉덩이 {hipsY:0.000})");
        log.AppendLine($"{id}: 삼각형 지킴 {keepTris} / 의상 후보 {garmentTris}, 의상 후보 텍셀 {garmentPx}, 피부 제외 {skinCut}, 트림 제외 {trimCut}, 마스크 평균 {soft.Average():0.000}");
    }
    finally { Object.DestroyImmediate(inst); }
    // 임포트: 선형 RGB(R 상의, G 하의), 압축 없음(1024² RGB24 = 3MB, 경계가 뭉개지지 않게), 밉 없음
    var mp = dir + fbxName + "_outfit_mask.png";
    AssetDatabase.ImportAsset(mp, ImportAssetOptions.ForceSynchronousImport);
    var ti = (TextureImporter)AssetImporter.GetAtPath(mp);
    ti.textureType = TextureImporterType.Default;
    ti.sRGBTexture = false; ti.mipmapEnabled = false; ti.maxTextureSize = 1024; ti.wrapMode = TextureWrapMode.Clamp;
    ti.alphaSource = TextureImporterAlphaSource.None;
    ti.textureCompression = TextureImporterCompression.Uncompressed;
    ti.SaveAndReimport();
}
return log.ToString();
