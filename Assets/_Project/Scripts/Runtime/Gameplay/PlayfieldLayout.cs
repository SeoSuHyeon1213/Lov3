using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 플레이필드 좌표계. 카메라는 화면 높이를 항상 10유닛으로 보여 주므로(직교 크기 5),
    /// 화면 비율이 바뀌어도 노트 낙하 거리·속도와 플레이필드 폭은 그대로이고 양옆 무대 폭만 달라진다.
    /// → 전체 화면과 16:9에서 노트가 보이는 시간과 손가락 이동 거리가 같다.
    ///
    /// 와이어프레임 기준(높이 554px): 플레이필드 폭 640px, 판정선은 위에서 83%.
    /// </summary>
    public static class PlayfieldLayout
    {
        public const float ViewHeight = 10f;
        public const float OrthoSize = ViewHeight / 2f;
        const float DesignHeightPx = 554f;
        const float UnitsPerPx = ViewHeight / DesignHeightPx;

        public const float Width = 640f * UnitsPerPx;          // ≈ 11.55
        public const float HalfWidth = Width / 2f;
        public const float LineY = OrthoSize - ViewHeight * 0.83f; // -3.3
        public const float SpawnY = OrthoSize + 0.4f;           // 화면 위 바깥에서 등장

        public static readonly Vector2 NoteSize = new Vector2(72f * UnitsPerPx, 18f * UnitsPerPx);

        /// <summary>노트가 화면 위에 나타나 판정선에 닿기까지 걸리는 시간(초). 화면 비율과 무관.</summary>
        public const double ApproachTime = 1.2;

        /// <summary>터치 위치 허용 거리(정규화 X). 노트 반폭(≈0.11)보다 넉넉하게.</summary>
        public const float TouchTolerance = 0.22f;

        public static float NormToWorldX(float x) => x * HalfWidth;
        public static float WorldToNormX(float worldX) => worldX / HalfWidth;

        /// <summary>곡 시간 now에서 noteTime 노트의 Y. 판정선 위는 미래, 아래는 지나간 노트.</summary>
        public static float NoteY(double noteTime, double now)
            => LineY + (float)((noteTime - now) / ApproachTime) * (SpawnY - LineY);

        public static float PxToUnits(float px) => px * UnitsPerPx;
    }
}
