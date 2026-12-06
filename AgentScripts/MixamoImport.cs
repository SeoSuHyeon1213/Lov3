using System.Linq;
using UnityEditor;
using UnityEngine;
// Mixamo Hip Hop Dancing FBX 3개 임포트 설정만 바꾼다(FBX 파일 자체는 그대로): Humanoid(이 리그에서 아바타 생성),
// 루프, 루트 회전·높이·수평 위치를 모두 자세에 굽기(루트 모션 없음 → 발이 클립 그대로 바닥을 딛는다), 머티리얼·메시 없음.
var log = new System.Text.StringBuilder();
foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { "Assets/_Project/Animations/Mixamo" }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p))
{
    var mi = (ModelImporter)AssetImporter.GetAtPath(path);
    mi.animationType = ModelImporterAnimationType.Human;
    mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
    mi.materialImportMode = ModelImporterMaterialImportMode.None;
    mi.importAnimation = true;
    mi.resampleCurves = true;
    mi.animationCompression = ModelImporterAnimationCompression.Off; // 박 기준 샘플링 정확도(작은 클립)
    mi.SaveAndReimport();
    mi = (ModelImporter)AssetImporter.GetAtPath(path);
    var clips = mi.defaultClipAnimations;
    foreach (var c in clips)
    {
        c.loopTime = true;
        c.lockRootRotation = true; c.keepOriginalOrientation = true;
        c.lockRootHeightY = true; c.keepOriginalPositionY = true;
        c.lockRootPositionXZ = true; c.keepOriginalPositionXZ = true;
    }
    mi.clipAnimations = clips;
    mi.SaveAndReimport();
    var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
    var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().First(c => !c.name.StartsWith("__preview"));
    log.AppendLine($"{System.IO.Path.GetFileName(path)}: avatar valid={avatar?.isValid} human={avatar?.isHuman} map={mi.humanDescription.human.Length} clip={clip.name} human={clip.humanMotion} len={clip.length:F3} loop={clip.isLooping} avgSpeed={clip.averageSpeed} averageDuration={clip.averageDuration:F3}");
    var settings = AnimationUtility.GetAnimationClipSettings(clip);
    log.AppendLine($"   loopTime={settings.loopTime} bakeRot={settings.loopBlendOrientation} bakeY={settings.loopBlendPositionY} bakeXZ={settings.loopBlendPositionXZ}");
    log.AppendLine("   takes: " + mi.importedTakeInfos.Length);
}
return log.ToString();
