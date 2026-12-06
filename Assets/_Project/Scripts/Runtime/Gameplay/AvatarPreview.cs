using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 캐릭터 선택 화면의 3D 미리보기: 고른 캐릭터 모델을 무대와 떨어진 곳(Origin, 전용 레이어)에 세우고 전용 카메라로 RenderTexture에 그린다.
    /// 의상 색은 무대와 같은 방법(OutfitTinter, 인스턴스 머티리얼)으로 넣는다. 열려 있을 때만 카메라·조명을 켠다.
    /// 자세: 차렷(T) 대신 팔을 내린 기본자세로 가볍게 박자 바운스한다(실시간, 곡 시계와 무관).
    /// 방향: 정면(Yaw 0)에서 시작하고 사용자가 가로로 끌어 돌린다(Yaw). 색·캐릭터를 바꿔도 각도는 유지한다.
    ///   이 각도는 미리보기 모델에만 쓰인다(무대 공연자 자세·방향과 무관).
    /// 무대 카메라는 이 레이어를 그리지 않는다(PlayController가 빼 준다). 판정·입력과 무관하다.
    /// </summary>
    public sealed class AvatarPreview : MonoBehaviour
    {
        public const int Layer = 30;
        public static readonly Vector3 Origin = new Vector3(400f, 0f, 0f);
        const float Height = 1.8f;
        const float Bpm = 104f;

        Camera cam;
        Light key, rim;
        RenderTexture target;
        Transform pivot;
        GameObject model;
        Animator animator;
        HumanPoseHandler handler;
        HumanPose pose;
        Vector3 restBody;
        Quaternion restRot;
        Material mat;
        Texture originalBase;
        RenderTexture outfitTex;
        float baseYaw;

        public RenderTexture Target => target;
        public CharacterDef Character { get; private set; }
        public OutfitLook Outfit { get; private set; }
        public bool HasModel => model != null;
        public Material InstanceMaterial => mat;
        public RenderTexture OutfitTexture => outfitTex;

        float yaw;
        /// <summary>사용자가 돌린 각도(도, −180~180, 0 = 정면). 캐릭터·색을 바꿔도 유지한다.</summary>
        public float Yaw { get => yaw; set => yaw = Mathf.DeltaAngle(0f, value); }
        /// <summary>정면으로.</summary>
        public void ResetYaw() => Yaw = 0f;
        /// <summary>지금 모델이 실제로 향한 각도(정면 기준, 검수용).</summary>
        public float AppliedYaw => pivot != null ? Mathf.DeltaAngle(baseYaw, pivot.localEulerAngles.y) : 0f;

        public void Build(int width, int height)
        {
            transform.position = Origin;
            target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = "AvatarPreview", antiAliasing = 4 };
            target.Create();
            var camGo = new GameObject("PreviewCamera");
            camGo.transform.SetParent(transform, false);
            cam = camGo.AddComponent<Camera>();
            cam.targetTexture = target;
            cam.cullingMask = 1 << Layer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0);
            cam.fieldOfView = 24f;
            cam.nearClipPlane = 0.1f; cam.farClipPlane = 30f;
            cam.transform.localPosition = new Vector3(0, Height * 0.5f, -Height * 2.9f);
            cam.transform.localRotation = Quaternion.Euler(2f, 0, 0);
            key = NewLight("PreviewKey", Quaternion.Euler(24f, -30f, 0f), new Color(1f, 0.96f, 0.92f), 1.05f);
            rim = NewLight("PreviewRim", Quaternion.Euler(14f, 155f, 0f), StageView.BeamA, 0.9f);
            pivot = new GameObject("PreviewPivot").transform;
            pivot.SetParent(transform, false);
            SetOpen(false);
        }

        Light NewLight(string n, Quaternion rot, Color c, float intensity)
        {
            var l = new GameObject(n).AddComponent<Light>();
            l.transform.SetParent(transform, false);
            l.type = LightType.Directional;
            l.transform.rotation = rot;
            l.color = c; l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << Layer;
            return l;
        }

        public void SetOpen(bool open)
        {
            if (cam != null) cam.enabled = open;
            if (key != null) key.enabled = open;
            if (rim != null) rim.enabled = open;
            if (pivot != null) pivot.gameObject.SetActive(open);
        }

        /// <summary>캐릭터·의상을 보인다. 캐릭터가 바뀌면 모델을 다시 만든다. 에셋이 없으면 모델 없이 둔다(HasModel = false).</summary>
        public void Show(CharacterDef c, OutfitLook o)
        {
            if (c != Character) LoadModel(c);
            Outfit = o;
            if (mat == null) return;
            OutfitTinter.Release(ref outfitTex);
            outfitTex = OutfitTinter.Bake(originalBase, c, o);
            OutfitTinter.SetBaseMap(mat, outfitTex != null ? (Texture)outfitTex : originalBase);
        }

        void LoadModel(CharacterDef c)
        {
            ClearModel();
            Character = c;
            var prefab = c != null ? Resources.Load<GameObject>(c.ModelResource) : null;
            if (prefab == null) return;
            model = Instantiate(prefab, pivot);
            model.name = "Preview_" + c.Id;
            foreach (var t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
            var skin = model.GetComponentInChildren<SkinnedMeshRenderer>();
            if (skin != null)
            {
                skin.updateWhenOffscreen = true;
                skin.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mat = new Material(skin.sharedMaterial) { name = skin.sharedMaterial.name + " (Preview)" }; // 원본 에셋은 그대로
                skin.sharedMaterial = mat;
                originalBase = OutfitTinter.BaseMapOf(mat);
            }
            animator = model.GetComponent<Animator>();
            if (animator != null)
            {
                animator.runtimeAnimatorController = null;
                animator.applyRootMotion = false;
                if (animator.avatar != null && animator.avatar.isHuman)
                {
                    handler = new HumanPoseHandler(animator.avatar, model.transform);
                    handler.GetHumanPose(ref pose);
                    restBody = pose.bodyPosition; restRot = pose.bodyRotation;
                }
            }
            Pose(0);
            // 크기·발바닥: 기본자세 경계로 키 Height, 발바닥 y = 0, 가운데 x = 0
            pivot.localScale = Vector3.one;
            pivot.localRotation = Quaternion.identity;
            model.transform.localPosition = Vector3.zero;
            if (skin != null && skin.bones.Length > 0)
            {
                // 스킨 경계는 그려지기 전엔 자세를 따라오지 않으므로 뼈 위치로 잰다(머리 위 뼈 끝에서 정수리까지·신발 두께는 여유 30%로)
                Bounds BoneBounds()
                {
                    var bb = new Bounds(pivot.InverseTransformPoint(skin.bones[0].position), Vector3.zero);
                    foreach (var bone in skin.bones) if (bone != null) bb.Encapsulate(pivot.InverseTransformPoint(bone.position));
                    return bb;
                }
                var b = BoneBounds();
                float s = Height / Mathf.Max(0.01f, b.size.y * 1.3f);
                pivot.localScale = Vector3.one * s;
                model.transform.localPosition = -new Vector3(b.center.x, b.min.y - b.size.y * 0.02f, b.center.z);
                baseYaw = FacingYaw();
                ApplyYaw();
            }
        }

        /// <summary>몸 앞이 카메라(−Z)를 향하게 하는 회전(어깨 선 × 척추 위).</summary>
        float FacingYaw()
        {
            if (animator == null || !animator.isHuman) return 180f;
            var l = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var r = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (l == null || r == null || hips == null || head == null) return 180f;
            var f = Vector3.Cross(r.position - l.position, head.position - hips.position); f.y = 0;
            return f.sqrMagnitude < 1e-6f ? 180f : Vector3.SignedAngle(f.normalized, -Vector3.forward, Vector3.up);
        }

        /// <summary>팔을 내린 기본자세 + 박 바운스(t초).</summary>
        void Pose(float t)
        {
            if (handler == null) return;
            float beat = t * Bpm / 60f;
            float phase = beat - Mathf.Floor(beat);
            float drop = 1f - Mathf.SmoothStep(0, 1, Mathf.Clamp01(phase * 2f));
            float sway = Mathf.Sin(beat * Mathf.PI);
            var m = pose.muscles;
            for (int i = 0; i < m.Length; i++) m[i] = 0f;
            m[0] = 0.06f + 0.08f * drop;
            m[2] = 0.08f * sway;
            m[12] = 0.10f * drop;
            float bend = 0.2f + 0.25f * drop;
            m[21] = 0.35f * bend; m[29] = 0.35f * bend;
            m[22] = 0.12f; m[30] = 0.12f;
            m[24] = 1f - 0.9f * bend; m[32] = 1f - 0.9f * bend;
            m[39] = -0.6f; m[48] = -0.6f;
            m[40] = 0.2f + 0.12f * sway; m[49] = 0.2f - 0.12f * sway;
            m[42] = 0.55f; m[51] = 0.55f;
            for (int i = 55; i < 95 && i < m.Length; i++) m[i] = HumanTrait.MuscleName[i].Contains("Spread") ? 0f : 0.2f;
            pose.bodyPosition = restBody + new Vector3(0, -0.05f * bend, 0);
            pose.bodyRotation = restRot;
            handler.SetHumanPose(ref pose);
        }

        void LateUpdate()
        {
            if (model == null || cam == null || !cam.enabled) return;
            Pose(Time.unscaledTime);
            ApplyYaw();
        }

        void ApplyYaw() { if (pivot != null) pivot.localRotation = Quaternion.Euler(0, baseYaw + yaw, 0); }

        /// <summary>지금 각도로 바로 한 장 그린다(검수 캡처용: 다음 프레임을 기다리지 않음).</summary>
        public void RenderNow()
        {
            if (model == null || cam == null) return;
            ApplyYaw();
            cam.Render();
        }

        void ClearModel()
        {
            handler?.Dispose(); handler = null;
            OutfitTinter.Release(ref outfitTex);
            if (mat != null) { if (Application.isPlaying) Destroy(mat); else DestroyImmediate(mat); mat = null; }
            if (model != null) { if (Application.isPlaying) Destroy(model); else DestroyImmediate(model); model = null; }
            animator = null; originalBase = null; Character = null;
        }

        void OnDestroy() => Release();

        public void Release()
        {
            ClearModel();
            if (target != null) { target.Release(); if (Application.isPlaying) Destroy(target); else DestroyImmediate(target); target = null; }
        }
    }
}
