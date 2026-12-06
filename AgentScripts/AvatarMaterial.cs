using System.Linq;
using UnityEditor;
using UnityEngine;
// FBX에 임베드된 색 텍스처(추출한 jpg)를 URP Lit 머티리얼로 만들고 FBX 머티리얼을 그것으로 다시 연결한다.
var fbx = "Assets/_Project/Resources/Avatars/lov3_dancer_v1.fbx";
var texPath = "Assets/_Project/Resources/Avatars/lov3_dancer_v1_color.jpg";
var matPath = "Assets/_Project/Resources/Avatars/lov3_dancer_v1.mat";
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
var mi = (ModelImporter)AssetImporter.GetAtPath(fbx);
var src = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<Material>().First();
mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), src.name), mat);
mi.SaveAndReimport();
AssetDatabase.SaveAssets();
var go = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
var r = go.GetComponentInChildren<SkinnedMeshRenderer>();
return $"텍스처 {tex.width}x{tex.height}, 머티리얼 {r.sharedMaterial.name} / {r.sharedMaterial.shader.name} / {r.sharedMaterial.GetTexture("_BaseMap")?.name}";
