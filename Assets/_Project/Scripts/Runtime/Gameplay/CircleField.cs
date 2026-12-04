using System.Collections.Generic;
using Rhythm.Core;
using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 서클 모드 노트 표시. NoteField처럼 매 프레임 곡 시간으로 다시 계산한다(누적 없음).
    /// - 판정 시각 ApproachTime 전에 원이 나타나고(처음 25% 동안 서서히), 바깥 고리가 줄어들어
    ///   판정 시각에 원의 테두리와 겹친다.
    /// - 다음 노트까지 옅은 연결선을 그어 이동 방향을 미리 보여 준다.
    /// - 먼저 쳐야 할 노트가 위에 그려진다.
    /// - 히트하면 즉시 사라지고(효과는 HitEffects), Miss는 회색으로 바뀌며 사라진다.
    /// </summary>
    public sealed class CircleField : MonoBehaviour
    {
        static readonly Color BodyColor = SpriteFactory.Hex("#2b2540");
        static readonly Color RimColor = SpriteFactory.Hex("#f4f1ff");
        static readonly Color ChordRim = SpriteFactory.Hex("#b9a8ff");
        static readonly Color ApproachColor = SpriteFactory.Hex("#3fd0c9");
        static readonly Color MissColor = SpriteFactory.Hex("#6f6888");
        const float FadeIn = 0.25f;
        const float MissFade = 0.3f;
        // 정렬 순서: 연결선(12) < 원들(21~90) < 판정 효과(94~95) < UI 캔버스(100)
        public const int LinkOrder = 12, MinOrder = 21, TopOrder = 88;

        sealed class View
        {
            public Transform root;
            public SpriteRenderer body, rim, approach, link;
        }

        IReadOnlyList<TapNote> notes;
        View[] views;
        bool[] isChord, missed, done;
        int nextSpawn;
        readonly List<int> active = new List<int>();
        readonly Stack<View> pool = new Stack<View>();

        public void Init(Chart chart)
        {
            if (views != null) foreach (int i in active) Release(i);
            active.Clear();

            notes = chart.Taps;
            views = new View[notes.Count];
            missed = new bool[notes.Count];
            done = new bool[notes.Count];
            isChord = new bool[notes.Count];
            for (int i = 0; i < notes.Count; i++)
            {
                bool prev = i > 0 && notes[i - 1].Time == notes[i].Time;
                bool next = i + 1 < notes.Count && notes[i + 1].Time == notes[i].Time;
                isChord[i] = prev || next;
            }
            nextSpawn = 0;
        }

        public void Clear()
        {
            if (views != null) foreach (int i in active) Release(i);
            active.Clear();
            notes = null;
        }

        public void OnJudged(JudgeRecord r)
        {
            if (r.IsHit)
            {
                done[r.NoteIndex] = true;
                if (views[r.NoteIndex] != null) { Release(r.NoteIndex); active.Remove(r.NoteIndex); }
            }
            else missed[r.NoteIndex] = true;
        }

        public Vector2 WorldOf(int noteIndex) => CircleLayout.ToWorld(notes[noteIndex].X, notes[noteIndex].Y);

        public void Tick(double now)
        {
            if (notes == null) return;

            while (nextSpawn < notes.Count && notes[nextSpawn].Time - CircleLayout.ApproachTime <= now)
            {
                if (!done[nextSpawn]) Spawn(nextSpawn);
                nextSpawn++;
            }

            for (int k = active.Count - 1; k >= 0; k--)
            {
                int i = active[k];
                var v = views[i];
                // 먼저 칠 노트가 위에. 화면에 있는 원끼리만 순서를 매겨 UI 캔버스(100)보다 항상 아래에 둔다.
                int order = Mathf.Max(MinOrder, TopOrder - k * 3);
                v.body.sortingOrder = order;
                v.rim.sortingOrder = order + 1;
                v.approach.sortingOrder = order + 2;
                double dt = notes[i].Time - now;          // 남은 시간(음수면 지남)
                float appear = (float)(1 - dt / CircleLayout.ApproachTime);  // 0(등장) → 1(판정 시각)

                float alpha;
                if (missed[i])
                {
                    float m = (float)(-dt) / MissFade;
                    if (m >= 1f) { Release(i); active.RemoveAt(k); continue; }
                    alpha = 0.7f * (1f - Mathf.Clamp01(m));
                }
                else if (dt >= 0) alpha = Mathf.Clamp01(appear / FadeIn);
                else alpha = 0.45f;                          // 지났지만 아직 Miss 확정 전

                var rimC = missed[i] ? MissColor : isChord[i] ? ChordRim : RimColor;
                rimC.a = alpha; v.rim.color = rimC;
                var bodyC = BodyColor; bodyC.a = alpha * 0.9f; v.body.color = bodyC;

                // 고리: 판정 시각에 원 테두리와 겹친다. 지난 뒤에는 숨긴다.
                if (dt > 0 && !missed[i])
                {
                    float s = Mathf.Lerp(CircleLayout.ApproachScale, 1f, Mathf.Clamp01(appear));
                    v.approach.transform.localScale = Vector3.one * (CircleLayout.Radius * 2f * s) / v.approach.sprite.bounds.size.x;
                    var a = ApproachColor; a.a = alpha * 0.9f; v.approach.color = a;
                    v.approach.enabled = true;
                }
                else v.approach.enabled = false;

                UpdateLink(i, v, alpha);
            }
        }

        /// <summary>다음 노트(동시치기 다음 묶음)까지의 연결선. 다음 노트가 나타나 있을 때만.</summary>
        void UpdateLink(int i, View v, float alpha)
        {
            int n = i + 1;
            while (n < notes.Count && notes[n].Time == notes[i].Time) n++;
            bool lastOfGroup = i + 1 >= notes.Count || notes[i + 1].Time != notes[i].Time;
            if (!lastOfGroup || n >= notes.Count || n >= nextSpawn || missed[i])
            {
                v.link.enabled = false;
                return;
            }
            Vector2 a = WorldOf(i), b = WorldOf(n);
            Vector2 d = b - a;
            float len = d.magnitude - CircleLayout.Radius * 2.2f;
            if (len <= 0.05f) { v.link.enabled = false; return; }
            v.link.enabled = true;
            var mid = a + d * 0.5f;
            v.link.transform.position = new Vector3(mid.x, mid.y, 0);
            v.link.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            v.link.transform.localScale = new Vector3(len, 0.05f, 1);
            var c = RimColor; c.a = alpha * 0.18f; v.link.color = c;
        }

        void Spawn(int i)
        {
            var v = pool.Count > 0 ? pool.Pop() : Create();
            v.root.gameObject.SetActive(true);
            var p = WorldOf(i);
            v.root.localPosition = new Vector3(p.x, p.y, 0);
            v.link.sortingOrder = LinkOrder;
            views[i] = v;
            active.Add(i);
        }

        View Create()
        {
            var root = new GameObject("Circle").transform;
            root.SetParent(transform, false);
            float d = CircleLayout.Radius * 2f;
            var v = new View
            {
                root = root,
                body = Renderer(root, "Body", SpriteFactory.Circle, d * 0.94f),
                rim = Renderer(root, "Rim", SpriteFactory.Ring, d),
                approach = Renderer(root, "Approach", SpriteFactory.Ring, d),
            };
            // 연결선은 원과 따로 움직이므로 필드 아래에 둔다
            v.link = new GameObject("Link").AddComponent<SpriteRenderer>();
            v.link.transform.SetParent(transform, false);
            v.link.sprite = SpriteFactory.White;
            return v;
        }

        static SpriteRenderer Renderer(Transform parent, string name, Sprite sprite, float size)
        {
            var sr = new GameObject(name).AddComponent<SpriteRenderer>();
            sr.transform.SetParent(parent, false);
            sr.sprite = sprite;
            sr.transform.localScale = Vector3.one * size / sprite.bounds.size.x;
            return sr;
        }

        void Release(int i)
        {
            var v = views[i];
            if (v == null) return;
            views[i] = null;
            v.link.enabled = false;
            v.root.gameObject.SetActive(false);
            pool.Push(v);
        }
    }
}
