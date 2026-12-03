using System;
using Rhythm.Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace Rhythm.UI
{
    /// <summary>코드로 uGUI를 조립하는 작은 도우미. 좌표는 캔버스 기준 px(기준 높이 554).</summary>
    public static class UiKit
    {
        static Font font;
        public static Font Font => font ? font : font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        public static readonly Color Text = SpriteFactory.Hex("#ece9f4");
        public static readonly Color Muted = SpriteFactory.Hex("#a49dbd");
        public static readonly Color Accent = SpriteFactory.Hex("#3fd0c9");
        public static readonly Color Ink = SpriteFactory.Hex("#15131d");
        public static readonly Color Panel = SpriteFactory.Hex("#221e31");
        public static readonly Color PanelLine = SpriteFactory.Hex("#3a3452");
        public static readonly Color EarlyText = SpriteFactory.Hex("#7fbcff");
        public static readonly Color LateText = SpriteFactory.Hex("#ffb36b");
        public static readonly Color LateChip = SpriteFactory.Hex("#ff9f45");

        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>앵커 한 점(anchor)에 pivot을 맞추고 pos만큼 떨어뜨려 size로 둔다.</summary>
        public static RectTransform Place(this RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static RectTransform Stretch(this RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        public static Image Image(Transform parent, string name, Color color, bool rounded = false)
        {
            var img = Rect(parent, name).gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            if (rounded) { img.sprite = SpriteFactory.Rounded; img.type = UnityEngine.UI.Image.Type.Sliced; }
            return img;
        }

        public static Text Label(Transform parent, string name, string text, int size, Color color,
                                 TextAnchor align = TextAnchor.UpperLeft, bool bold = false)
        {
            var t = Rect(parent, name).gameObject.AddComponent<Text>();
            t.font = Font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>둥근 버튼. 터치 영역은 최소 44px.</summary>
        public static Button Button(Transform parent, string name, string text, Color bg, Color fg,
                                    Vector2 size, int fontSize, Action onClick)
        {
            var img = Image(parent, name, bg, rounded: true);
            img.raycastTarget = true;
            img.rectTransform.sizeDelta = new Vector2(Mathf.Max(44, size.x), Mathf.Max(44, size.y));
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            btn.colors = colors;
            btn.onClick.AddListener(() => onClick?.Invoke());
            if (!string.IsNullOrEmpty(text))
                Label(img.transform, "Label", text, fontSize, fg, TextAnchor.MiddleCenter, bold: true).rectTransform.Stretch();
            return btn;
        }
    }
}
