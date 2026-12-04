using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 판정 글자 자리(월드 좌표). 다음 노트가 지나갈 길을 가리지 않는 것이 원칙.
    ///  - 기본 모드: 노트는 위에서 내려와 판정선에서 판정되므로 판정선 "아래"(노트가 오지 않는 쪽)에 둔다.
    ///  - 서클 모드: 친 원에서 다음 원의 "반대쪽"에 둔다. 화면 위아래 밖으로 나가면 좌우 반대 방향으로 돌린다.
    /// 글자는 입력을 받지 않는다(raycastTarget 끔, 판정은 PressInput) → 입력 영역을 막지 않는다.
    /// </summary>
    public static class JudgeLabelPlacement
    {
        /// <summary>판정선 아래로 내리는 거리(글자 중심까지).</summary>
        public const float LaneDrop = 0.62f;
        /// <summary>글자 상자 반높이(44px ≈ 0.79유닛의 절반)와 반폭(140px ≈ 2.5유닛의 절반).</summary>
        public static readonly Vector2 LabelHalf = new Vector2(PlayfieldLayout.PxToUnits(140) / 2f, PlayfieldLayout.PxToUnits(44) / 2f);

        public static Vector2 Lane(float normX)
        {
            float x = Mathf.Clamp(PlayfieldLayout.NormToWorldX(normX), -PlayfieldLayout.HalfWidth + LabelHalf.x, PlayfieldLayout.HalfWidth - LabelHalf.x);
            return new Vector2(x, PlayfieldLayout.LineY - LaneDrop);
        }

        /// <summary>hit: 친 원의 중심, next: 다음 원의 중심(없으면 null).</summary>
        public static Vector2 Circle(Vector2 hit, Vector2? next)
        {
            float dist = CircleLayout.Radius + LabelHalf.y + 0.12f;
            Vector2 away = Vector2.down;
            if (next.HasValue)
            {
                var d = next.Value - hit;
                if (d.sqrMagnitude > 1e-4f) away = -d.normalized;
                else away = Vector2.down; // 같은 자리 연타: 아래
            }
            // 글자 상자는 가로로 길다 → 좌우로 놓을 때는 반폭만큼 더 떨어뜨린다
            Vector2 Place(Vector2 dir)
            {
                float extra = Mathf.Abs(dir.x) * (LabelHalf.x - LabelHalf.y);
                return hit + dir * (dist + extra);
            }
            float top = PlayfieldLayout.OrthoSize - 0.9f, bottom = -PlayfieldLayout.OrthoSize + 0.35f;
            float xMax = PlayfieldLayout.HalfWidth - LabelHalf.x;
            bool Fits(Vector2 q) => q.y <= top && q.y >= bottom && Mathf.Abs(q.x) <= xMax;
            // 다음 원 반대쪽부터 45°씩 돌려 가며: 화면 안에 그대로 들어가고 다음 원·가는 길과 겹치지 않는 첫 자리
            Vector2 fallback = Place(away);
            foreach (int k in new[] { 0, 1, -1, 2, -2, 3, -3 })
            {
                float ang = k * 45f * Mathf.Deg2Rad;
                var dir = new Vector2(away.x * Mathf.Cos(ang) - away.y * Mathf.Sin(ang), away.x * Mathf.Sin(ang) + away.y * Mathf.Cos(ang));
                var q = Place(dir);
                if (!Fits(q)) continue;
                if (next.HasValue && LabelHitsPath(q, hit, next.Value, CircleLayout.Radius)) continue;
                return q;
            }
            fallback.x = Mathf.Clamp(fallback.x, -xMax, xMax);
            fallback.y = Mathf.Clamp(fallback.y, bottom, top);
            return fallback;
        }

        /// <summary>점 p와 선분 a-b 사이 거리(검수용).</summary>
        public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = ab.sqrMagnitude < 1e-6f ? 0 : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>글자 상자(center±LabelHalf)가 선분 a-b(폭 2·radius)와 겹치는지(검수용).</summary>
        public static bool LabelHitsPath(Vector2 center, Vector2 a, Vector2 b, float radius)
        {
            // 상자를 샘플 점으로 근사(모서리·변 중앙·중심)
            for (int i = -2; i <= 2; i++)
                for (int j = -1; j <= 1; j++)
                {
                    var q = center + new Vector2(LabelHalf.x * i / 2f, LabelHalf.y * j);
                    if (DistanceToSegment(q, a, b) < radius) return true;
                }
            return false;
        }
    }
}
