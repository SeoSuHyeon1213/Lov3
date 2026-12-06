using System.IO;
using System.Linq;
using UnityEngine;
using Rhythm.Gameplay;
// 편집 모드 의상 경계 확인: 캐릭터 모델(묶기 자세)을 앞·옆·뒤(몸 앞 기준)에서 상의·하의 색 조합으로 렌더해 Reviews/outfit_parts/look_*.png로 저장.
// 조합 목록: Temp/outfit_look_shots.txt 한 줄에 "캐릭터 상의 하의 [grid]" (예: nova gold crimson grid). grid면 높이 0.02 간격 안내선(0.1마다 진하게).
// 실행: unity command script eval --file AgentScripts/OutfitLookShots.cs
Directory.CreateDirectory("Reviews/outfit_parts");
var log = new System.Text.StringBuilder();
var lines = File.Exists("Temp/outfit_look_shots.txt") ? File.ReadAllLines("Temp/outfit_look_shots.txt").Where(l => l.Trim().Length > 0).ToArray() : new[] { "nova gold crimson", "rio crimson cobalt" };
foreach (var line in lines)
{
    var a = line.Split(' ');
    var c = PlayerLook.Find(a[0]);
    var look = new OutfitLook(PlayerLook.FindOutfit(a[1]), PlayerLook.FindOutfit(a[2]));
    bool grid = a.Length > 3 && (a[3] == "grid" || a[3] == "zoom");
    bool zoom = a.Length > 3 && a[3] == "zoom"; // 허리 부근 확대(0.40~0.64, 0.01 간격, 0.05마다 진하게)
    var go = Object.Instantiate(Resources.Load<GameObject>(c.ModelResource));
    go.transform.position = new Vector3(1000, 0, 0);
    var an = go.GetComponentInChildren<Animator>();
    var smr = go.GetComponentInChildren<SkinnedMeshRenderer>();
    var mat = new Material(smr.sharedMaterial); smr.sharedMaterial = mat;
    var orig = OutfitTinter.BaseMapOf(mat);
    var baked = OutfitTinter.Bake(orig, c, look);
    OutfitTinter.SetBaseMap(mat, baked != null ? (Texture)baked : orig);
    var b = smr.bounds;
    // 몸 앞(어깨 선 × 척추 위)
    var l = an.GetBoneTransform(HumanBodyBones.LeftUpperArm).position; var r = an.GetBoneTransform(HumanBodyBones.RightUpperArm).position;
    var fwd = Vector3.Cross(r - l, an.GetBoneTransform(HumanBodyBones.Head).position - an.GetBoneTransform(HumanBodyBones.Hips).position); fwd.y = 0; fwd.Normalize();
    var camGo = new GameObject("ShotCam"); var cam = camGo.AddComponent<Camera>();
    cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.12f, 0.11f, 0.16f); cam.fieldOfView = 20; cam.nearClipPlane = 0.05f;
    var lightGo = new GameObject("ShotLight"); var lt = lightGo.AddComponent<Light>(); lt.type = LightType.Directional; lt.intensity = 1.2f;
    var rt = new RenderTexture(480, 720, 24); cam.targetTexture = rt;
    // 몸통·다리 중심으로(머리 위·발 아래는 잘려도 됨)
    var focus = new Vector3(b.center.x, zoom ? 0.52f : Mathf.Lerp(b.min.y, b.max.y, 0.42f), b.center.z);
    float dist = b.size.y * (zoom ? 1.0f : 2.3f);
    foreach (var (yaw, dir) in new[] { (0f, "front"), (90f, "side"), (180f, "back"), (-35f, "front3q") })
    {
        var v = Quaternion.Euler(0, yaw, 0) * fwd;
        cam.transform.position = focus + v * dist;
        cam.transform.LookAt(focus);
        lightGo.transform.rotation = Quaternion.LookRotation(-v + Vector3.down * 0.6f);
        cam.Render();
        var prev = RenderTexture.active; RenderTexture.active = rt;
        var t = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        RenderTexture.active = prev;
        if (grid)
            for (int k = zoom ? 40 : 15; k <= (zoom ? 64 : 45); k++)
            {
                float y = zoom ? k * 0.01f : k * 0.02f;
                int py = Mathf.RoundToInt(cam.WorldToScreenPoint(new Vector3(focus.x, y, focus.z)).y);
                if (py < 0 || py >= rt.height) continue;
                bool major = zoom ? k % 5 == 0 : k % 5 == 0;
                var col = major ? new Color(0, 1, 1) : new Color(0, 0.6f, 0.6f, 1);
                for (int x = 0; x < (major ? rt.width : 40); x++) t.SetPixel(x, py, col);
            }
        t.Apply();
        File.WriteAllBytes($"Reviews/outfit_parts/look_{c.Id}_{a[1]}_{a[2]}{(zoom ? "_zoom" : "")}_{dir}.png", t.EncodeToPNG()); Object.DestroyImmediate(t);
    }
    if (baked != null) OutfitTinter.Release(ref baked);
    log.AppendLine($"{c.Id} {look.Id}: 키 {b.size.y:0.00}, 엉덩이 {an.GetBoneTransform(HumanBodyBones.Hips).position.y:0.000}");
    cam.targetTexture = null; Object.DestroyImmediate(rt); Object.DestroyImmediate(camGo); Object.DestroyImmediate(lightGo); Object.DestroyImmediate(go); Object.DestroyImmediate(mat);
}
return log.ToString();
