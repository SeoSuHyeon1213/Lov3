using NUnit.Framework;
using Rhythm.Gameplay;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>
    /// 무대 공연자(고스트 NOVA)가 플레이필드 배경 위에서 춤추되 노트·판정선·서클 수축 링을 가리지 않는지:
    /// 그리기 순서, 무대 자리(판정선·입력 띠 밖), 실제 모델의 배치·깊이·발 접지.
    /// </summary>
    public class StageLayoutTests
    {
        [Test]
        public void Layers_PutPerformerBetweenBackgroundAndEveryForegroundElement()
        {
            Assert.Less(StageLayers.Field, StageLayers.FieldShade);
            Assert.Less(StageLayers.FieldShade, StageLayers.PerformerFloor);
            Assert.LessOrEqual(StageLayers.PerformerFloor, StageLayers.PerformerShadow);
            Assert.Less(StageLayers.PerformerShadow, StageLayers.Performer);
            Assert.Less(StageLayers.Performer, StageLayers.PerformerVeil);
            Assert.Less(StageLayers.PerformerVeil, StageLayers.ForegroundMin);
            // 전경: 가이드 ≤ 판정선 번짐 < 판정선 < 기본 노트 < 서클 연결선 < 서클(본체·테두리·수축 링)
            Assert.LessOrEqual(StageLayers.ForegroundMin, StageLayers.Guide);
            Assert.Less(StageLayers.Guide, StageLayers.LineGlow);
            Assert.Less(StageLayers.LineGlow, StageLayers.Line);
            Assert.Less(StageLayers.Line, NoteField.NoteOrder);
            Assert.GreaterOrEqual(CircleField.LinkOrder, StageLayers.ForegroundMin);
            Assert.Greater(CircleField.MinOrder, CircleField.LinkOrder);
        }

        [Test]
        public void StageSpot_IsInsideField_AndAboveJudgeLineAndInputBand()
        {
            Assert.Greater(GhostAvatarView.FloorY, PlayfieldLayout.LineY + 0.3f, "무대 바닥은 판정선(및 그 아래 입력 띠)보다 위");
            Assert.Less(Mathf.Abs(GhostAvatarView.StageX), PlayfieldLayout.HalfWidth * 0.5f, "가운데 또는 약간 옆");
            Assert.Greater(GhostAvatarView.DepthZ, 0f, "모델 깊이는 스프라이트 평면(z=0) 뒤");
            Assert.That(GhostAvatarView.VeilAlpha, Is.InRange(0.2f, 0.8f));
        }

        [Test]
        public void Performer_Model_StaysOnStage_BehindSprites_WithFeetOnFloor()
        {
            var ambientMode = RenderSettings.ambientMode;
            var ambient = RenderSettings.ambientLight;
            var go = new GameObject("PerformerTest");
            GhostAvatarView view = null;
            try
            {
                view = go.AddComponent<GhostAvatarView>();
                view.Build(null);
                if (!view.HasModel) Assert.Ignore("아바타 모델 없음(실루엣 대체 경로)");
                Assert.IsTrue(view.InsideStage, $"루프 경계 {view.PoseSweepBounds}");
                Assert.AreEqual(StageLayers.Performer, view.SortingOrder);
                Assert.AreEqual(3000, view.RenderQueue, "스프라이트와 같은 투명 대기열에서 sortingOrder로 정렬");
                foreach (var sr in view.StageSprites)
                    if (sr != null) Assert.Less(sr.sortingOrder, StageLayers.ForegroundMin, sr.name);
                Assert.Less(view.FacingError, 1f);
                // 루프 여러 자리(세기 최대·후렴)에서 발 접지와 깊이
                for (int k = 0; k < 16; k++)
                {
                    view.Tick(k * 0.5 + 0.25, 1f, 1f);
                    Assert.Less(Mathf.Abs(view.FootGap), 0.01f, $"박 {k * 0.5 + 0.25}");
                    Assert.Greater(view.MainRenderer.transform.position.z, 0f);
                }
            }
            finally
            {
                if (view != null) view.Release();
                Object.DestroyImmediate(go);
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientLight = ambient;
            }
        }
    }
}
