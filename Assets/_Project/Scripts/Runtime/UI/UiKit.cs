using System;
using Rhythm.Gameplay;
using UnityEngine;
using UnityEngine.UI;

namespace Rhythm.UI
{
    /// <summary>
    /// 코드로 uGUI를 조립하는 도우미와 화면 공통 디자인 토큰. 좌표는 캔버스 기준 px(기준 높이 554).
    ///
    /// 디자인 토큰(모든 화면이 이것만 쓴다)
    ///   글꼴   Pretendard Medium(본문) / Bold(강조). 없으면 Unity 내장 LegacyRuntime.
    ///   글자   Display 44 · Title 26 · Heading 17 · Body 14 · Caption 12
    ///   버튼   Primary(청록 채움, 높이 56) · Secondary(표면 + 테두리, 48) · Ghost(글자만, 44). 터치 최소 44px.
    ///   패널   Surface 둥근 사각형 + 1px Line 테두리. 플레이 중 입력 영역 위에는 패널을 두지 않는다.
    ///   색 역할 Bg · Surface · Raised · Line · Text · Muted · Subtle · Accent(입력·주 동작·선택) · Early(빠름) · Late(늦음)
    /// </summary>
    public static class UiKit
    {
        // ---------- 글꼴 ----------
        static Font regular, bold;
        static bool fontsLoaded;

        static void LoadFonts()
        {
            if (fontsLoaded) return;
            fontsLoaded = true;
            regular = Resources.Load<Font>("Fonts/Pretendard-Medium");
            bold = Resources.Load<Font>("Fonts/Pretendard-Bold");
            var legacy = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (regular == null) regular = legacy;
            if (bold == null) bold = regular;
        }

        public static Font Font { get { LoadFonts(); return regular; } }
        public static Font BoldFont { get { LoadFonts(); return bold; } }
        /// <summary>프로젝트 한글 글꼴(Pretendard)을 쓰는지. false면 내장 글꼴로 되돌아간 상태.</summary>
        public static bool HasProjectFont { get { LoadFonts(); return regular != null && regular.name.StartsWith("Pretendard"); } }

        // ---------- 글자 크기 ----------
        public const int Display = 44, Title = 26, Heading = 17, Body = 14, Caption = 12;

        // ---------- 버튼 높이 ----------
        public const float PrimaryH = 56, SecondaryH = 48, GhostH = 44;

        // ---------- 색 역할 ----------
        public static readonly Color Bg = SpriteFactory.Hex("#15131d");
        public static readonly Color Surface = SpriteFactory.Hex("#1e1b2a");
        public static readonly Color Raised = SpriteFactory.Hex("#2a2540");
        public static readonly Color Line = SpriteFactory.Hex("#3a3452");
        public static readonly Color Text = SpriteFactory.Hex("#ece9f4");
        public static readonly Color Muted = SpriteFactory.Hex("#a49dbd");
        public static readonly Color Subtle = SpriteFactory.Hex("#6f6888");
        public static readonly Color Accent = SpriteFactory.Hex("#3fd0c9");
        public static readonly Color Ink = SpriteFactory.Hex("#15131d");
        public static readonly Color EarlyText = SpriteFactory.Hex("#7fbcff");
        public static readonly Color LateText = SpriteFactory.Hex("#ffb36b");
        public static readonly Color Scrim = new Color(0.04f, 0.03f, 0.07f, 0.92f);

        // 예전 이름(기존 화면 코드 호환)
        public static readonly Color Panel = SpriteFactory.Hex("#221e31");
        public static readonly Color PanelLine = Line;
        public static readonly Color LateChip = SpriteFactory.Hex("#ff9f45");
        /// <summary>고스트(NOVA) 정체성: 무대 오른쪽 보라 조명과 같은 색. 주황(늦음·뒤짐)과 겹치지 않게 고스트 표시에만 쓴다.</summary>
        public static readonly Color Ghost = SpriteFactory.Hex("#b18cff");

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

