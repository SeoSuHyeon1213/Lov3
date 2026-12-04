using System.Collections.Generic;
using Rhythm.Core;
using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 노트 표시. 위치는 매 프레임 곡 시간으로 다시 계산하므로(누적 이동 없음) 프레임이 끊겨도 어긋나지 않는다.
    /// - 화면 위에서 ApproachTime 전에 나타나 판정선으로 내려온다.
    /// - 히트하면 즉시 사라지고(효과는 HitEffects), Miss는 판정선 아래로 계속 내려가며 흐려진다.
    /// - SpriteRenderer는 풀에서 재사용한다.
    /// </summary>
    public sealed class NoteField : MonoBehaviour
    {
        /// <summary>기본 노트 정렬 순서(무대 공연자·판정선보다 앞, StageLayers 참고).</summary>
        public const int NoteOrder = 10;
        static readonly Color NoteColor = SpriteFactory.Hex("#f4f1ff");
        static readonly Color ChordColor = SpriteFactory.Hex("#b9a8ff");
        static readonly Color MissColor = SpriteFactory.Hex("#6f6888");

        IReadOnlyList<TapNote> notes;
        SpriteRenderer[] views;
        bool[] isChord;
        bool[] missed;
        bool[] done;
        int nextSpawn;
        readonly List<int> active = new List<int>();
        readonly Stack<SpriteRenderer> pool = new Stack<SpriteRenderer>();

        public void Init(Chart chart)
        {
            foreach (int i in active) Release(i);
            active.Clear();

            notes = chart.Taps;
            views = new SpriteRenderer[notes.Count];
            missed = new bool[notes.Count];
            done = new bool[notes.Count];
            isChord = new bool[notes.Count];
            for (int i = 0; i < notes.Count; i++)
            {
                bool prev = i > 0 && notes[i - 1].Time == notes[i].Time;
                bool next = i + 1 < notes.Count && notes[i + 1].Time == notes[i].Time;
                isChord[i] = prev || next; // 동시치기는 색으로 구분
            }
            nextSpawn = 0;
        }

        /// <summary>모든 노트를 치운다(서클 모드로 바꿀 때).</summary>
        public void Clear()
        {
            foreach (int i in active) Release(i);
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

        public void Tick(double now)
        {
            if (notes == null) return;

            while (nextSpawn < notes.Count && notes[nextSpawn].Time - PlayfieldLayout.ApproachTime <= now)
            {
                if (!done[nextSpawn]) { views[nextSpawn] = Acquire(); active.Add(nextSpawn); }
                nextSpawn++;
            }

            float bottom = -PlayfieldLayout.OrthoSize - PlayfieldLayout.NoteSize.y;
            for (int k = active.Count - 1; k >= 0; k--)
            {
                int i = active[k];
                var sr = views[i];
                float y = PlayfieldLayout.NoteY(notes[i].Time, now);
                if (y < bottom) { Release(i); active.RemoveAt(k); continue; }

                sr.transform.localPosition = new Vector3(PlayfieldLayout.NormToWorldX(notes[i].X), y, 0);
                if (missed[i])
                {
                    var c = MissColor;
                    c.a = Mathf.Clamp01((y - bottom) / (PlayfieldLayout.LineY - bottom)) * 0.8f;
                    sr.color = c;
                }
                else
                {
                    // 판정선을 지난(아직 Miss 확정 전) 노트는 바로 흐려진다
                    var c = isChord[i] ? ChordColor : NoteColor;
                    if (y < PlayfieldLayout.LineY) c.a = 0.35f;
                    sr.color = c;
                }
            }
        }

        SpriteRenderer Acquire()
        {
            SpriteRenderer sr;
            if (pool.Count > 0) { sr = pool.Pop(); sr.gameObject.SetActive(true); }
            else
            {
                var go = new GameObject("Note");
                go.transform.SetParent(transform, false);
                sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = SpriteFactory.Pill;
                sr.sortingOrder = NoteOrder;
                var native = sr.sprite.bounds.size;
                go.transform.localScale = new Vector3(PlayfieldLayout.NoteSize.x / native.x, PlayfieldLayout.NoteSize.y / native.y, 1);
            }
            return sr;
        }

        void Release(int i)
        {
            var sr = views[i];
            if (sr == null) return;
            views[i] = null;
            sr.gameObject.SetActive(false);
            pool.Push(sr);
        }
    }
}
