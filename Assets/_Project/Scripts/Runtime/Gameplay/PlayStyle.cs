using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>
    /// 플레이 모드.
    /// Lane: 기본 — 위에서 내려오는 노트를 판정선에서 친다.
    /// Circle: osu 스타일 — 화면 곳곳에 나타나는 원을, 줄어드는 고리가 원에 닿을 때 친다.
    /// 두 모드는 같은 채보 시각과 같은 판정 범위(JudgeWindows)를 쓰고, 위치 판정만 다르다.
    /// </summary>
    public enum PlayStyle { Lane, Circle }

    public static class PlayStyles
    {
        const string Key = "play_style";

        public static PlayStyle Saved
        {
            get => (PlayStyle)PlayerPrefs.GetInt(Key, (int)PlayStyle.Lane);
            set { PlayerPrefs.SetInt(Key, (int)value); PlayerPrefs.Save(); }
        }

        public static string NameOf(PlayStyle s) => s == PlayStyle.Circle ? "서클 (osu 스타일)" : "기본";
        /// <summary>화면 글자용 짧은 이름.</summary>
        public static string ShortName(PlayStyle s) => s == PlayStyle.Circle ? "서클" : "기본";

        /// <summary>최고 기록은 모드별로 따로 둔다. 기본 모드는 예전 키를 그대로 쓴다.</summary>
        public static string RecordSuffix(PlayStyle s) => s == PlayStyle.Circle ? "__circle" : "";
        /// <summary>기록·고스트에 적는 모드 이름.</summary>
        public static string StyleName(PlayStyle s) => s == PlayStyle.Circle ? "circle" : "lane";
    }

    /// <summary>
    /// 서클 모드 좌표계. 노트 좌표는 X·Y 모두 "플레이필드 반폭 = 1"(CirclePattern과 같은 단위).
    /// 화면 높이가 항상 10유닛이라 두 화면 비율에서 원 크기와 이동 거리가 같다.
    /// 위쪽은 점수·진행 막대, 아래쪽은 곡 정보가 있어서 원이 놓이는 영역을 그만큼 비운다.
    /// </summary>
    public static class CircleLayout
    {
        /// <summary>원 반지름(월드 유닛).</summary>
        public const float Radius = 0.58f;
        /// <summary>원이 나타나 판정 시각에 고리가 닿기까지(초).</summary>
        public const double ApproachTime = 1.0;
        /// <summary>고리 시작 크기(원 지름의 배수).</summary>
        public const float ApproachScale = 3.2f;
        const float CenterY = -0.35f;
        const float HalfHeight = 3.25f;

        static float Unit => PlayfieldLayout.HalfWidth;

        /// <summary>CirclePattern에 넘기는 배치 한계(정규화). 원 전체가 영역 안에 들어오도록.</summary>
        public static float MaxX => (PlayfieldLayout.HalfWidth - Radius - 0.15f) / Unit;
        public static float MaxY => (HalfHeight - Radius) / Unit;

        /// <summary>터치 허용 거리(정규화): 원보다 조금 넉넉하게.</summary>
        public static float TouchTolerance => Radius * 1.3f / Unit;

        public static Vector2 ToWorld(float x, float y) => new Vector2(x * Unit, CenterY + y * Unit);
        public static Vector2 ToNorm(Vector2 world) => new Vector2(world.x / Unit, (world.y - CenterY) / Unit);
    }
}
