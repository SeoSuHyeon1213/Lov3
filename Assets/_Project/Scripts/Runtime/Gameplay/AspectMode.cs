using UnityEngine;

namespace Rhythm.Gameplay
{
    public enum ScreenMode { FullScreen, SixteenNine }

    /// <summary>
    /// 전체 화면 / 16:9 전환. 16:9 모드는 카메라 뷰포트를 16:9로 줄이고(남는 곳은 검게),
    /// UI 캔버스(Screen Space - Camera)도 같은 뷰포트를 따른다. 플레이필드는 높이 기준이라 크기가 같다.
    /// 선택은 PlayerPrefs에 저장한다.
    /// </summary>
    public static class AspectMode
    {
        const string Key = "screen_mode";

        public static ScreenMode Saved
        {
            get => (ScreenMode)PlayerPrefs.GetInt(Key, (int)ScreenMode.FullScreen);
            set { PlayerPrefs.SetInt(Key, (int)value); PlayerPrefs.Save(); }
        }

        public static void Apply(Camera cam, ScreenMode mode)
        {
            if (mode == ScreenMode.FullScreen) { cam.rect = new Rect(0, 0, 1, 1); return; }

            float screen = (float)Screen.width / Screen.height;
            const float target = 16f / 9f;
            if (screen > target)
            {
                float w = target / screen;
                cam.rect = new Rect((1 - w) / 2, 0, w, 1);   // 양옆 여백
            }
            else
            {
                float h = screen / target;
                cam.rect = new Rect(0, (1 - h) / 2, 1, h);   // 위아래 여백
            }
        }
    }
}
