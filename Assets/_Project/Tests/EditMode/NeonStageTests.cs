using NUnit.Framework;
using Rhythm.Gameplay;
using Rhythm.UI;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>
    /// 네온 라이브 무대: GPT 비트맵(Art/NeonEdmCover, Art/NeonEdmStage) 적용과 미도착 시 기존 동작,
    /// 진입 화면(커버·글자 없음·모바일 키 안내 숨김·대전 상대 강조), 무대 그림 감광·플레이필드 대비.
    /// </summary>
    public sealed class NeonStageTests
    {
        [Test]
        public void Art_Resources_Load_AsSprites()
        {
            var cover = SongArt.CoverOf("edm");
            var stage = SongArt.Stage();
            Assert.IsNotNull(cover, "Resources/Art/NeonEdmCover");
            Assert.IsNotNull(stage, "Resources/Art/NeonEdmStage");
            Assert.AreEqual(cover.rect.width, cover.rect.height, 1f, "커버는 정사각");
            Assert.Greater(stage.rect.width / stage.rect.height, 1.5f, "무대는 가로 그림");
            Assert.IsNull(SongArt.CoverOf("wave"), "커버가 없는 곡은 null → 그라데이션");
            Assert.IsNull(SongArt.Load("Art/__missing__"), "파일이 없으면 null(예외 없음)");
        }

        [Test]
        public void Entry_ShowsCoverWithoutText_HidesKeysOnMobile_AndFallsBack()
        {
            var canvasGo = new GameObject("EntryTestCanvas", typeof(Canvas));
            try
            {
                var e = new GameObject("Entry").AddComponent<EntryScreen>();
                e.transform.SetParent(canvasGo.transform, false);
                e.Build(e.transform);
                var info = new EntryScreen.Info { Title = "EDM", Meta = "", Style = PlayStyle.Lane, Difficulty = EntryScreen.Hard, BestEasy = "—", BestHard = "—",
                                                  SettingsSummary = "", GhostName = "NOVA", GhostEasy = "957,143", GhostHard = "861,719", Cover = SongArt.CoverOf("edm") };
                EntryScreen.MobileOverride = true;
                e.Show(info);
                Assert.IsTrue(e.CoverShown);
                Assert.IsFalse(e.ArtTextVisible, "커버 위에 임시 문구·곡 이름 없음");
                Assert.IsFalse(e.KeysHintVisible, "모바일: 키보드 안내 숨김");
                StringAssert.StartsWith("목표", e.GhostTargetText);
                StringAssert.Contains("어려움 861,719</color></b>", e.GhostTargetText, "선택 난이도의 상대 점수를 굵게 앞에");
                foreach (var t in e.GetComponentsInChildren<UnityEngine.UI.Text>(true))
                    StringAssert.DoesNotContain("곡 아트 자리", t.text);

                EntryScreen.MobileOverride = false;
                info.Cover = null; info.Difficulty = EntryScreen.Easy;
                e.Show(info);
                Assert.IsFalse(e.CoverShown);
                Assert.IsTrue(e.ArtTextVisible, "커버가 없으면 그라데이션 + 곡 이름");
                Assert.IsTrue(e.KeysHintVisible, "데스크톱: 키보드 안내");
                StringAssert.Contains("쉬움 957,143</color></b>", e.GhostTargetText);
            }
            finally { EntryScreen.MobileOverride = null; Object.DestroyImmediate(canvasGo); }
        }

        [Test]
        public void Stage_Backdrop_IsDimmedBehindEverything_AndOptional()
        {
            var keep = StageView.BackdropSource;
            var stageGo = new GameObject("NeonStageTest");
            var camGo = new GameObject("NeonStageCam");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = true; cam.orthographicSize = PlayfieldLayout.OrthoSize;
                var stage = stageGo.AddComponent<StageView>();
                stage.Build(cam);
                var rebuild = typeof(StageView).GetMethod("RebuildCrowd", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                float half = PlayfieldLayout.OrthoSize * 2.17f;
                rebuild.Invoke(stage, new object[] { half });
                Assert.IsNotNull(stage.Backdrop);
                Assert.Less(stage.Backdrop.sortingOrder, -2, "관객 바닥·후렴 빔보다 뒤");
                Assert.Less(StageView.BackdropTint.maxColorComponent, 0.7f, "감광");
                var field = stageGo.transform.Find("Field").GetComponent<SpriteRenderer>();
                Assert.GreaterOrEqual(field.color.a, 0.9f, "플레이필드 판은 거의 불투명(노트 대비)");
                Assert.IsTrue(stage.BackdropCovers(half));

                StageView.BackdropSource = () => null; // 에셋 미도착
                rebuild.Invoke(stage, new object[] { half });
                Assert.IsNull(stage.Backdrop);
                Assert.AreEqual(1f, field.color.a, 0, "그림이 없으면 기존 불투명 판");
                Assert.IsTrue(stage.BackdropCovers(half));
            }
            finally { StageView.BackdropSource = keep; Object.DestroyImmediate(stageGo); Object.DestroyImmediate(camGo); }
        }

        [Test]
        public void GhostColor_IsPurple_NotTheLateOrange()
        {
            Assert.AreEqual(StageView.BeamB, UiKit.Ghost, "고스트 표시 = 무대 보라 조명");
            Assert.AreNotEqual(UiKit.LateText, UiKit.Ghost);
            Assert.AreNotEqual(UiKit.LateChip, UiKit.Ghost);
        }
    }
}
