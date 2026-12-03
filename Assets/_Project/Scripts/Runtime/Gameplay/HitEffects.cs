using System.Collections.Generic;
using Rhythm.Core;
using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 판정선에서 친 위치에 퍼지는 고리. 색으로 빠름(파랑)/늦음(주황)/Perfect(흰색)를 구분한다.
    /// 빠름/늦음은 색 외에 글자로도 표시된다(PlayHud) — 색만으로 구분하지 않는다.
    /// </summary>
    public sealed class HitEffects : MonoBehaviour
    {
        public static readonly Color PerfectColor = SpriteFactory.Hex("#f4f1ff");
        public static readonly Color EarlyColor = SpriteFactory.Hex("#5aa9ff");
        public static readonly Color LateColor = SpriteFactory.Hex("#ff9f45");

        const float Duration = 0.28f;

        struct Fx { public SpriteRenderer ring; public SpriteRenderer flash; public float t0; public Color color; public bool round; }

        readonly List<Fx> live = new List<Fx>();
        readonly Stack<(SpriteRenderer, SpriteRenderer)> pool = new Stack<(SpriteRenderer, SpriteRenderer)>();

        public static Color ColorOf(JudgeRecord r)
            => r.Grade == Grade.Perfect ? PerfectColor : r.IsEarly ? EarlyColor : LateColor;

        /// <summary>기본 모드: 판정선 위 X 위치에 납작한 고리.</summary>
        public void Spawn(float normX, JudgeRecord r)
            => Spawn(new Vector2(PlayfieldLayout.NormToWorldX(normX), PlayfieldLayout.LineY), r, round: false);

        /// <summary>world 위치에 효과. round면 서클 모드용 둥근 고리(원 크기에서 퍼진다).</summary>
        public void Spawn(Vector2 world, JudgeRecord r, bool round)
        {
            var (ring, flash) = pool.Count > 0 ? pool.Pop() : Create();
            ring.gameObject.SetActive(true);
            flash.gameObject.SetActive(true);
            var pos = new Vector3(world.x, world.y, 0);
            ring.transform.localPosition = pos;
            flash.transform.localPosition = pos;
            flash.sprite = round ? SpriteFactory.Circle : SpriteFactory.White;
            live.Add(new Fx { ring = ring, flash = flash, t0 = Time.unscaledTime, color = ColorOf(r), round = round });
        }

        void Update()
        {
            for (int i = live.Count - 1; i >= 0; i--)
            {
                var fx = live[i];
                float k = (Time.unscaledTime - fx.t0) / Duration;
                if (k >= 1f)
                {
                    fx.ring.gameObject.SetActive(false);
                    fx.flash.gameObject.SetActive(false);
                    pool.Push((fx.ring, fx.flash));
                    live.RemoveAt(i);
                    continue;
                }
                float ease = 1f - (1f - k) * (1f - k);
                if (fx.round)
                {
                    float d = CircleLayout.Radius * 2f * Mathf.Lerp(1f, 1.6f, ease);
                    fx.ring.transform.localScale = Vector3.one * d;
                }
                else fx.ring.transform.localScale = new Vector3(Mathf.Lerp(1.2f, 2.1f, ease), Mathf.Lerp(0.45f, 0.8f, ease), 1);
                var c = fx.color; c.a = 1f - k;
                fx.ring.color = c;
                var f = fx.color; f.a = (1f - k) * 0.35f;
                fx.flash.color = f;
                if (fx.round) fx.flash.transform.localScale = Vector3.one * CircleLayout.Radius * 2f * Mathf.Lerp(1f, 0.6f, ease);
                else fx.flash.transform.localScale = new Vector3(PlayfieldLayout.NoteSize.x * 1.4f, Mathf.Lerp(0.5f, 0.1f, ease), 1);
            }
        }

        (SpriteRenderer, SpriteRenderer) Create()
        {
            var ring = new GameObject("HitRing").AddComponent<SpriteRenderer>();
            ring.transform.SetParent(transform, false);
            ring.sprite = SpriteFactory.Ring;
            ring.sortingOrder = 95; // 노트(기본 10, 서클 21~90) 위, UI 캔버스(100) 아래
            var flash = new GameObject("HitFlash").AddComponent<SpriteRenderer>();
            flash.transform.SetParent(transform, false);
            flash.sprite = SpriteFactory.White;
            flash.sortingOrder = 94;
            return (ring, flash);
        }
    }
}
