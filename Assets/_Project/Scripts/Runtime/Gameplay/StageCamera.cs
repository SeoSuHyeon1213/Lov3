using System.Collections.Generic;
using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 무대 "카메라" 연출: 실제 카메라는 움직이지 않고, 배경 그룹(StageView의 무대 배경 = 관객·바닥·양옆 조명,
    /// GhostAvatarView 전체 = NOVA·무대 바닥·접지 그림자·위 조명·막)만 장면별 중심(Pivot)에 맞춰 확대한다.
    /// 확대 중심을 기준으로 배율만 키우므로 NOVA·바닥·그림자·조명이 함께 움직이고 발은 바닥에 붙은 채다.
    ///
    /// 고정(연출과 무관): 카메라 투영·위치·뷰포트(기본·서클 입력 변환), 플레이필드 판(배경·가이드·판정선), 노트·서클, 히트 효과, HUD.
    /// 가장자리: 배율 ≥ 1, 중심이 화면 안 → 화면 사각형의 역상은 항상 원래 화면 안쪽이다. 무대 바닥은 플레이필드 밑과 화면 밖까지
    ///   깔려 있어(StageView) 확대해도 바닥 끝이 드러나지 않는다(StageView.BackdropCovers로 검사).
    ///
    /// 무대 연출:
    ///  - 카운트다운: 1(무대 전체) → CountdownZoom. 카운트다운이 끝나기 전에 멈춘다(플레이 시작·첫 노트 노출 전).
    ///  - 후렴: 곡의 박 위치로 구도가 결정되며, 같은 박으로 되감으면 같은 구도를 복원한다.
    ///  - 곡 종료: 판정 확정 뒤 현재 구도에서 OutroZoom, 끝나면 결과 화면.
    /// </summary>
    public sealed class StageCamera : MonoBehaviour
    {
        public const float Wide = 1f;
        public const float CountdownZoom = 1.12f;
        public const float OutroZoom = 1.24f;
        const int ShotBeats = 8;

        readonly List<Transform> targets = new List<Transform>();
        Vector2 pivot;
        Vector2 defaultPivot, fromPivot, toPivot;
        float from = Wide, to = Wide, current = Wide;
        double startAt, duration;
        bool moving;

        public Vector2 Pivot => pivot;
        public float Zoom => current;
        public bool Moving => moving;
        /// <summary>마지막 무브가 끝나는 실시간(검수용).</summary>
        public double MoveEndsAt => startAt + duration;
        public IReadOnlyList<Transform> Targets => targets;
        /// <summary>마지막으로 배율을 갱신한 시각(검수용: 속도 측정).</summary>
        public double LastStepAt { get; private set; }

        public void Bind(Vector2 zoomPivot, params Transform[] groups)
        {
            defaultPivot = zoomPivot;
            targets.Clear();
            foreach (var g in groups) if (g != null) targets.Add(g);
            ResetView();
        }

        /// <summary>무대 전체(배율 1)로 즉시 되돌린다. 새 판·메뉴·결과 화면 뒤.</summary>
        public void ResetView()
        {
            moving = false;
            from = to = current = Wide;
            pivot = fromPivot = toPivot = defaultPivot;
            Apply();
        }

        /// <summary>지금 배율에서 zoom까지 duration초 동안 부드럽게(smootherstep).</summary>
        public void MoveTo(float zoom, double seconds) => MoveTo(zoom, pivot, seconds);

        public void MoveTo(float zoom, Vector2 framingPivot, double seconds)
        {
            from = current;
            to = Mathf.Max(Wide, zoom);
            fromPivot = pivot;
            toPivot = framingPivot;
            startAt = Time.realtimeSinceStartupAsDouble;
            duration = System.Math.Max(0.01, seconds);
            moving = true;
        }

        public void FramePlay(double chorusBeat, double chorusLength)
        {
            moving = false;
            float duet = GhostAvatarView.StageX * 0.5f;
            float focus = duet;
            float zoom = CountdownZoom;
            if (chorusBeat >= 0 && chorusBeat < chorusLength + 1)
            {
                double beat = System.Math.Min(chorusBeat, chorusLength);
                int shot = (int)(beat / ShotBeats);
                float blend = Ease((float)(beat - shot * ShotBeats));
                float direction = shot % 2 == 0 ? 1f : -1f;
                float previous = shot == 0 ? duet : -direction * GhostAvatarView.StageX * 2f;
                focus = Mathf.Lerp(previous, direction * GhostAvatarView.StageX * 2f, blend);
                zoom = shot == 0 ? Mathf.Lerp(CountdownZoom, 1.17f, blend) : 1.17f;
                float settle = Ease((float)(chorusBeat - chorusLength));
                focus = Mathf.Lerp(focus, duet, settle);
                zoom = Mathf.Lerp(zoom, CountdownZoom, settle);
            }
            current = zoom;
            pivot = new Vector2(focus, GhostAvatarView.FloorY);
            Apply();
        }

        static float Ease(float progress)
        {
            float t = Mathf.Clamp01(progress);
            return t * t * t * (t * (6f * t - 15f) + 10f);
        }

        /// <summary>지금 배율에서 멈춘다(일시정지). 다음 MoveTo는 여기서 이어진다.</summary>
        public void Hold()
        {
            Step(Time.realtimeSinceStartupAsDouble);
            moving = false;
        }

        void LateUpdate() => Step(Time.realtimeSinceStartupAsDouble);

        /// <summary>시각 now에서의 배율로 갱신(LateUpdate; 검수에서 직접 호출 가능).</summary>
        public void Step(double now)
        {
            if (!moving) return;
            LastStepAt = now;
            float t = Mathf.Clamp01((float)((now - startAt) / duration));
            float e = Ease(t);
            current = Mathf.Lerp(from, to, e);
            pivot = Vector2.Lerp(fromPivot, toPivot, e);
            if (t >= 1f) { current = to; pivot = toPivot; moving = false; }
            Apply();
        }

        void Apply()
        {
            foreach (var g in targets)
            {
                // 부모가 원점·단위 변환이라 local = world. 중심 p를 고정하는 확대: x' = p + (x − p)·s
                g.localScale = Vector3.one * current;
                g.localPosition = new Vector3(pivot.x * (1f - current), pivot.y * (1f - current), 0f);
            }
        }

        /// <summary>world 점이 지금 배율에서 어디에 그려지는지(검수용).</summary>
        public Vector2 Map(Vector2 world) => pivot + (world - pivot) * current;
    }
}
