using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
// 발 미끄러짐 비교(분석 전용, 에셋 변경 없음): 같은 클립을 원본 Mixamo 골격(FBX 자체)과 NOVA 리그에 각각 샘플링해
// 디딤발(가장 낮은 발가락이 바닥 1.5% 키 안에 3프레임 이상 머무는 구간)의 수평 이동을 다리 길이로 나눠 비교한다.
// NOVA 쪽은 실행 중과 같게 매 프레임 가장 낮은 발가락을 바닥(0)에 붙인다(세로만).
var log = new System.Text.StringBuilder();
var nova = Object.Instantiate(Resources.Load<GameObject>("Avatars/lov3_dancer_v1"));
try {
  foreach (var file in new[] { "Ch42_nonPBR@Hip Hop Dancing (1).fbx", "Ch42_nonPBR@Hip Hop Dancing (2).fbx", "Ch42_nonPBR@Hip Hop Dancing.fbx" })
  {
    var path = "Assets/_Project/Animations/Mixamo/" + file;
    var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().First(c => !c.name.StartsWith("__preview"));
    var src = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
    if (src.GetComponent<Animator>() == null) src.AddComponent<Animator>().avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().First();
    try {
      foreach (var (go, tag) in new[] { (src, "원본"), (nova, "NOVA") })
      {
        var an = go.GetComponent<Animator>();
        var toes = new[] { an.GetBoneTransform(HumanBodyBones.LeftToes) ?? an.GetBoneTransform(HumanBodyBones.LeftFoot), an.GetBoneTransform(HumanBodyBones.RightToes) ?? an.GetBoneTransform(HumanBodyBones.RightFoot) };
        var hips = an.GetBoneTransform(HumanBodyBones.Hips);
        int n = Mathf.RoundToInt(clip.length * 30);
        var P = new List<Vector3[]>();
        float leg = 0;
        for (int f = 0; f <= n; f++)
        {
          clip.SampleAnimation(go, f / 30f);
          var p = toes.Select(t => go.transform.InverseTransformPoint(t.position)).ToArray();
          float lo = Mathf.Min(p[0].y, p[1].y);
          for (int i = 0; i < 2; i++) p[i].y -= lo; // 접지(세로만)
          P.Add(p);
          leg += go.transform.InverseTransformPoint(hips.position).y - lo;
        }
        leg /= P.Count;
        float tol = 0.015f * leg * 1.9f; // 키(≈ 골반 높이 × 1.9)의 1.5%
        var drifts = new List<float>(); float stanceFrames = 0;
        for (int i = 0; i < 2; i++)
        {
          int s = -1;
          for (int f = 0; f <= P.Count; f++)
          {
            bool down = f < P.Count && P[f][i].y <= tol;
            if (down && s < 0) s = f;
            if (!down && s >= 0)
            {
              if (f - s >= 3) { var a = P[s][i]; var b = P[f - 1][i]; drifts.Add(new Vector2(b.x - a.x, b.z - a.z).magnitude / leg); stanceFrames += f - s; }
              s = -1;
            }
          }
        }
        drifts.Sort();
        log.AppendLine($"{file} {tag}: 디딤 구간 {drifts.Count}개(전체 프레임의 {100f * stanceFrames / (2 * P.Count):0}%), 구간당 수평 이동/다리 길이 중앙값 {(drifts.Count > 0 ? drifts[drifts.Count / 2] : 0):0.000} 최대 {(drifts.Count > 0 ? drifts.Last() : 0):0.000}, 합 {drifts.Sum():0.00}");
      }
    } finally { Object.DestroyImmediate(src); }
  }
} finally { Object.DestroyImmediate(nova); }
return log.ToString();
