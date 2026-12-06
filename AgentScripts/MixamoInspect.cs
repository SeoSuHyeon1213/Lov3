using System.Linq;
using UnityEditor;
using UnityEngine;
// Mixamo Hip Hop Dancing FBX 3개 검사(읽기 전용): 클립·길이·프레임·본·메시·커브 지문.
var log = new System.Text.StringBuilder();
foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { "Assets/_Project/Animations/Mixamo" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
{
    var mi = (ModelImporter)AssetImporter.GetAtPath(path);
    var all = AssetDatabase.LoadAllAssetsAtPath(path);
    var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
    log.AppendLine($"== {System.IO.Path.GetFileName(path)}  type={mi.animationType} setup={mi.avatarSetup} size={new System.IO.FileInfo(path).Length}");
    log.AppendLine($"  file fps? defaultClips={mi.defaultClipAnimations.Length} " + string.Join("; ", mi.defaultClipAnimations.Select(c => $"{c.name} take={c.takeName} {c.firstFrame}-{c.lastFrame}")));
    foreach (var clip in all.OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview")))
    {
        var b = AnimationUtility.GetCurveBindings(clip);
        float sum = 0; int keys = 0;
        foreach (var bd in b) { var cv = AnimationUtility.GetEditorCurve(clip, bd); keys += cv.length; for (int i = 0; i < cv.length; i += 7) sum += cv[i].value * (i % 13 + 1); }
        log.AppendLine($"  clip {clip.name} len={clip.length:F3}s fr={clip.frameRate} curves={b.Length} keys={keys} human={clip.humanMotion} loop={clip.isLooping} sig={sum:F3}");
        var hips = b.Where(x => x.path.EndsWith("Hips") && x.propertyName.StartsWith("m_LocalPosition")).ToArray();
        foreach (var h in hips) { var cv = AnimationUtility.GetEditorCurve(clip, h); log.AppendLine($"    {h.path}.{h.propertyName} first={cv[0].value:F2} last={cv[cv.length-1].value:F2} min={cv.keys.Min(k=>k.value):F2} max={cv.keys.Max(k=>k.value):F2}"); }
    }
    var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
    log.AppendLine($"  meshes {smrs.Length}: " + string.Join(", ", smrs.Select(s => $"{s.name} v{s.sharedMesh?.vertexCount}")));
    log.AppendLine($"  transforms {go.GetComponentsInChildren<Transform>(true).Length}, root children: " + string.Join(",", go.transform.Cast<Transform>().Select(t => t.name)));
}
return log.ToString();
