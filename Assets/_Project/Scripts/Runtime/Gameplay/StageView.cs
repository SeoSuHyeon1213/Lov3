using System.Collections.Generic;
using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 정적인 무대: 플레이필드 배경, 가이드선, 판정선, 그리고 플레이필드 양옆의 관객.
    /// 관객 수는 양옆에 남는 폭에 맞춰 다시 배치된다(전체 화면에서는 많고, 16:9에서는 적다).
    /// 관객은 박자에 맞춰 살짝 들썩이고, Excitement(0~1)가 높을수록 크게 움직인다.
    /// </summary>
    public sealed class StageView : MonoBehaviour
    {
        static readonly Color Ground = SpriteFactory.Hex("#15131d");
        static readonly Color FieldTop = SpriteFactory.Hex("#1b1826");
        static readonly Color FieldBottom = SpriteFactory.Hex("#221e31");
        static readonly Color Edge = SpriteFactory.Hex("#2e2940");
        static readonly Color Guide = SpriteFactory.Hex("#2a2639");
        static readonly Color LineColor = SpriteFactory.Hex("#f4f1ff");
        static readonly Color CrowdColor = SpriteFactory.Hex("#3a3156");
        static readonly Color CrowdFloor = SpriteFactory.Hex("#2a2340");

        public float Excitement { get; set; }

        Camera cam;
        readonly List<SpriteRenderer> laneOnly = new List<SpriteRenderer>();
        float builtForHalfWidth = -1;
        Transform crowdRoot;
        readonly List<(Transform t, float phase, float baseY, float amp)> crowd = new List<(Transform, float, float, float)>();

        public void Build(Camera camera)
        {
            cam = camera;
            cam.backgroundColor = Ground;

            float h = PlayfieldLayout.ViewHeight;
            float w = PlayfieldLayout.Width;
            float line = PlayfieldLayout.LineY;

            Quad("Field", SpriteFactory.White, FieldTop, new Vector2(0, 0), new Vector2(w, h), 0);
            Quad("FieldShade", SpriteFactory.FadeUp, FieldBottom, new Vector2(0, 0), new Vector2(w, h), 1);
            Quad("EdgeL", SpriteFactory.White, Edge, new Vector2(-w / 2, 0), new Vector2(0.03f, h), 2);
            Quad("EdgeR", SpriteFactory.White, Edge, new Vector2(w / 2, 0), new Vector2(0.03f, h), 2);

            // 위치 가이드(-0.5, 0, 0.5): 판정선 위쪽만
            float guideH = PlayfieldLayout.OrthoSize - line;
            foreach (float gx in new[] { -0.5f, 0f, 0.5f })
                laneOnly.Add(Quad("Guide", SpriteFactory.White, Guide, new Vector2(PlayfieldLayout.NormToWorldX(gx), line + guideH / 2), new Vector2(0.02f, guideH), 2));

            // 판정선 + 번짐
            var glow = LineColor; glow.a = 0.10f;
            laneOnly.Add(Quad("LineGlow", SpriteFactory.White, glow, new Vector2(0, line), new Vector2(w, 0.16f), 3));
            laneOnly.Add(Quad("Line", SpriteFactory.White, LineColor, new Vector2(0, line), new Vector2(w, 0.05f), 4));

            crowdRoot = new GameObject("Crowd").transform;
            crowdRoot.SetParent(transform, false);
        }

        /// <summary>서클 모드에서는 판정선과 위치 가이드를 숨긴다(배경과 관객은 그대로).</summary>
        public void SetStyle(PlayStyle style)
        {
            foreach (var sr in laneOnly) sr.enabled = style == PlayStyle.Lane;
        }

        void LateUpdate()
        {
            if (cam == null) return;
            float visibleHalf = PlayfieldLayout.OrthoSize * cam.aspect;
            if (!Mathf.Approximately(visibleHalf, builtForHalfWidth)) RebuildCrowd(visibleHalf);
        }

        /// <summary>박자에 맞춘 관객 움직임. beatPhase는 0(박) ~ 1(다음 박 직전).</summary>
        public void Tick(double beatPhase)
        {
            float bounce = Mathf.Pow(1f - (float)beatPhase, 3f);
            float energy = Mathf.Lerp(0.25f, 1f, Excitement);
            foreach (var c in crowd)
            {
                float p = Mathf.Repeat((float)beatPhase + c.phase, 1f);
                float b = Mathf.Pow(1f - p, 3f) * 0.5f + bounce * 0.5f;
                var pos = c.t.localPosition;
                pos.y = c.baseY + b * c.amp * energy;
                c.t.localPosition = pos;
            }
        }

        void RebuildCrowd(float visibleHalf)
        {
            builtForHalfWidth = visibleHalf;
            for (int i = crowdRoot.childCount - 1; i >= 0; i--) Destroy(crowdRoot.GetChild(i).gameObject);
            crowd.Clear();

            float side = visibleHalf - PlayfieldLayout.HalfWidth;
            if (side < 0.6f) return; // 양옆 공간이 거의 없으면 관객을 두지 않는다

            float bottom = -PlayfieldLayout.OrthoSize;
            foreach (int dir in new[] { -1, 1 })
            {
                float inner = PlayfieldLayout.HalfWidth + 0.35f;
                float outer = visibleHalf - 0.35f;
                float centerX = dir * (inner + outer) / 2f;
                var floor = Quad("CrowdFloor", SpriteFactory.FadeUp, CrowdFloor, new Vector2(centerX, bottom + 2.35f), new Vector2(side, 4.7f), -1);
                floor.transform.SetParent(crowdRoot, true);

                int count = Mathf.Max(1, Mathf.FloorToInt((outer - inner) / 0.95f));
                for (int i = 0; i < count; i++)
                {
                    float t = count == 1 ? 0.5f : i / (float)(count - 1);
                    float x = dir * Mathf.Lerp(inner, outer, t);
                    bool back = i % 2 == 1;
                    float scale = back ? 0.82f : 1f;
                    float baseY = bottom + (back ? 1.05f : 0.35f);
                    var person = Person(x, baseY, scale, back ? 0.65f : 1f);
                    crowd.Add((person, (i * 0.37f) % 1f * 0.25f, baseY, back ? 0.12f : 0.18f));
                }
            }
        }

        Transform Person(float x, float y, float scale, float alpha)
        {
            var root = new GameObject("Person").transform;
            root.SetParent(crowdRoot, false);
            root.localPosition = new Vector3(x, y, 0);
            root.localScale = Vector3.one * scale;
            var c = CrowdColor; c.a = alpha;
            // 몸통: 알약(1×0.25)을 세워서 높이 0.8, 폭 0.6
            var body = Quad("Body", SpriteFactory.Pill, c, new Vector2(0, 0.55f), Vector2.one, 0);
            body.transform.SetParent(root, false);
            body.transform.localRotation = Quaternion.Euler(0, 0, 90);
            body.transform.localScale = new Vector3(0.8f, 0.6f / 0.25f, 1);
            var head = Quad("Head", SpriteFactory.Circle, c, new Vector2(0, 1.35f), new Vector2(0.48f, 0.48f), 0);
            head.transform.SetParent(root, false);
            return root;
        }

        SpriteRenderer Quad(string name, Sprite sprite, Color color, Vector2 pos, Vector2 size, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = color;
            sr.sortingOrder = order;
            var native = sprite.bounds.size;
            go.transform.localScale = new Vector3(size.x / native.x, size.y / native.y, 1);
            return sr;
        }
    }
}
