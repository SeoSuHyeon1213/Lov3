using System;
using System.Collections.Generic;
using Rhythm.Gameplay;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Rhythm.UI
{
    /// <summary>
    /// 캐릭터 선택 화면(진입 화면 → "내 캐릭터"): 왼쪽 3D 미리보기(가로로 끌어 돌리기, "정면" 버튼),
    /// 오른쪽 캐릭터 카드(NOVA·RIO), 부위 탭(상의·하의, 각 탭에 지금 색 점과 이름), 고른 부위의 색 4칸, 아래 완료.
    ///
    /// 동선: 탭으로 부위를 고르고 색 칸을 누르면 그 부위만 바뀌어 바로 저장·미리보기에 반영된다 → 완료(또는 Esc·Enter).
    /// 좁은 화면(16:9)에서도 두 탭이 늘 두 부위의 현재 색을 보이고, 바꾸는 중인 탭은 청록 테두리 + "바꾸는 중" 표시로 구분한다.
    /// 미리보기 드래그는 미리보기 칸이 받으므로(누른 곳 = 미리보기) 손을 다른 버튼 위에서 떼도 그 버튼이 눌리지 않는다.
    /// 에셋이 없는 캐릭터는 "준비 중"으로 눌리지 않는다. 이 클래스는 표시만 한다. 저장과 무대 반영은 PlayController가 한다.
    /// </summary>
    public sealed class CharacterPanel : MonoBehaviour
    {
        public const float CardW = 720, CardH = 468;
        /// <summary>미리보기 드래그: 캔버스 단위 1px당 회전(도).</summary>
        public const float DegreesPerUnit = 0.6f;
        public event Action<CharacterDef> CharacterPicked;
        public event Action<OutfitPreset> OutfitPicked;
        public event Action<OutfitPart> PartPicked;
        /// <summary>미리보기 가로 드래그(도, 오른쪽으로 끌면 +).</summary>
        public event Action<float> PreviewDragged;
        public event Action FrontRequested;
        public event Action CloseRequested;

        GameObject root;
        RawImage preview;
        Text previewName, previewEmpty;
        readonly List<(CharacterDef def, Button btn, Text status)> cards = new List<(CharacterDef, Button, Text)>();
        readonly List<(OutfitPreset preset, Button btn, Image dot, Text label)> swatches = new List<(OutfitPreset, Button, Image, Text)>();
        readonly Dictionary<OutfitPart, (Button btn, Image dot, Text value, Text state)> tabs = new Dictionary<OutfitPart, (Button, Image, Text, Text)>();

        public bool IsOpen => root != null && root.activeSelf;
        public RectTransform Card { get; private set; }
        public RawImage Preview => preview;
        public Button DoneButton { get; private set; }
        public Button FrontButton { get; private set; }
        public Button CardButton(string id) => cards.Find(c => c.def.Id == id).btn;
        public Button SwatchButton(string id) => swatches.Find(s => s.preset.Id == id).btn;
        public Button PartButton(OutfitPart p) => tabs[p].btn;
        /// <summary>탭 글자(검수용): "상의  크림슨 · 바꾸는 중"</summary>
        public string PartText(OutfitPart p) => $"{tabs[p].value.text} {tabs[p].state.text}".Trim();

        public void Build(Transform canvas)
        {
            var bg = UiKit.Image(canvas, "CharacterOverlay", UiKit.Scrim);
            bg.raycastTarget = true;
            bg.rectTransform.Stretch();
            root = bg.gameObject;

            Card = UiKit.PanelBox(root.transform, "Card").rectTransform
                .Place(new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(CardW, CardH));
            Card.pivot = new Vector2(0.5f, 0.5f);

            UiKit.Label(Card, "Title", "내 캐릭터", 24, UiKit.Text, TextAnchor.UpperLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(32, -26), new Vector2(300, 32));
            UiKit.Label(Card, "GhostNote", "대전 상대 NOVA(고스트)는 원래 모습으로 나옵니다", 12, UiKit.Ghost, TextAnchor.UpperRight)
                .rectTransform.Place(new Vector2(1, 1), new Vector2(-32, -36), new Vector2(360, 18));

            // 미리보기: 둥근 칸 + 바닥 빛(무대 플레이어 쪽 청록) + 3D 렌더. 칸 전체가 드래그 영역.
            var frame = UiKit.Image(Card, "PreviewFrame", UiKit.Raised, rounded: true).rectTransform
                .Place(new Vector2(0, 1), new Vector2(32, -76), new Vector2(256, 360));
            var floor = UiKit.Image(frame, "Floor", new Color(UiKit.Accent.r, UiKit.Accent.g, UiKit.Accent.b, 0.28f));
            floor.sprite = SpriteFactory.SoftDisc;
            floor.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0, 44), new Vector2(200, 40)).pivot = new Vector2(0.5f, 0.5f);
            preview = UiKit.Rect(frame, "Preview").gameObject.AddComponent<RawImage>();
            preview.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, 0), new Vector2(256, 332));
            previewEmpty = UiKit.Label(frame, "Empty", "모델 준비 중", UiKit.Body, UiKit.Subtle, TextAnchor.MiddleCenter);
            previewEmpty.rectTransform.Stretch();
            previewName = UiKit.Label(frame, "Name", "", UiKit.Caption, UiKit.Muted, TextAnchor.UpperLeft, bold: true);
            previewName.rectTransform.Place(new Vector2(0, 1), new Vector2(12, -10), new Vector2(232, 16));
            var drag = UiKit.Image(frame, "DragArea", new Color(1, 1, 1, 0.001f));
            drag.raycastTarget = true;
            drag.rectTransform.Stretch();
            var area = drag.gameObject.AddComponent<PreviewDragArea>();
            area.Dragged += units => PreviewDragged?.Invoke(units * DegreesPerUnit);
            UiKit.Label(frame, "DragHint", "↔ 끌어서 돌리기", 11, UiKit.Subtle, TextAnchor.MiddleLeft)
                .rectTransform.Place(new Vector2(0, 0), new Vector2(12, 16), new Vector2(120, 18));
            FrontButton = UiKit.Button(frame, "Front", "정면", UiKit.ButtonKind.Secondary, new Vector2(72, 44), () => FrontRequested?.Invoke(), 13);
            ((RectTransform)FrontButton.transform).Place(new Vector2(1, 0), new Vector2(-8, 6), new Vector2(72, 44));

            // 오른쪽 열
            const float X = 316;
            Caption(Card, "캐릭터", X, -82);
            for (int i = 0; i < PlayerLook.Characters.Length; i++)
            {
                var def = PlayerLook.Characters[i];
                var b = UiKit.Button(Card, "Char_" + def.Id, null, UiKit.ButtonKind.Secondary, new Vector2(180, 88), () => CharacterPicked?.Invoke(def));
                ((RectTransform)b.transform).Place(new Vector2(0, 1), new Vector2(X + i * 192, -106), new Vector2(180, 88));
                UiKit.Label(b.transform, "Name", def.Name, 22, UiKit.Text, TextAnchor.UpperLeft, bold: true)
                    .rectTransform.Place(new Vector2(0, 1), new Vector2(16, -14), new Vector2(150, 28));
                UiKit.Label(b.transform, "Tag", def.Tagline, 12, UiKit.Muted, TextAnchor.UpperLeft)
                    .rectTransform.Place(new Vector2(0, 1), new Vector2(16, -46), new Vector2(150, 16));
                var status = UiKit.Label(b.transform, "Status", "", 12, UiKit.Accent, TextAnchor.UpperLeft, bold: true);
                status.rectTransform.Place(new Vector2(0, 1), new Vector2(16, -64), new Vector2(150, 16));
                cards.Add((def, b, status));
            }

            // 부위 탭: 두 부위의 지금 색을 늘 보이고, 바꾸는 중인 탭을 강조
            Caption(Card, "의상 색  ·  부위를 고르고 색을 누르세요", X, -210);
            int t = 0;
            foreach (var part in new[] { OutfitPart.Top, OutfitPart.Bottom })
            {
                var p = part;
                var b = UiKit.Button(Card, "Part_" + part, null, UiKit.ButtonKind.Secondary, new Vector2(180, 52), () => PartPicked?.Invoke(p));
                ((RectTransform)b.transform).Place(new Vector2(0, 1), new Vector2(X + t++ * 192, -230), new Vector2(180, 52));
                UiKit.Label(b.transform, "Part", part == OutfitPart.Top ? "상의" : "하의", 15, UiKit.Text, TextAnchor.MiddleLeft, bold: true)
                    .rectTransform.Place(new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(40, 22)).pivot = new Vector2(0, 0.5f);
                var dot = UiKit.Image(b.transform, "Dot", Color.white);
                dot.sprite = SpriteFactory.Circle;
                dot.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(58, 0), new Vector2(16, 16)).pivot = new Vector2(0, 0.5f);
                var value = UiKit.Label(b.transform, "Value", "", 14, UiKit.Text, TextAnchor.MiddleLeft, bold: true);
                value.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(80, 7), new Vector2(96, 18)).pivot = new Vector2(0, 0.5f);
                var state = UiKit.Label(b.transform, "State", "", 11, UiKit.Accent, TextAnchor.MiddleLeft, bold: true);
                state.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(80, -10), new Vector2(96, 14)).pivot = new Vector2(0, 0.5f);
                tabs[part] = (b, dot, value, state);
            }

            for (int i = 0; i < PlayerLook.Outfits.Length; i++)
            {
                var preset = PlayerLook.Outfits[i];
                var b = UiKit.Button(Card, "Outfit_" + preset.Id, null, UiKit.ButtonKind.Secondary, new Vector2(87, 66), () => OutfitPicked?.Invoke(preset));
                ((RectTransform)b.transform).Place(new Vector2(0, 1), new Vector2(X + i * 95, -292), new Vector2(87, 66));
                var dot = UiKit.Image(b.transform, "Dot", preset.Color);
                dot.sprite = SpriteFactory.Circle;
                dot.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -8), new Vector2(26, 26)).pivot = new Vector2(0.5f, 1);
                var label = UiKit.Label(b.transform, "Name", $"{preset.Name} <size=10>{i + 1}</size>", 13, UiKit.Muted, TextAnchor.UpperCenter, bold: true);
                label.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, -40), new Vector2(84, 18)).pivot = new Vector2(0.5f, 1);
                swatches.Add((preset, b, dot, label));
            }

            DoneButton = UiKit.Button(Card, "Done", "완료", UiKit.ButtonKind.Primary, new Vector2(180, UiKit.PrimaryH), () => CloseRequested?.Invoke());
            ((RectTransform)DoneButton.transform).Place(new Vector2(1, 0), new Vector2(-32, 28), new Vector2(180, UiKit.PrimaryH));
            UiKit.Label(Card, "Keys", "←→ 캐릭터 · Tab 부위 · 1~4 색 · R 정면", 12, UiKit.Subtle, TextAnchor.MiddleRight)
                .rectTransform.Place(new Vector2(1, 0), new Vector2(-224, 28 + UiKit.PrimaryH / 2 - 9), new Vector2(200, 18));
            UiKit.Label(Card, "OutfitNote", "의상만 바뀌고 피부·머리·눈·신발은 그대로입니다. 고르면 바로 저장됩니다.", 11, UiKit.Muted, TextAnchor.UpperLeft)
                .rectTransform.Place(new Vector2(0, 0), new Vector2(X, 90), new Vector2(372, 16));

            root.SetActive(false);
        }

        static void Caption(Transform parent, string text, float x, float y)
            => UiKit.Label(parent, "Caption_" + text, text, UiKit.Caption, UiKit.Muted, TextAnchor.UpperLeft, bold: true)
                .rectTransform.Place(new Vector2(0, 1), new Vector2(x, y), new Vector2(372, 16));

        /// <summary>선택 상태를 그린다. previewTexture가 null이면 "모델 준비 중".</summary>
        public void Show(CharacterDef selected, OutfitLook look, OutfitPart editing, Texture previewTexture)
        {
            foreach (var (def, btn, status) in cards)
            {
                bool available = def.Available;
                btn.interactable = available;
                status.text = !available ? "준비 중" : def == selected ? "선택됨" : "";
                status.color = available ? UiKit.Accent : UiKit.Subtle;
                SetSelected(btn, def == selected);
            }
            foreach (var kv in tabs)
            {
                var preset = look[kv.Key];
                bool on = kv.Key == editing;
                kv.Value.dot.color = preset.Original ? selected.OriginalSwatch : preset.Color;
                kv.Value.value.text = preset.Name;
                kv.Value.state.text = on ? "바꾸는 중" : "";
                SetSelected(kv.Value.btn, on);
            }
            var current = look[editing];
            foreach (var (preset, btn, dot, label) in swatches)
            {
                dot.color = preset.Original ? selected.OriginalSwatch : preset.Color;
                bool on = preset.Id == current.Id;
                SetSelected(btn, on);
                label.color = on ? UiKit.Text : UiKit.Muted;
            }
            previewName.text = $"{selected.Name} · {look.Name}";
            preview.texture = previewTexture;
            preview.gameObject.SetActive(previewTexture != null);
            previewEmpty.gameObject.SetActive(previewTexture == null);
            FrontButton.gameObject.SetActive(previewTexture != null);
            root.SetActive(true);
        }

        /// <summary>선택된 칸: 청록 2px 테두리 + 밝은 표면(진입 화면 모드 칸과 같은 규칙).</summary>
        static void SetSelected(Button b, bool on)
        {
            var img = (Image)b.targetGraphic;
            img.color = on ? UiKit.Raised : UiKit.Panel;
            if (!img.TryGetComponent<Outline>(out var o)) o = img.gameObject.AddComponent<Outline>();
            o.enabled = true;
            o.effectColor = on ? UiKit.Accent : UiKit.Line;
            o.effectDistance = on ? new Vector2(2, -2) : new Vector2(1, -1);
        }

        public void Hide() { if (root != null) root.SetActive(false); }
    }

    /// <summary>
    /// 미리보기 드래그 영역: 가로로 끈 거리(캔버스 단위)를 알린다. 누른 곳이 이 영역이면 드래그·클릭 이벤트가 모두 여기로 오므로
    /// 손가락·마우스를 다른 버튼 위에서 떼도 그 버튼은 눌리지 않는다(EventSystem의 누름 대상 = 이 영역).
    /// </summary>
    public sealed class PreviewDragArea : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        public event Action<float> Dragged;
        public bool Dragging { get; private set; }
        Canvas canvas;

        public void OnPointerDown(PointerEventData e) { } // 누름 대상이 되기 위해 받는다
        public void OnBeginDrag(PointerEventData e) => Dragging = true;
        public void OnEndDrag(PointerEventData e) => Dragging = false;
        public void OnPointerClick(PointerEventData e) { } // 끌지 않은 탭: 아무것도 하지 않는다

        public void OnDrag(PointerEventData e)
        {
            if (canvas == null) canvas = GetComponentInParent<Canvas>().rootCanvas;
            float scale = canvas != null && canvas.scaleFactor > 0 ? canvas.scaleFactor : 1f;
            Dragged?.Invoke(e.delta.x / scale);
        }
    }
}
