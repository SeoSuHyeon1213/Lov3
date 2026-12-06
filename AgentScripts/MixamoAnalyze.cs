using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
// 세 클립을 AnimationClip.SampleAnimation으로 NOVA 리그에 리타게팅해 30fps로 샘플링: 근육 값·몸 위치·발/손/머리 위치(모델 기준)를 CSV로 남긴다(분석용, 에셋 변경 없음).
var outDir = System.Environment.GetEnvironmentVariable("TEMP") + "/claude/s/581916336072/scratchpad/mixamo";
System.IO.Directory.CreateDirectory(outDir);
var prefab = Resources.Load<GameObject>("Avatars/lov3_dancer_v1");
var go = Object.Instantiate(prefab);
var log = new System.Text.StringBuilder();
try {
    var an = go.GetComponent<Animator>();
    an.applyRootMotion = false;
    var hph = new HumanPoseHandler(an.avatar, go.transform);
    var pose = new HumanPose();
    HumanBodyBones[] bones = { HumanBodyBones.LeftToes, HumanBodyBones.RightToes, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.Head, HumanBodyBones.Hips };
    foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { "Assets/_Project/Animations/Mixamo" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
    {
        var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().First(c => !c.name.StartsWith("__preview"));
        var sb = new System.Text.StringBuilder();
        sb.Append("t,bx,by,bz");
        foreach (var b in bones) sb.Append($",{b}x,{b}y,{b}z");
        for (int i = 0; i < HumanTrait.MuscleCount; i++) sb.Append(",m" + i);
        sb.AppendLine();
        int n = Mathf.RoundToInt(clip.length * 30f);
        for (int f = 0; f <= n; f++)
        {
            double t = f / 30.0;
            clip.SampleAnimation(go, (float)t);
            hph.GetHumanPose(ref pose);
            sb.Append($"{t:F4},{pose.bodyPosition.x:F4},{pose.bodyPosition.y:F4},{pose.bodyPosition.z:F4}");
            foreach (var b in bones) { var p = go.transform.InverseTransformPoint(an.GetBoneTransform(b).position); sb.Append($",{p.x:F4},{p.y:F4},{p.z:F4}"); }
            foreach (var m in pose.muscles) sb.Append($",{m:F4}");
            sb.AppendLine();
        }
        var name = System.IO.Path.GetFileNameWithoutExtension(path).Replace("Ch42_nonPBR@", "").Replace(" ", "_");
        System.IO.File.WriteAllText($"{outDir}/{name}.csv", sb.ToString());
        log.AppendLine($"{name}: {n + 1} frames");
    }
    hph.Dispose();
} finally { Object.DestroyImmediate(go); }
return log.ToString();
