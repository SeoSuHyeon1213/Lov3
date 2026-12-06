using System.Linq;
using NUnit.Framework;
using Rhythm.Gameplay;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>
    /// 플레이어 캐릭터·의상 색: 저장·복원, 에셋 없는 캐릭터 대체, 고스트 NOVA 고정, 의상만 색 바꾸기(원본 에셋 그대로).
    /// </summary>
    public class PlayerLookTests
    {
        System.Collections.Generic.Dictionary<string, string> saved;
        GameObject go;
        GhostAvatarView view;
        Color ambient; UnityEngine.Rendering.AmbientMode ambientMode;

        [SetUp]
        public void SetUp()
        {
            saved = new System.Collections.Generic.Dictionary<string, string>();
            foreach (var k in PlayerLook.AllKeys()) saved[k] = PlayerPrefs.HasKey(k) ? PlayerPrefs.GetString(k) : null;
            PlayerLook.Clear();
            ambient = RenderSettings.ambientLight; ambientMode = RenderSettings.ambientMode;
        }

        [TearDown]
        public void TearDown()
        {
            PlayerLook.AvailabilityOverride = null;
            if (view != null) view.Release();
            if (go != null) Object.DestroyImmediate(go);
            PlayerLook.Clear();
            foreach (var kv in saved) if (kv.Value != null) PlayerPrefs.SetString(kv.Key, kv.Value);
            PlayerPrefs.Save();
            RenderSettings.ambientLight = ambient; RenderSettings.ambientMode = ambientMode;
        }

        [Test]
        public void Catalog_HasNovaAndRio_AndThreeToFourOutfitsIncludingOriginal()
        {
            Assert.IsNotNull(PlayerLook.Find("nova"));
            Assert.IsNotNull(PlayerLook.Find("rio"));
            Assert.AreEqual(GhostAvatarView.ModelResource, PlayerLook.Default.ModelResource, "기본 캐릭터 = 고스트와 같은 NOVA 모델");
            Assert.That(PlayerLook.Outfits.Length, Is.InRange(3, 4));
            Assert.IsTrue(PlayerLook.Outfits[0].Original, "첫 칸 = 기본(원본)");
        }

        [Test]
        public void Defaults_AreNovaOriginal_WhenNothingSaved()
        {
            Assert.AreEqual("nova", PlayerLook.Character.Id);
            Assert.IsTrue(PlayerLook.Outfit.Original);
        }

        [Test]
        public void Selection_PersistsPerCharacter_AndRestoresFromPlayerPrefs()
        {
            PlayerLook.AvailabilityOverride = _ => true;
            var rio = PlayerLook.Find("rio");
            var nova = PlayerLook.Find("nova");
            PlayerLook.Character = rio;
            PlayerLook.SetOutfit(rio, PlayerLook.FindOutfit("cobalt"));
            PlayerLook.SetOutfit(nova, PlayerLook.FindOutfit("crimson"));
            // 재실행 = PlayerPrefs에서 다시 읽기
            Assert.AreEqual("rio", PlayerPrefs.GetString(PlayerLook.CharacterKey));
            Assert.AreEqual("rio", PlayerLook.Character.Id);
            Assert.AreEqual("cobalt", PlayerLook.Outfit.Id);
            Assert.AreEqual("crimson", PlayerLook.OutfitOf(nova).Id, "의상 색은 캐릭터마다 따로");
            Assert.AreEqual("RIO · 코발트", PlayerLook.Summary);
        }

        [Test]
        public void UnknownOrUnavailable_FallBackToNovaOriginal()
        {
            PlayerPrefs.SetString(PlayerLook.CharacterKey, "nobody");
            PlayerPrefs.SetString(PlayerLook.OutfitKeyPrefix + "nova", "rainbow");
            Assert.AreEqual("nova", PlayerLook.Character.Id);
            Assert.IsTrue(PlayerLook.Outfit.Original);

            PlayerLook.AvailabilityOverride = c => c.Id != "rio"; // RIO 에셋 없음
            PlayerPrefs.SetString(PlayerLook.CharacterKey, "rio");
            Assert.AreEqual("nova", PlayerLook.Character.Id, "에셋 없는 캐릭터는 NOVA로 읽는다");
            PlayerLook.Character = PlayerLook.Find("rio");
            Assert.AreEqual("rio", PlayerPrefs.GetString(PlayerLook.CharacterKey), "없는 캐릭터로는 저장을 바꾸지 않는다");
        }

        [Test]
        public void TopAndBottom_AreIndependentPerCharacter_AndLegacySingleColorSeedsBoth()
        {
            PlayerLook.AvailabilityOverride = _ => true;
            var rio = PlayerLook.Find("rio"); var nova = PlayerLook.Find("nova");
            // 예전 단일 색 저장값만 있으면 상의·하의 초기값 둘 다 그 색
            PlayerPrefs.SetString(PlayerLook.OutfitKeyPrefix + "rio", "gold");
            Assert.AreEqual("gold", PlayerLook.OutfitOf(rio).Top.Id);
            Assert.AreEqual("gold", PlayerLook.OutfitOf(rio).Bottom.Id);
            // 하의만 바꾸면 상의는 예전 값(골드)으로 굳고 하의만 코발트
            PlayerLook.SetOutfit(rio, OutfitPart.Bottom, PlayerLook.FindOutfit("cobalt"));
            Assert.AreEqual("gold", PlayerLook.OutfitOf(rio).Top.Id);
            Assert.AreEqual("cobalt", PlayerLook.OutfitOf(rio).Bottom.Id);
            Assert.AreEqual("gold/cobalt", PlayerLook.OutfitOf(rio).Id);
            // 예전 값을 바꿔도 부위 값이 우선
            PlayerPrefs.SetString(PlayerLook.OutfitKeyPrefix + "rio", "crimson");
            Assert.AreEqual("gold", PlayerLook.OutfitOf(rio).Top.Id);
            // 캐릭터마다 따로
            PlayerLook.SetOutfit(nova, OutfitPart.Top, PlayerLook.FindOutfit("crimson"));
            Assert.AreEqual("crimson", PlayerLook.OutfitOf(nova).Top.Id);
            Assert.IsTrue(PlayerLook.OutfitOf(nova).Bottom.Original);
            Assert.AreEqual("cobalt", PlayerLook.OutfitOf(rio).Bottom.Id);
            PlayerLook.Character = rio;
            Assert.AreEqual("RIO · 골드·코발트", PlayerLook.Summary);
        }

        [Test]
        public void PlayerTopOnly_BakesTexture_GhostStaysOriginal()
        {
            var look = new OutfitLook(PlayerLook.FindOutfit("cobalt"), PlayerLook.FindOutfit(PlayerLook.OriginalOutfit));
            var v = Build(false, PlayerLook.Default, look);
            Assert.IsNotNull(v.OutfitTexture, "한 부위만 바꿔도 굽는다");
            Assert.AreEqual("cobalt/original", v.Outfit.Id);
        }

        GhostAvatarView Build(bool ghost, CharacterDef c, OutfitLook? o)
        {
            go = new GameObject("PlayerLookTest");
            view = go.AddComponent<GhostAvatarView>();
            view.Build(null, ghost, c, o);
            if (!view.HasModel) Assert.Ignore("아바타 모델 없음(실루엣 대체 경로)");
            return view;
        }

        [Test]
        public void Ghost_IsAlwaysOriginalNova_RegardlessOfPlayerChoice()
        {
            var v = Build(true, PlayerLook.Find("rio"), PlayerLook.FindOutfit("gold"));
            Assert.AreEqual("nova", v.Character.Id);
            Assert.IsTrue(v.Outfit.Original);
            Assert.IsNull(v.OutfitTexture);
            Assert.AreEqual("GhostModel", v.GetComponentInChildren<Animator>().name);
        }

        [Test]
        public void PlayerOutfit_BakesIntoInstanceMaterialOnly_AndOriginalRestores()
        {
            var v = Build(false, PlayerLook.Default, PlayerLook.FindOutfit("crimson"));
            var asset = Resources.Load<GameObject>(GhostAvatarView.ModelResource).GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial;
            var originalMap = asset.GetTexture("_BaseMap");
            Assert.AreNotSame(asset, v.InstanceMaterial, "인스턴스 머티리얼");
            Assert.IsNotNull(v.OutfitTexture, "의상 색 텍스처를 구웠다(마스크·셰이더 있음)");
            Assert.AreEqual("crimson", v.Outfit.Id);
            Assert.AreSame(v.OutfitTexture, v.InstanceMaterial.GetTexture("_BaseMap"));
            Assert.AreSame(originalMap, asset.GetTexture("_BaseMap"), "원본 머티리얼 에셋은 그대로");

            v.SetOutfit(PlayerLook.FindOutfit(PlayerLook.OriginalOutfit));
            Assert.IsNull(v.OutfitTexture);
            Assert.AreSame(originalMap, v.InstanceMaterial.GetTexture("_BaseMap"), "기본 = 원본 텍스처");
        }

        [Test]
        public void OutfitMask_KeepsSkinHairAndEyesUntouched()
        {
            // 마스크(흰 = 의상)가 원본 색 텍스처의 피부(주황)·NOVA 머리(선명한 보라)에서 0에 가까운지: 같은 UV 표본으로 확인
            foreach (var c in PlayerLook.Characters)
            {
                var mask = Resources.Load<Texture2D>(c.MaskResource);
                if (mask == null) { if (c == PlayerLook.Default) Assert.Fail($"{c.MaskResource} 없음"); continue; }
                Assert.That(mask.width, Is.GreaterThanOrEqualTo(512));
                var rt = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var srcRt = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var model = Resources.Load<GameObject>(c.ModelResource);
                var src = OutfitTinter.BaseMapOf(model.GetComponentInChildren<SkinnedMeshRenderer>().sharedMaterial);
                Graphics.Blit(mask, rt);
                Graphics.Blit(src, srcRt);
                var m = Read(rt); var s = Read(srcRt);
                RenderTexture.ReleaseTemporary(rt); RenderTexture.ReleaseTemporary(srcRt);
                int skin = 0, skinMasked = 0, outfit = 0, overlap = 0;
                for (int i = 0; i < s.Length; i++)
                {
                    Color.RGBToHSV(s[i], out float h, out float sat, out float val);
                    bool isSkin = (h < 40f / 360f || h > 345f / 360f) && sat > 0.35f && val > 0.45f;
                    if (isSkin) { skin++; if (m[i].r + m[i].g > 0.5f) skinMasked++; }
                    if (m[i].r + m[i].g > 0.5f) outfit++;
                    if (m[i].r > 0.2f && m[i].g > 0.2f) overlap++;
                }
                Assert.That(outfit / (float)s.Length, Is.InRange(0.2f, 0.7f), $"{c.Id}: 의상 비율");
                Assert.That(skinMasked / (float)Mathf.Max(1, skin), Is.LessThan(0.05f), $"{c.Id}: 피부 텍셀이 의상 마스크에 들어가지 않는다");
                Assert.That(overlap / (float)Mathf.Max(1, outfit), Is.LessThan(0.02f), $"{c.Id}: 상의(R)·하의(G) 채널이 겹치지 않는다");
                Assert.That(m.Count(x => x.r > 0.5f), Is.GreaterThan(s.Length / 20), $"{c.Id}: 상의 채널");
                Assert.That(m.Count(x => x.g > 0.5f), Is.GreaterThan(s.Length / 20), $"{c.Id}: 하의 채널");
            }
        }

        /// <summary>
        /// 상의/하의 경계가 실제 옷 밑단을 따르는지(뼈 가중치 경계 회귀 방지): 묶기 자세에서 재킷·이너 밑단보다 위에 있는 의상 정점은
        /// 하의(G) 채널에 들어가면 안 되고, 바지(밑단보다 충분히 아래, 무릎 위) 정점은 상의(R) 채널에 들어가면 안 된다.
        /// 높이는 모델별로 잰 옷 경계(AgentScripts/OutfitMaskBake.cs: NOVA 이너 밑단 0.468, RIO 재킷 시보리 아래 끝 0.476)에서 ±0.03.
        /// RIO는 열린 재킷 앞 가운데 틈(|좌우| < 0.056, y < 0.517)으로 보이는 벨트가 하의라 위쪽 표본에서 뺀다.
        /// </summary>
        [TestCase("nova", 0.468f, 0f, 0f)]
        [TestCase("rio", 0.476f, 0.056f, 0.517f)]
        public void OutfitMask_TopBottomSplit_FollowsGarmentHem(string id, float hemY, float beltHalf, float beltTop)
        {
            var c = PlayerLook.Find(id);
            var mask = Resources.Load<Texture2D>(c.MaskResource);
            var model = Resources.Load<GameObject>(c.ModelResource);
            if (mask == null || model == null) Assert.Ignore($"{id} 에셋 없음");
            var inst = Object.Instantiate(model);
            try
            {
                var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>();
                var an = inst.GetComponentInChildren<Animator>();
                float knee = an.GetBoneTransform(HumanBodyBones.LeftLowerLeg).position.y;
                var hips = an.GetBoneTransform(HumanBodyBones.Hips).position;
                var fwd = Vector3.Cross(an.GetBoneTransform(HumanBodyBones.RightUpperArm).position - an.GetBoneTransform(HumanBodyBones.LeftUpperArm).position,
                                        an.GetBoneTransform(HumanBodyBones.Head).position - hips);
                fwd.y = 0; fwd.Normalize();
                var side = Vector3.Cross(Vector3.up, fwd);
                var rt = RenderTexture.GetTemporary(mask.width, mask.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                Graphics.Blit(mask, rt);
                var m = Read(rt); RenderTexture.ReleaseTemporary(rt);
                Color At(Vector2 uv) => m[Mathf.Clamp((int)(uv.y * mask.height), 0, mask.height - 1) * mask.width + Mathf.Clamp((int)(uv.x * mask.width), 0, mask.width - 1)];
                var mesh = smr.sharedMesh; var verts = mesh.vertices; var uvs = mesh.uv;
                int upper = 0, upperWrong = 0, lower = 0, lowerWrong = 0;
                for (int v = 0; v < verts.Length; v++)
                {
                    var wp = smr.transform.TransformPoint(verts[v]);
                    float y = wp.y;
                    if (y < beltTop && Mathf.Abs(Vector3.Dot(wp - hips, side)) < beltHalf && Vector3.Dot(wp - hips, fwd) > 0) continue; // 앞 벨트 틈
                    var px = At(uvs[v]);
                    if (px.r + px.g < 0.5f) continue; // 의상 아님(피부·머리·신발·트림)
                    if (y > hemY + 0.03f) { upper++; if (px.g > 0.5f) upperWrong++; }
                    else if (y < hemY - 0.03f && y > knee) { lower++; if (px.r > 0.5f) lowerWrong++; }
                }
                Assert.That(upper, Is.GreaterThan(500), $"{id}: 위쪽 의상 정점");
                Assert.That(lower, Is.GreaterThan(200), $"{id}: 아래쪽 의상 정점");
                Assert.That(upperWrong / (float)upper, Is.LessThan(0.01f), $"{id}: 재킷·이너(밑단 위)가 하의 색에 들어감 {upperWrong}/{upper}");
                Assert.That(lowerWrong / (float)lower, Is.LessThan(0.01f), $"{id}: 바지(밑단 아래)가 상의 색에 들어감 {lowerWrong}/{lower}");
            }
            finally { Object.DestroyImmediate(inst); }
        }

        static Color[] Read(RenderTexture rt)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, rt.sRGB == false);
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            var px = t.GetPixels();
            Object.DestroyImmediate(t);
            return px;
        }
    }
}
