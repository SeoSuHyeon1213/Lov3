using System.Linq;
using UnityEditor;
using UnityEngine;
// RIO(lov3_dancer_v2, Tripo 리그 FBX — 2026-12-06 여성 모델로 교체) 임포트: NOVA와 같은 설정(Humanoid, 이 모델에서 아바타, 애니메이션 없음) +
// 추출한 색 텍스처로 URP Lit 머티리얼을 만들어 FBX 머티리얼을 다시 연결한다.
// 실행: unity command script eval --file AgentScripts/RioImport.cs
var log = new System.Text.StringBuilder();
const string dir = "Assets/_Project/Resources/Avatars/";
// 의상 마스크(R 상의·G 하의) 임포트 설정은 OutfitMaskBake.cs가 굽고 맞춘다(여기서 건드리지 않음).

var fbx = dir + "lov3_dancer_v2.fbx";
var texPath = dir + "lov3_dancer_v2_color.jpg";
var matPath = dir + "lov3_dancer_v2.mat";
AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceSynchronousImport);
var m = (ModelImporter)AssetImporter.GetAtPath(fbx);
m.animationType = ModelImporterAnimationType.Human;
m.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
m.importAnimation = false;
m.isReadable = false;
m.importBlendShapes = false;
m.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
m.materialLocation = ModelImporterMaterialLocation.InPrefab;
m.SaveAndReimport();

AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceSynchronousImport);
var ti = (TextureImporter)AssetImporter.GetAtPath(texPath);
ti.sRGBTexture = true; ti.mipmapEnabled = true; ti.maxTextureSize = 2048;
ti.textureCompression = TextureImporterCompression.Compressed;
var android = ti.GetPlatformTextureSettings("Android"); android.overridden = true; android.maxTextureSize = 1024; android.format = TextureImporterFormat.ASTC_6x6; ti.SetPlatformTextureSettings(android);
ti.SaveAndReimport();
var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, matPath); }
mat.SetTexture("_BaseMap", tex);
mat.SetColor("_BaseColor", Color.white);
mat.SetFloat("_Smoothness", 0.25f);
mat.SetFloat("_Metallic", 0f);
EditorUtility.SetDirty(mat);
foreach (var src in AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Material>())
    m.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), src.name), mat);
m.SaveAndReimport();
AssetDatabase.SaveAssets();

var go = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
var avatar = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Avatar>().FirstOrDefault();
log.AppendLine($"아바타: {(avatar ? $"{avatar.name} valid={avatar.isValid} human={avatar.isHuman}" : "없음")}");
var hd = m.humanDescription;
log.AppendLine($"Human 매핑 {hd.human.Length}개: " + string.Join(", ", hd.human.Select(h => $"{h.humanName}={h.boneName}")));
foreach (var r in go.GetComponentsInChildren<Renderer>(true))
{
    log.AppendLine($"렌더러 {r.name} ({r.GetType().Name}) bounds {r.bounds.size}");
    foreach (var sm in r.sharedMaterials) log.AppendLine($"  머티리얼 {sm?.name} / {sm?.shader?.name} / {(sm != null && sm.HasProperty("_BaseMap") ? sm.GetTexture("_BaseMap")?.name : null)}");
}
var smr = go.GetComponentInChildren<SkinnedMeshRenderer>();
if (smr) log.AppendLine($"메시 정점 {smr.sharedMesh.vertexCount}, 서브메시 {smr.sharedMesh.subMeshCount}, 본 {smr.bones.Length}, 삼각형 {smr.sharedMesh.triangles.Length / 3}, UV {smr.sharedMesh.uv.Length}");
var novaSmr = Resources.Load<GameObject>("Avatars/lov3_dancer_v1").GetComponentInChildren<SkinnedMeshRenderer>();
log.AppendLine($"NOVA 비교: 정점 {novaSmr.sharedMesh.vertexCount}, 삼각형 {novaSmr.sharedMesh.triangles.Length / 3}, 본 {novaSmr.bones.Length}");
return log.ToString();
