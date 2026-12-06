using System.Collections.Generic;
using UnityEngine;

namespace Rhythm.Gameplay
{
    /// <summary>플레이어 캐릭터 한 종류: 모델(Resources), 같은 UV의 의상 마스크, 의상 평균 밝기(색 바꿀 때 명암 기준).</summary>
    public sealed class CharacterDef
    {
        public readonly string Id, Name, Tagline, ModelResource, MaskResource;
        /// <summary>의상 영역 평균 밝기(감마 0~1). 이 밝기의 천이 고른 색 그대로 보이고, 더 밝고 어두운 곳은 명암이 유지된다.</summary>
        public readonly float OutfitLuma;
        /// <summary>선택 화면의 "기본" 색 칸에 보일 원본 의상 대표색.</summary>
        public readonly Color OriginalSwatch;
        public CharacterDef(string id, string name, string tagline, string model, string mask, float outfitLuma, Color originalSwatch)
        { Id = id; Name = name; Tagline = tagline; ModelResource = model; MaskResource = mask; OutfitLuma = outfitLuma; OriginalSwatch = originalSwatch; }

        /// <summary>모델 에셋이 실제로 있는지(없으면 선택 화면에 "준비 중", 무대는 NOVA로 대신).</summary>
        /// <remarks>Humanoid 아바타로 임포트돼 있어야 한다(근육 값으로 춤추므로). 임포트 전 FBX는 준비 중으로 본다.</remarks>
        public bool Available => PlayerLook.AvailabilityOverride != null ? PlayerLook.AvailabilityOverride(this) : HasHumanoidModel(ModelResource);

        public static bool HasHumanoidModel(string resource)
        {
            var prefab = Resources.Load<GameObject>(resource);
            if (prefab == null) return false;
            var animator = prefab.GetComponentInChildren<Animator>();
            return animator != null && animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman;
        }
    }

    /// <summary>의상 색 프리셋. Original이면 원본 텍스처 그대로(색 바꾸기 없음).</summary>
    public readonly struct OutfitPreset
    {
        public readonly string Id, Name;
        public readonly Color Color;
        public bool Original => Id == PlayerLook.OriginalOutfit;
        public OutfitPreset(string id, string name, Color color) { Id = id; Name = name; Color = color; }
    }

    /// <summary>의상 부위: 마스크 R = 상의, G = 하의.</summary>
    public enum OutfitPart { Top, Bottom }

    /// <summary>상의·하의 색 조합. 둘 다 기본이면 원본 그대로(색 바꾸기 없음).</summary>
    public readonly struct OutfitLook
    {
        public readonly OutfitPreset Top, Bottom;
        public OutfitLook(OutfitPreset top, OutfitPreset bottom) { Top = top; Bottom = bottom; }
        public bool Original => Top.Original && Bottom.Original;
        public OutfitPreset this[OutfitPart part] => part == OutfitPart.Top ? Top : Bottom;
        public OutfitLook With(OutfitPart part, OutfitPreset p) => part == OutfitPart.Top ? new OutfitLook(p, Bottom) : new OutfitLook(Top, p);
        /// <summary>"cobalt"(같은 색) 또는 "crimson/cobalt"(상의/하의).</summary>
        public string Id => Top.Id == Bottom.Id ? Top.Id : $"{Top.Id}/{Bottom.Id}";
        /// <summary>"코발트" 또는 "크림슨·코발트"(상의·하의).</summary>
        public string Name => Top.Id == Bottom.Id ? Top.Name : $"{Top.Name}·{Bottom.Name}";
        /// <summary>한 색을 상의·하의 모두에(예전 단일 색 저장값·검수 편의).</summary>
        public static implicit operator OutfitLook(OutfitPreset p) => new OutfitLook(p, p);
    }

    /// <summary>
    /// 플레이어 캐릭터와 의상 색 선택(PlayerPrefs, 재실행 후에도 유지). 바꿀 때마다 바로 저장한다.
    /// - 캐릭터: 문자열 id(player_character). 모르는 id·에셋 없는 캐릭터는 NOVA로 읽는다.
    /// - 의상 색: 캐릭터마다 상의·하의 따로(player_outfit_top_&lt;id&gt;, player_outfit_bottom_&lt;id&gt;). 모르는 id는 기본(원본).
    ///   부위 값이 없으면 예전 단일 색 저장값(player_outfit_&lt;id&gt;)을 그 부위의 초기값으로 쓴다.
    /// 고스트 NOVA는 이 설정과 무관하게 언제나 원본 모습이다. 판정·타이밍·기록 키와도 무관하다(그림만).
    /// </summary>
    public static class PlayerLook
    {
        public const string CharacterKey = "player_character";
        /// <summary>예전 단일 색 키(읽기 전용 초기값). 새 저장은 부위 키에만 한다.</summary>
        public const string OutfitKeyPrefix = "player_outfit_";
        public const string TopKeyPrefix = "player_outfit_top_", BottomKeyPrefix = "player_outfit_bottom_";
        public static string KeyOf(CharacterDef c, OutfitPart part) => (part == OutfitPart.Top ? TopKeyPrefix : BottomKeyPrefix) + c.Id;
        public const string OriginalOutfit = "original";
        public const string DefaultCharacter = "nova";