        /// <summary>패널: 둥근 표면 + 1px 테두리.</summary>
        public static Image PanelBox(Transform parent, string name, Color? fill = null)
        {
            var img = Image(parent, name, fill ?? Surface, rounded: true);
            Outline(img, Line);
            return img;
        }

        public static void Outline(Graphic g, Color color)
        {
            if (!g.TryGetComponent<Outline>(out var o)) o = g.gameObject.AddComponent<Outline>();
            o.effectColor = color;
            o.effectDistance = new Vector2(1, -1);
        }

        public static Text Label(Transform parent, string name, string text, int size, Color color,
                                 TextAnchor align = TextAnchor.UpperLeft, bool bold = false)
        {
            var t = Rect(parent, name).gameObject.AddComponent<Text>();
            t.font = bold ? BoldFont : Font;
            // 굵은 글꼴 파일이 있으면 합성 굵기를 쓰지 않는다(획이 뭉개짐)
            t.fontStyle = bold && BoldFont == Font ? FontStyle.Bold : FontStyle.Normal;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.raycastTarget = false;
            return t;
        }

        public enum ButtonKind { Primary, Secondary, Ghost }

        /// <summary>토큰 버튼. Primary = 주 동작(한 화면에 하나), Secondary = 보조, Ghost = 덜 중요한 동작.</summary>
        public static Button Button(Transform parent, string name, string text, ButtonKind kind, Vector2 size, Action onClick, int fontSize = 0)
        {
            Color bg = kind == ButtonKind.Primary ? Accent : kind == ButtonKind.Secondary ? Panel : new Color(1, 1, 1, 0.001f);
            Color fg = kind == ButtonKind.Primary ? Ink : kind == ButtonKind.Secondary ? Text : Muted;
            int fs = fontSize > 0 ? fontSize : kind == ButtonKind.Primary ? 17 : kind == ButtonKind.Secondary ? 15 : 14;
            return Button(parent, name, text, bg, fg, size, fs, onClick);
        }

        /// <summary>둥근 버튼. 터치 영역은 최소 44px. 표면색(Panel) 버튼에는 테두리를 붙여 보조 버튼으로 통일한다.</summary>
        public static Button Button(Transform parent, string name, string text, Color bg, Color fg,
                                    Vector2 size, int fontSize, Action onClick)
        {
            var img = Image(parent, name, bg, rounded: true);
            img.raycastTarget = true;
            img.rectTransform.sizeDelta = new Vector2(Mathf.Max(44, size.x), Mathf.Max(44, size.y));
            if (bg == Panel) Outline(img, Line);
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            colors.disabledColor = new Color(1, 1, 1, 0.5f);
            btn.colors = colors;
            btn.onClick.AddListener(() => onClick?.Invoke());
            if (!string.IsNullOrEmpty(text))
                Label(img.transform, "Label", text, fontSize, fg, TextAnchor.MiddleCenter, bold: true).rectTransform.Stretch();
            return btn;
        }

        /// <summary>버튼의 종류(색)를 바꾼다(선택된 난이도를 주 동작으로 보이게 할 때).</summary>
        public static void SetKind(Button b, ButtonKind kind)
        {
            var img = (Image)b.targetGraphic;
            img.color = kind == ButtonKind.Primary ? Accent : kind == ButtonKind.Secondary ? Panel : new Color(1, 1, 1, 0.001f);
            if (img.TryGetComponent<Outline>(out var o)) o.enabled = kind == ButtonKind.Secondary;
            else if (kind == ButtonKind.Secondary) Outline(img, Line);
            var label = b.GetComponentInChildren<Text>();
            if (label != null) label.color = kind == ButtonKind.Primary ? Ink : kind == ButtonKind.Secondary ? Text : Muted;
        }

        /// <summary>m:ss</summary>
        public static string Clock(double seconds)
        {
            if (seconds < 0) seconds = 0;
            int s = (int)Math.Floor(seconds + 1e-6);
            return $"{s / 60}:{s % 60:00}";
        }
    }
}
