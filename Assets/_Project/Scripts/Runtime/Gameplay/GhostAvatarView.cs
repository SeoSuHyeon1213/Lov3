using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 고스트 상대 NOVA를 플레이필드 배경 무대 위에서 춤추는 공연자로 그린다.
    ///
    /// 장면: 플레이필드 가운데에서 약간 오른쪽(StageX), 판정선보다 조금 위의 무대 바닥(FloorY)에 발을 딛고 선다.
    ///   바닥 빛 원 + 발밑 접지 그림자 + 위에서 내려오는 두 줄기 조명(양옆 후렴 빔과 같은 색·같은 박자)으로 한 무대가 되게 한다.
    /// 전경 보호: 공연자 묶음은 배경(0~1)과 가이드·판정선·노트·서클(7 이상) 사이(2~5, StageLayers)에 그린다.
    ///   모델은 투명 대기열(3000)로 스프라이트와 함께 sortingOrder로 정렬되고, 깊이는 스프라이트 평면(z=0)보다 뒤(DepthZ)에 둬서
    ///   어떤 스프라이트도 가리지 않는다. 밝기는 조명을 낮추고 필드 색 막(Veil)을 덮어 노트·판정선·수축 링과의 대비를 유지한다.
    /// 판정 기하·입력 영역과 무관하다(그림만, 콜라이더 없음). 판정선 아래 입력 띠에는 들어가지 않는다.
    ///
    /// 모델: Resources/Avatars/lov3_dancer_v1(Tripo 리그 FBX, Humanoid). 없으면 기존 스프라이트 실루엣으로 대신한다.
    /// 춤: Resources/Avatars/lov3_dance_set(NovaDanceSet)의 Humanoid 클립 두 개를 NOVA 리그에 리타게팅해 근육 값으로 구워(BakedDance)
    ///   곡 박으로 샘플링한다. 도입·마무리·카운트다운·종료 연출은 작은 동작, 후렴은 큰 동작이고 경계에서 1박 동안 섞는다(ChorusMove).
    ///   클립이 없으면 코드로 만든 오리지널 8박 루프를 춘다. 어느 쪽이든 자세는 HumanPoseHandler 한 곳에서만 쓴다(Animator 컨트롤러·그래프 없음).
    ///   매 프레임 발을 바닥에 붙인다(접지).
    /// 고스트 표현: 같은 NOVA 모델·리그를 쓰고, 원본 머티리얼 에셋은 그대로 둔 채 인스턴스 머티리얼만 어둡게 한다(GhostTint).
    ///   테두리 빛(rimLight)이 윤곽을 살린다.
    /// 플레이어 표현: 고른 캐릭터(PlayerLook, NOVA·RIO)의 모델을 쓰고, 의상 색은 같은 UV의 의상 마스크로 구운 텍스처(OutfitTinter)를
    ///   인스턴스 머티리얼에만 넣는다(피부·머리·눈·원본 에셋 그대로). 고스트는 언제나 원본 NOVA다.
    /// </summary>
    public sealed class GhostAvatarView : MonoBehaviour
    {
        public const string ModelResource = "Avatars/lov3_dancer_v1";
        /// <summary>무대 위치(정규화 X, 플레이필드 가운데 0에서 약간 오른쪽).</summary>
        public const float StageXNorm = 0.3f;
        /// <summary>무대 바닥 = 판정선 + 0.6 (판정선·그 아래 입력 띠와 겹치지 않게).</summary>
        public const float FloorAboveLine = 0.6f;
        /// <summary>춤 루프 전체 높이(여유 포함).</summary>
        public const float TargetHeight = 4.3f;
        /// <summary>모델 깊이: 스프라이트 평면(z=0)보다 카메라에서 먼 쪽.</summary>
        public const float DepthZ = 3f;
        public const float VeilAlpha = 0.5f;
        /// <summary>고스트 인스턴스 머티리얼의 기본색(원본 텍스처에 곱함). 어둡게 해서 노트·판정선과의 대비를 키운다.</summary>
        public static readonly Color GhostTint = new Color(0.66f, 0.65f, 0.72f, 0.58f);
        /// <summary>도입↔후렴 동작 전환에 걸리는 곡 박 수.</summary>
        public const double MoveBlendBeats = 1.0;

        public static float StageX => PlayfieldLayout.NormToWorldX(StageXNorm);
        bool ghostAppearance;
        float PerformerX => ghostAppearance ? StageX : -StageX;
        /// <summary>공연자 표시 색: 플레이어(왼쪽) 청록, 고스트 NOVA(오른쪽) 보라 — 무대 그림의 양옆 조명과 같은 쪽·같은 색.</summary>
        public Color Signature => ghostAppearance ? StageView.BeamB : StageView.BeamA;
        public bool IsGhostAppearance => ghostAppearance;
        bool swapDanceRoles;
        int danceBeatOffset;
        int neckTurn = -1;
        int headTurn = -1;

        public void ChooseDanceForRun(System.Random random)
        {
            swapDanceRoles = random.NextDouble() < 0.25;
            danceBeatOffset = random.Next(4) * 2;
        }
        public static float FloorY => PlayfieldLayout.LineY + FloorAboveLine;

        Transform performer;   // 무대 위치·크기(원점 = 발바닥)
        Transform model;       // 접지 보정(세로)과 방향
        Animator animator;
        HumanPoseHandler poseHandler;
        HumanPose pose;
        Vector3 restBody;
        Quaternion restBodyRot;
        SkinnedMeshRenderer skin;
        Material skinMat;
        Material depthMat;
        Light keyLight, rimLight;
        float hit;
        float soleOffset;      // 발가락(또는 발) 뼈가 발바닥보다 높은 만큼(모델 단위)
        float[] soleOffsets;   // 클립 춤: 접지 후보 뼈(발가락 관절·끝)마다의 발바닥 여유
        Transform[] feet;
        BakedDance introDance, chorusDance;
        int introStride = 1, chorusStride = 1; // 곡 박 몇 개 = 클립 박 하나
        float chorusMove;                       // 0 = 작은 동작(도입), 1 = 큰 동작(후렴)
        float[] clipMuscles; // 후렴 클립 근육(섞기용). 생성자에서 엔진 API를 부르면 안 되므로 굽을 때 만든다
        readonly List<SpriteRenderer> fallback = new List<SpriteRenderer>();
        Transform fallbackRoot;
        SpriteRenderer floor, floorGlow, shadow, veil;
        readonly List<(SpriteRenderer sr, Color c, float phase)> spots = new List<(SpriteRenderer, Color, float)>();

        static readonly Color FloorColor = SpriteFactory.Hex("#2c2744");
        static readonly Color KeyColor = new Color(0.95f, 0.92f, 1f);

        public bool HasModel => model != null;
        /// <summary>클립 춤을 쓰는지(false면 코드 8박 루프).</summary>
        public bool UsesClips => introDance != null && chorusDance != null;
        public BakedDance IntroDance => introDance;
        public BakedDance ChorusDance => chorusDance;
        public int IntroStride => introStride;
        public int ChorusStride => chorusStride;
        /// <summary>마지막 Tick의 박(검수용).</summary>
        public double LastBeats { get; private set; }
        /// <summary>마지막 Tick의 큰 동작 비율(0 = 도입 동작, 1 = 후렴 동작).</summary>
        public float ChorusMoveWeight => chorusMove;
        /// <summary>인스턴스 머티리얼(검수용: 원본 에셋과 다른 오브젝트인지).</summary>
        public Material InstanceMaterial => skinMat;
        public Renderer MainRenderer => skin;
        public int SortingOrder => skin != null ? skin.sortingOrder : StageLayers.Performer;
        public int RenderQueue => skinMat != null ? skinMat.renderQueue : 3000;
        /// <summary>바닥·그림자·조명·막 스프라이트(검수용).</summary>
        public IEnumerable<SpriteRenderer> StageSprites
        {
            get { yield return floor; yield return floorGlow; yield return shadow; yield return veil; foreach (var s in spots) yield return s.sr; foreach (var f in fallback) yield return f; }
        }
        public SpriteRenderer Veil => veil;

        /// <summary>현재 보이는 메시(또는 대체 실루엣)의 월드 경계.</summary>
        public Bounds VisibleBounds
        {
            get
            {
                if (skin != null) return skin.bounds;
                var b = new Bounds(fallbackRoot.position, Vector3.zero);
                foreach (var sr in fallback) b.Encapsulate(sr.bounds);
                return b;
            }
        }

        /// <summary>배치할 때 잰 춤 루프 전체(32자세, 접지·강조 포함)의 월드 경계(여유 포함).</summary>
        /// <remarks>무대 카메라 연출(StageCamera)로 이 오브젝트가 확대되면 그만큼 변환된 경계를 돌려준다.</remarks>
        public Bounds PoseSweepBounds
        {
            get
            {
                var l = sweepRootLocal; // 이 오브젝트 기준(배치할 때 = 단위 변환)
                var b = new Bounds(transform.TransformPoint(l.center), Vector3.zero);
                b.Encapsulate(transform.TransformPoint(l.min));
                b.Encapsulate(transform.TransformPoint(l.max));
                return b;
            }
            private set => sweepRootLocal = new Bounds(transform.InverseTransformPoint(value.center), Vector3.Scale(value.size, new Vector3(1f / transform.lossyScale.x, 1f / transform.lossyScale.y, 1f / transform.lossyScale.z)));
        }
        Bounds sweepRootLocal;

        /// <summary>발바닥의 월드 높이(무대 바닥에 붙어 있으면 바닥 높이). 검수용.</summary>
        public float FootWorldY
        {
            get
            {
                if (model == null) return fallbackRoot.position.y;
                return performer.position.y + Clearance() * performer.lossyScale.y;
            }
        }

        /// <summary>무대 바닥 원의 월드 위치(연출로 확대되면 함께 움직인다). 검수용.</summary>
        public Vector3 StageFloorPosition => floor.transform.position;

        /// <summary>
        /// 무대 안에 있는지: 루프 전체 경계가 플레이필드 좌우 안쪽이고, 판정선(+0.3) 위에 있다(판정선·입력 띠를 가리지 않음).
        /// </summary>
        public bool InsideStage
        {
            get
            {
                var b = PoseSweepBounds;
                return b.min.x >= -PlayfieldLayout.HalfWidth + 0.1f && b.max.x <= PlayfieldLayout.HalfWidth - 0.1f
                       && b.min.y >= PlayfieldLayout.LineY + 0.3f && b.max.y <= PlayfieldLayout.OrthoSize;
            }
        }

        /// <summary>현재 발(발가락) 높이 − 바닥(0에 가까울수록 접지). 검수용.</summary>
        public float FootGap
        {
            get
            {
                if (model == null) return 0;
                return Clearance() * performer.lossyScale.y;
            }
        }

        public void Build(Camera camera, bool asGhost = true, CharacterDef character = null, OutfitLook? outfit = null)
        {
            ghostAppearance = asGhost;
            // 고스트는 언제나 원본 NOVA(고른 캐릭터·의상과 무관)
            Character = asGhost || character == null ? PlayerLook.Default : character;
            BuildStage();
            var prefab = Resources.Load<GameObject>(Character.ModelResource);
            if (Character != PlayerLook.Default && !CharacterDef.HasHumanoidModel(Character.ModelResource))
            {
                Character = PlayerLook.Default; // 고른 캐릭터 에셋이 없으면 NOVA로
                prefab = Resources.Load<GameObject>(Character.ModelResource);
            }
            if (prefab != null) BuildModel(prefab);
            else BuildFallback();
            if (!asGhost && outfit.HasValue) SetOutfit(outfit.Value);
            gameObject.SetActive(false);
        }

        /// <summary>지금 모델의 캐릭터(고스트는 언제나 NOVA).</summary>
        public CharacterDef Character { get; private set; }
        /// <summary>적용된 의상 색(검수용). 고스트·대체 실루엣은 언제나 기본.</summary>
        public OutfitLook Outfit { get; private set; } = PlayerLook.Outfits[0];
        /// <summary>의상 색을 구운 텍스처(기본 색이면 null, 검수용).</summary>
        public RenderTexture OutfitTexture => outfitTex;
        RenderTexture outfitTex;
        Texture originalBaseMap;

        /// <summary>플레이어 의상 색을 바꾼다(인스턴스 머티리얼만). 고스트에는 적용하지 않는다.</summary>
        public void SetOutfit(OutfitLook preset)
        {
            if (ghostAppearance || skinMat == null) return;
            if (originalBaseMap == null) originalBaseMap = OutfitTinter.BaseMapOf(skinMat);
            OutfitTinter.Release(ref outfitTex);
            outfitTex = OutfitTinter.Bake(originalBaseMap, Character, preset);
            OutfitTinter.SetBaseMap(skinMat, outfitTex != null ? outfitTex : originalBaseMap);
            Outfit = outfitTex != null ? preset : PlayerLook.Outfits[0];
        }

        SpriteRenderer Sprite(string name, Sprite sprite, Color color, Vector2 pos, Vector2 size, int order, float rotZ = 0)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0, 0, rotZ);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite; sr.color = color; sr.sortingOrder = order;
            var native = sprite.bounds.size;
            go.transform.localScale = new Vector3(size.x / native.x, size.y / native.y, 1);
            return sr;
        }

        /// <summary>무대 바닥·접지 그림자·위 조명 두 줄기(플레이필드 안에서만).</summary>
        void BuildStage()
        {
            float x = PerformerX, y = FloorY;
            // 위에서 공연자에게 내려오는 조명: 위가 밝고 아래로 흐려지는 빔(양옆 후렴 빔과 같은 색, 반 박 엇갈림)
            float top = PlayfieldLayout.OrthoSize;
            for (int k = 0; k < 2; k++)
            {
                float dir = k == 0 ? -1 : 1;
                float len = top - y + 0.4f;
                var beam = Sprite("PerformerSpot", SpriteFactory.FadeUp, Color.clear, new Vector2(x + dir * 0.9f, y + len / 2f - 0.2f), new Vector2(1.3f, len), StageLayers.PerformerFloor, dir * 9f);
                beam.flipY = true;
                // 위 조명: 자기 색(플레이어 청록 · 고스트 보라)을 바깥쪽에, 상대 색을 안쪽에 약하게 — 누가 누군지 색으로도 구분
                var own = Signature; var other = ghostAppearance ? StageView.BeamA : StageView.BeamB;
                bool outer = ghostAppearance ? dir > 0 : dir < 0;
                spots.Add((beam, outer ? own : Color.Lerp(other, own, 0.6f), k * 0.5f));
            }
            floor = Sprite("StageFloor", SpriteFactory.SoftDisc, FloorColor, new Vector2(x, y), new Vector2(4.2f, 0.9f), StageLayers.PerformerFloor);
            floorGlow = Sprite("StageFloorGlow", SpriteFactory.SoftDisc, Color.clear, new Vector2(x, y), new Vector2(3.2f, 0.62f), StageLayers.PerformerFloor);
            shadow = Sprite("ContactShadow", SpriteFactory.SoftDisc, new Color(0, 0, 0, 0.6f), new Vector2(x, y), new Vector2(1.9f, 0.32f), StageLayers.PerformerShadow);
            var vc = StageView.FieldColor; vc.a = VeilAlpha;
            veil = Sprite("PerformerVeil", SpriteFactory.SoftDisc, vc, new Vector2(x, y + TargetHeight * 0.5f), new Vector2(TargetHeight * 1.25f, TargetHeight * 1.5f), StageLayers.PerformerVeil);
        }

        void BuildModel(GameObject prefab)
        {
            var muscleNames = HumanTrait.MuscleName;
            neckTurn = System.Array.IndexOf(muscleNames, "Neck Turn Left-Right");
            headTurn = System.Array.IndexOf(muscleNames, "Head Turn Left-Right");
            performer = new GameObject("Performer").transform;
            performer.SetParent(transform, false);
            var go = Instantiate(prefab, performer);
            go.name = ghostAppearance ? "GhostModel" : "PlayerModel_" + Character.Id;
            model = go.transform;
            model.localPosition = Vector3.zero;
            animator = go.GetComponent<Animator>() ?? go.AddComponent<Animator>();
            animator.runtimeAnimatorController = null; // 근육 값으로 직접 움직인다
            animator.applyRootMotion = false;
            skin = go.GetComponentInChildren<SkinnedMeshRenderer>();
            skin.updateWhenOffscreen = true;
            skin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            skin.receiveShadows = false;
            // 스프라이트와 같은 투명 대기열에서 sortingOrder로 정렬: 배경 위, 가이드·판정선·노트 아래. (머티리얼은 인스턴스)
            skinMat = new Material(skin.sharedMaterial) { name = skin.sharedMaterial.name + " (Performer)" }; // 원본 에셋은 그대로
            skin.sharedMaterial = skinMat;
            skinMat.renderQueue = 3000;
            // 고스트: 인스턴스만 어둡게(흰 운동화·얼굴이 흰 노트와 다투지 않게). 윤곽은 테두리 빛이 살린다.
            if (ghostAppearance)
            {
                if (skinMat.HasProperty("_BaseColor")) skinMat.SetColor("_BaseColor", GhostTint);
                else if (skinMat.HasProperty("_Color")) skinMat.SetColor("_Color", GhostTint);
                skinMat.SetOverrideTag("RenderType", "Transparent");
                skinMat.SetFloat("_Surface", 1f);
                skinMat.SetFloat("_Blend", 0f);
                skinMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                skinMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                skinMat.SetInt("_ZWrite", 0);
                skinMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                skinMat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                BuildDepthPass();
            }
            skin.sortingOrder = StageLayers.Performer;

            // 묶기 자세(임포트 그대로, 모델 원점 = 발바닥)에서 발가락 관절·끝 높이: 클립 춤 접지의 뼈별 발바닥 여유
            var bindToes = new List<(Transform t, float h)>();
            foreach (var b in new[] { HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
            {
                var t = animator.GetBoneTransform(b);
                if (t == null) continue;
                bindToes.Add((t, performer.InverseTransformPoint(t.position).y));
                if (t.childCount > 0) bindToes.Add((t.GetChild(0), performer.InverseTransformPoint(t.GetChild(0).position).y));
            }
            if (bindToes.Count > 0)
                foreach (var b in new[] { HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot }) // 발끝을 드는 동작: 발목(뒤꿈치 위)도
                {
                    var t = animator.GetBoneTransform(b);
                    if (t != null) bindToes.Add((t, performer.InverseTransformPoint(t.position).y));
                }

            poseHandler = new HumanPoseHandler(animator.avatar, model);
            poseHandler.GetHumanPose(ref pose);
            restBody = pose.bodyPosition;
            restBodyRot = pose.bodyRotation;
            LoadDances(go);

            // 발: 발가락 뼈(없으면 발 뼈). 원래 자세(모델 원점 = 발바닥)에서 그 높이를 발바닥 여유로 쓴다.
            var fl = new List<Transform>();
            foreach (var b in new[] { HumanBodyBones.LeftToes, HumanBodyBones.RightToes })
                if (animator.GetBoneTransform(b) != null) fl.Add(animator.GetBoneTransform(b));
            if (fl.Count == 0) { fl.Add(animator.GetBoneTransform(HumanBodyBones.LeftFoot)); fl.Add(animator.GetBoneTransform(HumanBodyBones.RightFoot)); }
            feet = fl.ToArray();
            soleOffset = float.MaxValue;
            foreach (var f in feet) soleOffset = Mathf.Min(soleOffset, performer.InverseTransformPoint(f.position).y);
            soleOffset = Mathf.Max(0, soleOffset);
            if (UsesClips && bindToes.Count > 0) UseToeTips(bindToes);

            // 장면에 조명이 없다(스프라이트는 조명과 무관) → 공연자 전용 키 라이트 + 뒤쪽 테두리 빛(후렴 빔 색)
            if (ghostAppearance)
            {
                keyLight = NewLight("PerformerKeyLight", Quaternion.Euler(28f, -25f, 0f));
                rimLight = NewLight("PerformerRimLight", Quaternion.Euler(18f, 160f, 0f));
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.16f, 0.15f, 0.22f);

            // 앞 방향: 뼈(어깨 선 × 척추 위)로 재서 카메라(−Z) 쪽, 플레이필드 가운데(−X) 쪽으로 살짝
            var want = -Vector3.forward;
            var fwd = Forward();
            model.localRotation = Quaternion.Euler(0, Vector3.SignedAngle(fwd, want, Vector3.up), 0);
            FacingError = Vector3.Angle(Forward(), want);
            SampleSweep();
            Place();
            ApplyLights(0, 0, 0);
            Dance(0, 0, 0.3f); // 차렷(T) 대신 춤 기본자세로 시작
        }

        void BuildDepthPass()
        {
            var shader = Resources.Load<Shader>("Avatars/GhostDepth");
            if (shader == null) return;

            depthMat = new Material(shader) { name = "Ghost Surface Depth", renderQueue = 3000 };
            var depthObject = new GameObject("GhostSurfaceDepth");
            depthObject.transform.SetParent(skin.transform, false);
            var depth = depthObject.AddComponent<SkinnedMeshRenderer>();
            depth.sharedMesh = skin.sharedMesh;
            depth.rootBone = skin.rootBone;
            depth.bones = skin.bones;
            depth.localBounds = skin.localBounds;
            depth.updateWhenOffscreen = skin.updateWhenOffscreen;
            depth.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            depth.sharedMaterial = depthMat;
            depth.sortingOrder = StageLayers.Performer - 1;
        }

        Light NewLight(string name, Quaternion rot)
        {
            var l = new GameObject(name).AddComponent<Light>();
            l.transform.SetParent(transform, false);
            l.type = LightType.Directional;
            l.transform.rotation = rot;
            l.shadows = LightShadows.None;
            return l;
        }

        void BuildFallback()
        {
            // 기존 스프라이트로 만든 실루엣(아바타 파일이 없을 때). 공연자 순서(4)에 그린다.
            fallbackRoot = new GameObject("GhostSilhouette").transform;
            fallbackRoot.SetParent(transform, false);
            var fill = SpriteFactory.Hex("#3b2f52");
            var rim = SpriteFactory.Hex("#6f5a8f");
            if (ghostAppearance) { fill.a = GhostTint.a; rim.a = GhostTint.a; }
            SpriteRenderer Part(string n, Sprite s, Color c, Vector2 pos, Vector2 size, float rot = 0)
            {
                var g = new GameObject(n);
                g.transform.SetParent(fallbackRoot, false);
                g.transform.localPosition = pos;
                g.transform.localRotation = Quaternion.Euler(0, 0, rot);
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = s; sr.color = c; sr.sortingOrder = StageLayers.Performer;
                var native = s.bounds.size;
                g.transform.localScale = new Vector3(size.x / native.x, size.y / native.y, 1);
                fallback.Add(sr);
                return sr;
            }
            Part("BodyRim", SpriteFactory.Pill, rim, new Vector2(0, 1.0f), new Vector2(1.7f, 0.98f), 90);
            Part("Body", SpriteFactory.Pill, fill, new Vector2(0, 1.0f), new Vector2(1.6f, 0.88f), 90);
            Part("HeadRim", SpriteFactory.Circle, rim, new Vector2(0, 2.25f), new Vector2(0.82f, 0.82f));
            Part("Head", SpriteFactory.Circle, fill, new Vector2(0, 2.25f), new Vector2(0.72f, 0.72f));
            fallbackRoot.localScale = Vector3.one * 1.5f;
            fallbackRoot.position = new Vector3(PerformerX, FloorY + 0.05f, 0);
            PoseSweepBounds = VisibleBounds;
        }

        /// <summary>무대 자리에 크기·위치를 맞춘다(플레이필드 폭은 화면 비율과 무관하므로 한 번만).</summary>
        void Place()
        {
            performer.localScale = Vector3.one;
            performer.position = new Vector3(PerformerX, FloorY, DepthZ);
            var local = LocalSweep();
            float s = TargetHeight / Mathf.Max(0.01f, local.size.y);
            // 플레이필드 좌우 안쪽에 들어가게(가운데가 약간 옆이라 오른쪽 여유가 더 작다)
            float roomRight = PlayfieldLayout.HalfWidth - 0.2f - Mathf.Abs(PerformerX);
            float halfW = Mathf.Max(Mathf.Abs(local.max.x), Mathf.Abs(local.min.x));
            s = Mathf.Min(s, roomRight / Mathf.Max(0.01f, halfW));
            performer.localScale = Vector3.one * s;
            PoseSweepBounds = PoseSweep();
        }

        /// <summary>몸의 앞 방향(월드): 오른 어깨 − 왼 어깨와 엉덩이→머리의 외적.</summary>
        Vector3 Forward()
        {
            if (UsesClips)
            {
                // 클립 춤은 몸을 돌리는 동작이 섞여 있어 한 자세로 재면 흔들린다 → 기본 자세(근육 0, 원래 몸 회전)의 앞 = 클립이 기준으로 삼는 앞
                var rest = pose;
                rest.muscles = new float[pose.muscles.Length];
                rest.bodyPosition = restBody; rest.bodyRotation = restBodyRot;
                poseHandler.SetHumanPose(ref rest);
            }
            else Dance(0, 0, 1f);
            Vector3 P(HumanBodyBones b) => animator.GetBoneTransform(b).position;
            var right = P(HumanBodyBones.RightUpperArm) - P(HumanBodyBones.LeftUpperArm);
            var up = P(HumanBodyBones.Head) - P(HumanBodyBones.Hips);
            var f = Vector3.Cross(right, up); f.y = 0;
            return f.normalized;
        }

        /// <summary>
        /// 클립을 NOVA 리그에 리타게팅해 근육 값으로 굽는다(만들 때 한 번). AnimationClip.SampleAnimation은 Humanoid 클립을 이 모델의 아바타로
        /// 옮겨 뼈에 쓴다 → HumanPoseHandler로 근육 값을 읽는다. 클립 임포트에서 루트 회전·높이·수평 위치를 자세에 구웠으므로 루트 모션은 없다.
        /// 클립이 하나라도 없거나 Humanoid가 아니면 둘 다 쓰지 않는다(기존 코드 춤).
        /// </summary>
        /// <summary>검수용: 춤 세트를 대신 정한다(null을 돌려주면 클립 누락 = 기존 코드 춤). 기본은 Resources.</summary>
        public static System.Func<NovaDanceSet> DanceSetSource;

        void LoadDances(GameObject go)
        {
            introDance = chorusDance = null;
            var set = DanceSetSource != null ? DanceSetSource() : Resources.Load<NovaDanceSet>(NovaDanceSet.Resource);
            if (set == null || !set.Valid || animator.avatar == null || !animator.avatar.isHuman) return;
            var keepPos = model.localPosition; var keepRot = model.localRotation;
            var restPose = pose; restPose.muscles = (float[])pose.muscles.Clone();
            clipMuscles = new float[HumanTrait.MuscleCount];
            introDance = Bake(go, set.intro);
            chorusDance = Bake(go, set.chorus);
            model.localPosition = keepPos; model.localRotation = keepRot;
            poseHandler.SetHumanPose(ref restPose); // 굽기 전 자세로(발 높이 측정은 원래 자세 기준)
        }

        BakedDance Bake(GameObject go, NovaDanceSet.Move move)
        {
            var clip = move.clip;
            int n = BakedDance.FramesFor(clip.length);
            var m = new float[n][]; var b = new Vector3[n]; var r = new Quaternion[n];
            var hp = new HumanPose();
            for (int f = 0; f < n; f++)
            {
                float t = Mathf.Min(clip.length, f / BakedDance.Fps);
                clip.SampleAnimation(go, t);
                poseHandler.GetHumanPose(ref hp);
                m[f] = (float[])hp.muscles.Clone();
                b[f] = hp.bodyPosition; r[f] = hp.bodyRotation;
            }
            return new BakedDance(clip.name, clip.length, move.beats, move.phase, m, b, r);
        }

        /// <summary>
        /// 클립 춤은 발끝으로 서거나 발끝을 드는 동작이 있어 발가락 관절만 바닥에 붙이면 발끝·뒤꿈치가 바닥 밑으로 들어간다
        /// → 발가락 끝 뼈(자식)와 발목도 접지 후보에 넣는다.
        /// 묶기 자세(모델 원점 = 발바닥)에서 잰 높이를 뼈마다의 발바닥 여유로 쓴다. 코드 춤(클립 누락)은 예전 그대로 발가락 관절만 쓴다.
        /// </summary>
        void UseToeTips(List<(Transform t, float h)> bind)
        {
            feet = bind.Select(x => x.t).ToArray();
            soleOffsets = bind.Select(x => Mathf.Max(0, x.h)).ToArray();
        }

        /// <summary>곡 템포에 맞춰 클립 박 간격을 고른다(곡을 고를 때). 같은 곡은 언제나 같은 값.</summary>
        public void SetTempo(double bpm)
        {
            if (!UsesClips) return;
            introStride = BakedDance.SongBeatsPerClipBeat(bpm, introDance.SecondsPerBeat);
            chorusStride = BakedDance.SongBeatsPerClipBeat(bpm, chorusDance.SecondsPerBeat);
        }

        /// <summary>원하는 방향과 실제 몸 방향의 차이(도, 검수용).</summary>
        public float FacingError { get; private set; }

        Vector3[] sweepLocal; // 루프 자세들의 모든 스킨 뼈 위치(performer 기준 좌표: 무대 위치·크기와 무관, 접지 포함)

        /// <summary>루프 자세들(8박 × 반의반 박, 세기 최대, 강조 포함)의 뼈 위치를 모은다. 만들 때 한 번만(근육 적용이 비싸다).</summary>
        void SampleSweep()
        {
            var pts = new List<Vector3>();
            float keepHit = hit;
            if (UsesClips)
            {
                // 클립 춤: 두 클립의 구운 프레임 전체(2프레임마다)와 강조. 곡 박 간격과 무관하게 같은 자세 집합이다.
                float keepMove = chorusMove;
                foreach (var (d, w) in new[] { (introDance, 0f), (chorusDance, 1f) })
                    for (int f = 0; f < d.FrameCount; f += 2)
                    {
                        hit = (f % 8 == 0) ? 1f : 0f;
                        chorusMove = w;
                        ClipPose((f / (double)BakedDance.Fps - d.Phase) / d.SecondsPerBeat * (w > 0 ? chorusStride : introStride));
                        foreach (var bone in skin.bones)
                            if (bone != null) pts.Add(performer.InverseTransformPoint(bone.position));
                    }
                chorusMove = keepMove;
                hit = keepHit;
                sweepLocal = pts.ToArray();
                return;
            }
            for (int k = 0; k < 32; k++)
            {
                hit = (k % 4 == 0) ? 1f : 0f;
                double beats = k * 0.25;
                Dance(beats, Mathf.Repeat((float)beats, 1f), 1f);
                foreach (var bone in skin.bones)
                    if (bone != null) pts.Add(performer.InverseTransformPoint(bone.position));
            }
            hit = keepHit;
            sweepLocal = pts.ToArray();
        }

        Bounds LocalSweep()
        {
            var b = new Bounds(sweepLocal[0], Vector3.zero);
            foreach (var p in sweepLocal) b.Encapsulate(p);
            b.Encapsulate(new Vector3(b.center.x, 0, b.center.z)); // 발바닥(0)까지
            float h = b.size.y;
            b.Expand(new Vector3(h * 0.16f, h * 0.20f, 0)); // 옷·머리카락·손가락 두께(양쪽 키의 8%·10%)
            var min = b.min; min.y = Mathf.Max(min.y, 0); b.min = min; // 바닥 아래로는 내려가지 않는다(접지)
            return b;
        }

        /// <summary>루프 전체의 월드 경계(여유 포함).</summary>
        Bounds PoseSweep()
        {
            var l = LocalSweep();
            var b = new Bounds(performer.TransformPoint(l.center), Vector3.zero);
            foreach (var cx in new[] { l.min.x, l.max.x })
                foreach (var cy in new[] { l.min.y, l.max.y })
                    foreach (var cz in new[] { l.min.z, l.max.z })
                        b.Encapsulate(performer.TransformPoint(new Vector3(cx, cy, cz)));
            return b;
        }

        public const float HitSeconds = 0.2f;
        bool hitFromSongTime;

        /// <summary>고스트가 노트를 쳤을 때 짧은 강조(실시간으로 0.2초 감쇠).</summary>
        public void Hit() { hit = 1f; hitFromSongTime = false; }

        /// <summary>
        /// 강조를 곡 시각으로 정한다: 마지막 고스트 판정 뒤 지난 곡 시간(초)으로 1→0. 되감기·재도전에도 같은 곡 시각은 같은 강조다.
        /// 다음 Tick에서 실시간 감쇠를 하지 않는다.
        /// </summary>
        public void SetHitAge(double seconds)
        {
            hit = seconds >= 0 && seconds < HitSeconds ? 1f - (float)(seconds / HitSeconds) : 0f;
            hitFromSongTime = true;
        }

        /// <summary>
        /// 박 위치(정수 = 박, 소수 = 박 안의 위치), 세기(0~1, 후렴·콤보), 후렴 조명 세기(StageView.ChorusLevel)로 춤추고 조명을 맞춘다.
        /// </summary>
        /// <param name="chorusMove">큰 동작(후렴 클립) 비율 0~1. 곡 시각으로 정한 값을 넘겨야 되감기·재도전에도 같은 자세가 된다.</param>
        public void Tick(double beats, float energy, float chorus, float chorusMove = 0f)
        {
            this.chorusMove = Mathf.Clamp01(chorusMove);
            LastBeats = beats;
            if (hitFromSongTime) hitFromSongTime = false;
            else hit = Mathf.MoveTowards(hit, 0, Time.unscaledDeltaTime / HitSeconds);
            float phase = Mathf.Repeat((float)beats, 1f);
            ApplyLights(phase, chorus, energy);
            if (model != null) Dance(beats, phase, energy);
            else
            {
                float drop = 1f - Mathf.SmoothStep(0, 1, Mathf.Clamp01(phase * 2f));
                fallbackRoot.position = new Vector3(PerformerX, FloorY + 0.05f - 0.1f * drop * (0.4f + energy), 0);
                fallbackRoot.localRotation = Quaternion.Euler(0, 0, Mathf.Sin((float)beats * Mathf.PI) * 5f * energy);
            }
        }

        /// <summary>공통 조명: 양옆 후렴 빔과 같은 색·같은 박자 펄스로 위 조명·바닥 빛·테두리 빛을 움직인다.</summary>
        void ApplyLights(float phase, float chorus, float energy)
        {
            float bounce = Mathf.Pow(1f - phase, 3f);
            foreach (var s in spots)
            {
                float p = Mathf.Repeat(phase + s.phase, 1f);
                var c = s.c; c.a = chorus * (0.035f + 0.06f * Mathf.Pow(1f - p, 2f)); // 플레이필드 안이라 양옆 빔보다 약하게
                s.sr.color = c;
            }
            var g = Signature; g.a = 0.13f + chorus * (0.18f + 0.14f * bounce); // 바닥 빛 = 자기 색(평소에도 보이게 살짝)
            floorGlow.color = g;
            if (keyLight != null)
            {
                keyLight.color = Color.Lerp(KeyColor, Color.Lerp(StageView.BeamB, Color.white, 0.5f), chorus * 0.5f);
                keyLight.intensity = 0.42f + 0.10f * chorus + 0.05f * bounce * chorus;
                rimLight.color = StageView.BeamA;
                rimLight.intensity = 0.25f + chorus * (0.45f + 0.35f * bounce);
            }
        }

        /// <summary>
        /// 오리지널 8박 루프("스텝 앤 펌프"):
        ///  - 매 박: 박에 무릎을 굽혀 내려앉았다가 반 박에 펴진다(바운스).
        ///  - 1~4박: 좌우로 스텝(골반 이동 + 상체 기울기), 팔은 박마다 번갈아 앞으로 흔들기.
        ///  - 5~8박: 제자리 바운스 + 양팔 위로 펌프(5·7박 올림, 6·8박 내림), 머리 끄덕임.
        /// 근육 값은 HumanTrait 순서(0=척추 앞뒤 …). energy가 낮으면 동작이 작아진다. 끝에 발을 무대 바닥에 붙인다.
        /// </summary>
        void Dance(double beats, float phase, float energy)
        {
            if (poseHandler == null) return;
            if (UsesClips) { ClipPose(beats); return; }
            int beat = Mathf.FloorToInt((float)beats);
            int inBar = ((beat % 8) + 8) % 8;
            float e = Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(energy));
            float drop = 1f - Mathf.SmoothStep(0, 1, Mathf.Clamp01(phase * 2f));          // 박에 1 → 반 박에 0
            float swing = Mathf.Sin((float)(beats * System.Math.PI));                         // 박마다 좌우 번갈아
            bool pump = inBar >= 4;
            float armUp = pump ? (inBar % 2 == 0 ? Mathf.SmoothStep(0, 1, phase * 1.5f) : 1f - Mathf.SmoothStep(0, 1, phase * 1.5f)) : 0f;
            float k = hit * 0.25f;

            var m = pose.muscles;
            for (int i = 0; i < m.Length; i++) m[i] = 0f;
            // 몸통
            m[0] = (0.10f + 0.18f * drop) * e + k;                 // 척추 앞뒤(박에 숙임)
            m[1] = pump ? 0 : 0.25f * swing * e;                   // 척추 좌우
            m[2] = 0.18f * swing * e;                              // 척추 비틀기
            m[3] = 0.08f * drop * e;
            m[12] = (pump ? 0.35f * drop : 0.12f * drop) * e;      // 머리 끄덕임
            m[13] = -0.15f * swing * e;
            // 다리: 박에 굽힘(앞뒤 + 무릎)
            float bend = (0.25f + 0.45f * drop) * e;
            float stepL = pump ? 0 : Mathf.Max(0, swing) * 0.25f * e, stepR = pump ? 0 : Mathf.Max(0, -swing) * 0.25f * e;
            m[21] = 0.35f * bend + stepL; m[29] = 0.35f * bend + stepR;    // 허벅지 앞뒤
            m[22] = 0.15f; m[30] = 0.15f;                                   // 살짝 벌림
            m[24] = 1f - 0.9f * bend; m[32] = 1f - 0.9f * bend;            // 무릎(1 = 펴짐)
            m[26] = 0.25f * bend; m[34] = 0.25f * bend;                     // 발목
            // 팔: 기본은 내림(차렷 T자세가 아니게). 스텝 구간은 번갈아 흔들기, 펌프 구간은 위로
            float down = -0.55f;
            m[39] = Mathf.Lerp(down, 0.75f, armUp * e);            // 왼팔 내림-올림
            m[48] = Mathf.Lerp(down, 0.75f, armUp * e);
            m[40] = pump ? 0.25f : 0.45f * swing * e + 0.15f;      // 왼팔 앞뒤
            m[49] = pump ? 0.25f : -0.45f * swing * e + 0.15f;
            m[42] = pump ? 1f - 0.6f * (1 - armUp) : 0.35f;        // 팔꿈치(1 = 펴짐)
            m[51] = m[42];
            m[37] = 0.2f * armUp; m[46] = 0.2f * armUp;            // 어깨
            // 손가락 가볍게 쥠
            for (int i = 55; i < 95; i++) m[i] = HumanTrait.MuscleName[i].Contains("Spread") ? 0f : 0.2f;

            pose.bodyPosition = restBody + new Vector3(pump ? 0 : 0.06f * swing * e, -0.09f * bend, 0);
            pose.bodyRotation = restBodyRot;
            poseHandler.SetHumanPose(ref pose);
            Ground();
        }

        /// <summary>
        /// 클립 춤: 곡 박 → 각 클립 박(곡 박 ÷ 간격) → 구운 자세. 두 클립을 chorusMove로 섞는다(근육 공간 선형, 몸 회전 구면 보간).
        /// 몸의 수평 위치는 클립 평균을 무대 가운데(원래 자세)로 옮긴다: 클립 안의 좌우 이동은 그대로라 발이 미끄러지지 않는다.
        /// 고스트 강조(hit)는 척추 앞뒤 근육에 조금 더한다(같은 자세 쓰기 안에서). 끝에 발을 무대 바닥에 붙인다.
        /// </summary>
        void ClipPose(double beats)
        {
            float w = chorusMove;
            if (swapDanceRoles) w = 1f - w;
            beats += danceBeatOffset;
            var m = pose.muscles;
            Vector3 body = Vector3.zero; Quaternion rot = Quaternion.identity;
            if (w < 1f)
            {
                introDance.Sample(beats / introStride, m, out body, out rot);
                body = Recentre(body, introDance);
            }
            if (w > 0f)
            {
                chorusDance.Sample(beats / chorusStride, clipMuscles, out var b2, out var r2);
                b2 = Recentre(b2, chorusDance);
                if (w >= 1f) { System.Array.Copy(clipMuscles, m, Mathf.Min(m.Length, clipMuscles.Length)); body = b2; rot = r2; }
                else
                {
                    for (int i = 0; i < m.Length && i < clipMuscles.Length; i++) m[i] = Mathf.Lerp(m[i], clipMuscles[i], w);
                    body = Vector3.Lerp(body, b2, w);
                    rot = Quaternion.Slerp(rot, r2, w);
                }
            }
            m[0] = Mathf.Clamp(m[0] + hit * 0.15f, -1f, 1f);
            if (neckTurn >= 0) m[neckTurn] = 0f;
            if (headTurn >= 0) m[headTurn] = 0f;
            pose.bodyPosition = body;
            // 믹사모 클립의 몸통 기울기는 살리고, 무대에서 옆이나 뒤를 향하는 회전만 제거한다.
            var relative = rot * Quaternion.Inverse(restBodyRot);
            var yaw = Quaternion.Normalize(new Quaternion(0f, relative.y, 0f, relative.w));
            pose.bodyRotation = Quaternion.Inverse(yaw) * rot;
            poseHandler.SetHumanPose(ref pose);
            Ground();
        }

        Vector3 Recentre(Vector3 body, BakedDance d) => new Vector3(body.x - d.MeanXZ.x + restBody.x, body.y, body.z - d.MeanXZ.y + restBody.z);

        /// <summary>발 접지: 가장 낮은 발(발가락) 뼈가 무대 바닥(performer 원점)에 닿도록 모델을 세로로 옮긴다.</summary>
        void Ground()
        {
            var p = model.localPosition;
            p.y -= Clearance();
            model.localPosition = p;
        }

        /// <summary>
        /// 발바닥이 바닥(performer 원점)보다 높은 만큼(모델 단위): 접지 후보 뼈마다 (높이 − 그 뼈의 발바닥 여유)의 최솟값.
        /// 코드 춤은 발가락 관절 공통 여유(soleOffset), 클립 춤은 발가락 끝까지 뼈별 여유(soleOffsets).
        /// </summary>
        float Clearance()
        {
            float m = float.MaxValue;
            for (int i = 0; i < feet.Length; i++)
                m = Mathf.Min(m, performer.InverseTransformPoint(feet[i].position).y - (soleOffsets != null ? soleOffsets[i] : soleOffset));
            return m;
        }

        void OnDestroy() => Release();

        /// <summary>근육 핸들러와 복사한 머티리얼을 해제한다(OnDestroy, 편집 모드 테스트에서 직접 호출).</summary>
        public void Release()
        {
            poseHandler?.Dispose();
            poseHandler = null;
            OutfitTinter.Release(ref outfitTex);
            if (depthMat != null)
            {
                if (Application.isPlaying) Destroy(depthMat); else DestroyImmediate(depthMat);
                depthMat = null;
            }
            if (skinMat != null)
            {
                if (Application.isPlaying) Destroy(skinMat); else DestroyImmediate(skinMat);
                skinMat = null;
            }
        }
    }
}