        public static readonly CharacterDef[] Characters =
        {
            new CharacterDef("nova", "NOVA", "보라 머리 · 테크 재킷", GhostAvatarView.ModelResource, "Avatars/lov3_dancer_v1_outfit_mask", 0.27f, new Color(0.36f, 0.33f, 0.45f)),
            new CharacterDef("rio", "RIO", "봄버 재킷 · 카고 팬츠", "Avatars/lov3_dancer_v2", "Avatars/lov3_dancer_v2_outfit_mask", 0.78f, new Color(0.90f, 0.86f, 0.79f)),
        };

        /// <summary>기본 포함 4가지. 무대 양옆 조명(청록·보라)과 겹치지 않는 색.</summary>
        public static readonly OutfitPreset[] Outfits =
        {
            new OutfitPreset(OriginalOutfit, "기본", Color.white),
            new OutfitPreset("crimson", "크림슨", new Color(0.88f, 0.22f, 0.32f)),
            new OutfitPreset("cobalt", "코발트", new Color(0.22f, 0.45f, 0.95f)),
            new OutfitPreset("gold", "골드", new Color(0.95f, 0.70f, 0.20f)),
        };

        /// <summary>검수용: 에셋 유무를 대신 정한다(null = Resources로 확인).</summary>
        public static System.Func<CharacterDef, bool> AvailabilityOverride;

        public static CharacterDef Find(string id)
        {
            foreach (var c in Characters) if (c.Id == id) return c;
            return null;
        }

        public static CharacterDef Default => Find(DefaultCharacter);

        public static OutfitPreset FindOutfit(string id)
        {
            foreach (var o in Outfits) if (o.Id == id) return o;
            return Outfits[0];
        }

        /// <summary>저장된 캐릭터(에셋이 없거나 모르는 id면 NOVA).</summary>
        public static CharacterDef Character
        {
            get
            {
                var c = Find(PlayerPrefs.GetString(CharacterKey, DefaultCharacter));
                return c != null && c.Available ? c : Default;
            }
            set
            {
                if (value == null || !value.Available) return;
                PlayerPrefs.SetString(CharacterKey, value.Id);
                PlayerPrefs.Save();
            }
        }

        /// <summary>캐릭터의 상의·하의 색(부위 값 → 예전 단일 색 → 기본).</summary>
        public static OutfitLook OutfitOf(CharacterDef c)
        {
            string legacy = PlayerPrefs.GetString(OutfitKeyPrefix + c.Id, OriginalOutfit);
            return new OutfitLook(FindOutfit(PlayerPrefs.GetString(KeyOf(c, OutfitPart.Top), legacy)),
                                  FindOutfit(PlayerPrefs.GetString(KeyOf(c, OutfitPart.Bottom), legacy)));
        }

        /// <summary>한 부위의 색을 저장한다(다른 부위는 지금 보이는 값으로 함께 굳힌다).</summary>
        public static void SetOutfit(CharacterDef c, OutfitPart part, OutfitPreset o) => SetOutfit(c, OutfitOf(c).With(part, o));

        /// <summary>상의·하의를 함께 저장한다(OutfitPreset 하나를 넘기면 둘 다 그 색).</summary>
        public static void SetOutfit(CharacterDef c, OutfitLook look)
        {
            PlayerPrefs.SetString(KeyOf(c, OutfitPart.Top), look.Top.Id);
            PlayerPrefs.SetString(KeyOf(c, OutfitPart.Bottom), look.Bottom.Id);
            PlayerPrefs.Save();
        }

        public static OutfitLook Outfit => OutfitOf(Character);

        /// <summary>"NOVA · 코발트" / "NOVA · 크림슨·코발트"</summary>
        public static string Summary => $"{Character.Name} · {Outfit.Name}";

        /// <summary>검수용: 저장값 지우기.</summary>
        public static void Clear()
        {
            PlayerPrefs.DeleteKey(CharacterKey);
            foreach (var c in Characters)
            {
                PlayerPrefs.DeleteKey(OutfitKeyPrefix + c.Id);
                PlayerPrefs.DeleteKey(KeyOf(c, OutfitPart.Top));
                PlayerPrefs.DeleteKey(KeyOf(c, OutfitPart.Bottom));
            }
            PlayerPrefs.Save();
        }

        /// <summary>저장 키 전체(검수 스크립트가 사용자 값을 보관·복원할 때).</summary>
        public static IEnumerable<string> AllKeys()
        {
            yield return CharacterKey;
            foreach (var c in Characters) { yield return OutfitKeyPrefix + c.Id; yield return KeyOf(c, OutfitPart.Top); yield return KeyOf(c, OutfitPart.Bottom); }
        }

        public static IEnumerable<CharacterDef> AvailableCharacters()
        {
            foreach (var c in Characters) if (c.Available) yield return c;
        }
    }
}
