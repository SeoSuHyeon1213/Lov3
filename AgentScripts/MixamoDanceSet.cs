using System.Linq;
using UnityEditor;
using UnityEngine;
using Rhythm.Gameplay;
// NOVA 춤 세트 에셋(Resources/Avatars/lov3_dance_set.asset): 사용자 제공 Mixamo FBX의 클립을 참조만 한다(FBX 복사·수정 없음).
// 박 정보는 MixamoAnalyze 샘플(NOVA 리타게팅 30fps)에서 골반 최저점으로 맞춘 값.
AnimationClip Clip(string file) => AssetDatabase.LoadAllAssetsAtPath("Assets/_Project/Animations/Mixamo/" + file).OfType<AnimationClip>().First(c => !c.name.StartsWith("__preview"));
var path = "Assets/_Project/Resources/Avatars/lov3_dance_set.asset";
var set = AssetDatabase.LoadAssetAtPath<NovaDanceSet>(path);
bool created = set == null;
if (created) set = ScriptableObject.CreateInstance<NovaDanceSet>();
set.intro = new NovaDanceSet.Move { clip = Clip("Ch42_nonPBR@Hip Hop Dancing (2).fbx"), beats = 30, phase = 0.2025f, source = "Ch42_nonPBR@Hip Hop Dancing (2).fbx" };
set.chorus = new NovaDanceSet.Move { clip = Clip("Ch42_nonPBR@Hip Hop Dancing (1).fbx"), beats = 8, phase = 0.2825f, source = "Ch42_nonPBR@Hip Hop Dancing (1).fbx" };
if (created) AssetDatabase.CreateAsset(set, path); else EditorUtility.SetDirty(set);
AssetDatabase.SaveAssets();
return $"{(created ? "생성" : "갱신")} {path}: intro {set.intro.clip.name} {set.intro.beats}박 {set.intro.SecondsPerBeat:F4}s, chorus {set.chorus.clip.name} {set.chorus.beats}박 {set.chorus.SecondsPerBeat:F4}s, valid {set.Valid}";
