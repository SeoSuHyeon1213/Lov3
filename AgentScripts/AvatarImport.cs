using System.Linq;
using UnityEditor;
using UnityEngine;
// Tripo FBX 임포트 설정: Humanoid(이 모델에서 아바타 생성), 머티리얼 임베드 사용, 애니메이션 없음, 읽기 전용 메시.
var path = "Assets/_Project/Resources/Avatars/lov3_dancer_v1.fbx";
AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
var mi = (ModelImporter)AssetImporter.GetAtPath(path);
var log = new System.Text.StringBuilder();
log.AppendLine($"기본: 스케일 {mi.globalScale}, 단위변환 {mi.useFileUnits}, 애니메이션 {mi.animationType}, 클립 {mi.clipAnimations.Length}/{mi.defaultClipAnimations.Length}, 머티리얼 {mi.materialImportMode}/{mi.materialLocation}");
mi.animationType = ModelImporterAnimationType.Human;
mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
mi.importAnimation = false;
mi.isReadable = false;
mi.importBlendShapes = false;
mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
mi.SaveAndReimport();
var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
log.AppendLine($"아바타: {(avatar ? $"{avatar.name} valid={avatar.isValid} human={avatar.isHuman}" : "없음")}");
var hd = mi.humanDescription;
log.AppendLine($"Human 매핑 {hd.human.Length}개: " + string.Join(", ", hd.human.Take(60).Select(h => $"{h.humanName}={h.boneName}")));
var rends = go.GetComponentsInChildren<Renderer>(true);
foreach (var r in rends)
{
    log.AppendLine($"렌더러 {r.name} ({r.GetType().Name}) bounds {r.bounds.size}");
    foreach (var m in r.sharedMaterials) log.AppendLine($"  머티리얼 {m?.name} 셰이더 {m?.shader?.name} 텍스처 {(m != null && m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap")?.name : m?.mainTexture?.name)}");
}
var smr = go.GetComponentInChildren<SkinnedMeshRenderer>();
if (smr) log.AppendLine($"메시 정점 {smr.sharedMesh.vertexCount}, 본 {smr.bones.Length}, 삼각형 {smr.sharedMesh.triangles.Length / 3}");
var texs = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Texture2D>().ToList();
log.AppendLine($"임베드 텍스처 {texs.Count}: " + string.Join(", ", texs.Select(t => $"{t.name} {t.width}x{t.height}")));
return log.ToString();
