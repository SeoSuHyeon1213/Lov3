using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Rhythm.Core;
using Rhythm.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>
    /// NOVA 클립 춤: 사용자 제공 Mixamo Hip Hop Dancing FBX(Humanoid)를 NOVA 리그에 리타게팅해 곡 박으로 샘플링한다.
    /// 클립 선택(도입 = 작은 동작, 후렴 = 큰 동작), 박 → 자세가 순수 함수인지(일시정지·되감기·재도전 일관성), 접지·무대 안,
    /// 클립 누락 시 기존 코드 춤, 고스트 인스턴스 머티리얼만 어둡게(원본 에셋 그대로).
    /// </summary>
    public class NovaDanceTests
    {
        const string MixamoDir = "Assets/_Project/Animations/Mixamo/";

        GameObject go;
        GhostAvatarView view;
        Color ambient; UnityEngine.Rendering.AmbientMode ambientMode;

        [SetUp]
        public void SetUp() { ambient = RenderSettings.ambientLight; ambientMode = RenderSettings.ambientMode; }

        [TearDown]
        public void TearDown()
        {
            GhostAvatarView.DanceSetSource = null;
            if (view != null) view.Release();
            if (go != null) Object.DestroyImmediate(go);
            RenderSettings.ambientLight = ambient; RenderSettings.ambientMode = ambientMode;
        }

        GhostAvatarView Build()
        {
            go = new GameObject("NovaDanceTest");
            view = go.AddComponent<GhostAvatarView>();
            view.Build(null);
            if (!view.HasModel) Assert.Ignore("아바타 모델 없음(실루엣 대체 경로)");
            return view;
        }

        static Vector3 Bone(GhostAvatarView v, HumanBodyBones b)
            => v.transform.InverseTransformPoint(v.GetComponentInChildren<Animator>().GetBoneTransform(b).position);

        [Test]
        public void DanceSet_UsesTwoDifferentUserMixamoClips_AsHumanoid()
        {
            var set = Resources.Load<NovaDanceSet>(NovaDanceSet.Resource);
            Assert.IsNotNull(set, "Resources/Avatars/lov3_dance_set");
            Assert.IsTrue(set.Valid);
            Assert.AreNotSame(set.intro.clip, set.chorus.clip);
            foreach (var m in new[] { set.intro, set.chorus })
            {
                string path = AssetDatabase.GetAssetPath(m.clip);
                StringAssert.StartsWith(MixamoDir, path, "사용자 제공 FBX의 클립을 참조(복사본 아님)");
                Assert.AreEqual(MixamoDir + m.source, path);
                var imp = (ModelImporter)AssetImporter.GetAtPath(path);
                Assert.AreEqual(ModelImporterAnimationType.Human, imp.animationType);
                var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().First();
                Assert.IsTrue(avatar.isValid && avatar.isHuman);
                var st = AnimationUtility.GetAnimationClipSettings(m.clip);
                Assert.IsTrue(st.loopTime);
                Assert.IsTrue(st.loopBlendOrientation && st.loopBlendPositionY && st.loopBlendPositionXZ, "루트 모션 없이 자세에 굽기");
                Assert.That(m.SecondsPerBeat, Is.InRange(0.5, 0.7), "힙합 박(85~120 BPM)");
            }
            Assert.AreEqual(8, set.chorus.beats, "후렴: 8박 루프");
        }

        [Test]
        public void BakedDance_IsAPureFunctionOfBeat_AndWraps()
        {
            var m = new[] { new[] { 0f }, new[] { 1f }, new[] { 2f }, new[] { 3f }, new[] { 0f } }; // 4프레임 + 끝(= 처음)
            var b = Enumerable.Range(0, 5).Select(i => new Vector3(i, 0, 0)).ToArray();
            var r = Enumerable.Repeat(Quaternion.identity, 5).ToArray();
            var d = new BakedDance("t", 4 / BakedDance.Fps, 2, 0, m, b, r);
            Assert.AreEqual(5, BakedDance.FramesFor(d.Length));
            Assert.AreEqual(d.ClipTime(0.5), d.ClipTime(2.5), 1e-9, "Beats마다 반복");
            Assert.AreEqual(d.ClipTime(-1.5), d.ClipTime(0.5), 1e-9, "음수 박도 같은 루프");
            var o = new float[1];
            d.Sample(0.5, o, out _, out _);
            Assert.AreEqual(1f, o[0], 1e-4f, "박 0.5 = 1프레임");
            d.Sample(0.75, o, out var bp, out _);
            Assert.AreEqual(1.5f, o[0], 1e-4f, "프레임 사이 선형 보간");
            Assert.AreEqual(1.5f, bp.x, 1e-4f);

            // 곡 박 간격: 재생 속도가 1배에 가까운 쪽(150 BPM은 2박에 하나, 나머지는 1박에 하나)
            Assert.AreEqual(2, BakedDance.SongBeatsPerClipBeat(150, 0.5917));
            Assert.AreEqual(1, BakedDance.SongBeatsPerClipBeat(123.29, 0.5917));
            Assert.AreEqual(1, BakedDance.SongBeatsPerClipBeat(130.12, 0.6189));
            Assert.AreEqual(1, BakedDance.SongBeatsPerClipBeat(92.31, 0.6189));
            foreach (var bpm in new[] { 92.31, 123.29, 130.12, 150.0 })
                foreach (var spb in new[] { 0.5917, 0.6189 })
                    Assert.That(BakedDance.PlaybackRate(bpm, spb), Is.InRange(0.7, 1.45), $"{bpm} BPM: 너무 느리거나 빠르지 않게");
        }

        [Test]
        public void NovaClipPose_DependsOnlyOnSongBeat_NotOnHistory()
        {
            var v = Build();
            Assert.IsTrue(v.UsesClips, "춤 세트가 있으면 클립 춤");
            v.SetTempo(150);
            Assert.AreEqual(2, v.ChorusStride);
            // 같은 박·같은 비율 → 같은 자세(앞에 어떤 박을 거쳤든: 일시정지·되감기·재도전)
            foreach (var (beat, move) in new[] { (12.3, 0f), (40.75, 1f), (33.1, 0.4f) })
            {
                v.SetHitAge(10); v.Tick(beat, 1f, 1f, move);
                var a = Bone(v, HumanBodyBones.RightHand);
                v.Tick(beat + 17.2, 1f, 1f, 1f - move);
                v.Tick(beat - 3.9, 1f, 1f, 0.5f);
                v.SetHitAge(10); v.Tick(beat, 1f, 1f, move);
                Assert.Less(Vector3.Distance(a, Bone(v, HumanBodyBones.RightHand)), 1e-4f, $"박 {beat}");
            }
            // 고스트 강조도 곡 시각(판정 뒤 지난 시간)으로 정해진다
            v.SetHitAge(0.05); v.Tick(20, 1f, 1f, 1f); var h1 = Bone(v, HumanBodyBones.Head);
            v.SetHitAge(5); v.Tick(20, 1f, 1f, 1f); var h0 = Bone(v, HumanBodyBones.Head);
            v.SetHitAge(0.05); v.Tick(20, 1f, 1f, 1f);
            Assert.Less(Vector3.Distance(h1, Bone(v, HumanBodyBones.Head)), 1e-4f);
            Assert.Greater(Vector3.Distance(h1, h0), 1e-3f, "강조가 보인다");
            Assert.AreEqual(1f, v.ChorusMoveWeight, 1e-6f, "마지막 Tick 기준");
            v.Tick(20, 1f, 1f);
            Assert.AreEqual(0f, v.ChorusMoveWeight, "비율을 안 주면(카운트다운·종료 연출) 작은 동작");
        }

        [Test]
        public void IntroIsSmall_ChorusIsBig_BothGrounded_AndOnStage([Values(92.31, 123.29, 130.12, 150.0)] double bpm)
        {
            var v = Build();
            v.SetTempo(bpm);
            Assert.IsTrue(v.InsideStage, $"두 클립 전체 자세가 무대 안: {v.PoseSweepBounds}");
            var sweep = v.PoseSweepBounds;
            sweep.Expand(new Vector3(0, 0.1f, 0)); // 경계 아래끝은 바닥으로 자른다: 발끝 뼈(ToesEnd)가 바닥 밑 몇 cm로 내려가는 것은 기존 춤과 같다
            float Speed(float move)
            {
                float path = 0; Vector3? prev = null;
                for (int i = 0; i <= 320; i++)
                {
                    v.SetHitAge(10);
                    v.Tick(i * 0.1, 1f, 1f, move);
                    Assert.Less(Mathf.Abs(v.FootGap), 0.01f, "발 접지");
                    // 모든 스킨 뼈가 무대 배치에 쓴 루프 경계(InsideStage로 검사) 안: 템포가 달라도 경계가 클립 동작 전체를 덮는다
                    foreach (var bone in v.GetComponentInChildren<SkinnedMeshRenderer>().bones)
                        if (bone != null) Assert.IsTrue(sweep.Contains(new Vector3(bone.position.x, bone.position.y, sweep.center.z)), $"{bone.name} {bone.position} 박 {i * 0.1}");
                    var p = Bone(v, HumanBodyBones.RightHand) + Bone(v, HumanBodyBones.LeftHand) + Bone(v, HumanBodyBones.LeftToes) + Bone(v, HumanBodyBones.RightToes);
                    if (prev != null) path += Vector3.Distance(p, prev.Value);
                    prev = p;
                }
                return path / (32 * 60f / (float)bpm); // 초당
            }
            float small = Speed(0f), big = Speed(1f);
            Assert.Greater(big, small * 1.8f, $"후렴 동작이 도입보다 확실히 크다({small:0.00} vs {big:0.00})");
        }

        [Test]
        public void ClipDance_ShoeSoleStaysOnTheStageFloor()
        {
            // 뼈 접지(FootGap)만이 아니라 실제 메시: 가장 낮은 정점이 무대 바닥 ±0.05(월드) 안. 발끝으로 서기·발끝 들기 포함.
            var v = Build();
            v.gameObject.SetActive(true);
            v.SetTempo(150);
            var smr = v.GetComponentInChildren<SkinnedMeshRenderer>();
            var mesh = new Mesh();
            try
            {
                foreach (var move in new[] { 0f, 1f })
                    for (int i = 0; i < 24; i++)
                    {
                        double beat = i * 0.65 + 0.1;
                        v.SetHitAge(10); v.Tick(beat, 1f, 1f, move);
                        smr.BakeMesh(mesh, true);
                        float lo = float.MaxValue;
                        foreach (var p in mesh.vertices) lo = Mathf.Min(lo, smr.transform.TransformPoint(p).y);
                        Assert.AreEqual(GhostAvatarView.FloorY, lo, 0.05f, $"동작 {move} 박 {beat}: 신발 밑창이 바닥에(뜨거나 파묻히지 않게)");
                    }
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void MissingClips_KeepTheOriginalCodeDance()
        {
            GhostAvatarView.DanceSetSource = () => null;
            var v = Build();
            Assert.IsFalse(v.UsesClips);
            Assert.IsTrue(v.InsideStage);
            // 기존 8박 루프: 5~8박은 양팔 펌프(손이 1~4박보다 높다)
            v.Tick(1.5, 1f, 1f); float lowArms = Bone(v, HumanBodyBones.RightHand).y;
            v.Tick(4.6, 1f, 1f); float pumpArms = Bone(v, HumanBodyBones.RightHand).y;
            Assert.Greater(pumpArms, lowArms);
            Assert.Less(Mathf.Abs(v.FootGap), 0.01f);

            // 클립이 비거나 Humanoid가 아니어도 같은 대체
            var broken = ScriptableObject.CreateInstance<NovaDanceSet>();
            try
            {
                broken.intro = Resources.Load<NovaDanceSet>(NovaDanceSet.Resource).intro;
                GhostAvatarView.DanceSetSource = () => broken;
                view.Release(); Object.DestroyImmediate(go);
                Assert.IsFalse(Build().UsesClips, "후렴 클립 누락");
            }
            finally { Object.DestroyImmediate(broken); }
        }

        [Test]
        public void Ghost_ReusesNovaModel_DarkensOnlyItsInstanceMaterial()
        {
            var prefab = Resources.Load<GameObject>(GhostAvatarView.ModelResource);
            var original = prefab.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial;
            var before = original.HasProperty("_BaseColor") ? original.GetColor("_BaseColor") : original.color;
            var v = Build();
            var inst = v.InstanceMaterial;
            Assert.AreNotSame(original, inst, "인스턴스 머티리얼");
            Assert.IsFalse(AssetDatabase.Contains(inst), "에셋으로 저장하지 않는다");
            Assert.AreEqual(before, original.HasProperty("_BaseColor") ? original.GetColor("_BaseColor") : original.color, "원본 에셋 색 그대로");
            Assert.AreSame(original.shader, inst.shader);
            if (inst.HasProperty("_BaseMap")) Assert.AreSame(original.GetTexture("_BaseMap"), inst.GetTexture("_BaseMap"), "같은 텍스처");
            var c = inst.HasProperty("_BaseColor") ? inst.GetColor("_BaseColor") : inst.color;
            Assert.Less(Mathf.Abs(GhostAvatarView.GhostTint.r - c.r) + Mathf.Abs(GhostAvatarView.GhostTint.g - c.g) + Mathf.Abs(GhostAvatarView.GhostTint.b - c.b), 1e-3f);
            Assert.Less(c.maxColorComponent, before.maxColorComponent, "어둡게");
            Assert.Greater(c.maxColorComponent, 0.5f, "너무 어둡게 하지 않아 윤곽(테두리 빛)이 남는다");
            // 같은 NOVA 모델·리그
            var smr = v.GetComponentInChildren<SkinnedMeshRenderer>();
            Assert.AreSame(prefab.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh, smr.sharedMesh);
            Assert.AreSame(prefab.GetComponent<Animator>().avatar, v.GetComponentInChildren<Animator>().avatar);
            Assert.IsNull(v.GetComponentInChildren<Animator>().runtimeAnimatorController, "컨트롤러 없이 근육 값 한 곳에서만 자세를 쓴다");
        }

        [Test]
        public void GhostRun_LastEvent_IsAPureFunctionOfSongTime()
        {
            var chart = new Chart(new List<TapNote> { new TapNote(1.0, 0), new TapNote(2.0, 0), new TapNote(3.0, 0) });
            var rec = new GhostRecord { name = "t", grades = new[] { (int)Grade.Perfect, (int)Grade.Miss, (int)Grade.Good }, deltas = new[] { 0.01f, 0f, -0.05f } };
            var run = new GhostRun(rec, chart);
            Assert.AreEqual(double.NegativeInfinity, run.LastEventAtOrBefore(0.5));
            Assert.AreEqual(1.01, run.LastEventAtOrBefore(1.5), 1e-6);
            Assert.AreEqual(2.95, run.LastEventAtOrBefore(2.96), 1e-6);
            Assert.AreEqual(run.LastEventAtOrBefore(2.96), run.LastEventAtOrBefore(run.LastEventAtOrBefore(2.96)), "판정 시각 자체 포함");
            run.Advance(10); // 상태와 무관
            Assert.AreEqual(1.01, run.LastEventAtOrBefore(1.5), 1e-6);
        }
    }
}
