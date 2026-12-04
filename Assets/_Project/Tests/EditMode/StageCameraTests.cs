using System.Reflection;
using NUnit.Framework;
using Rhythm.Gameplay;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>
    /// 무대 카메라 연출(StageCamera): 배경 그룹만 NOVA 발밑을 중심으로 확대한다.
    /// 부드러움(시작·끝 속도 0), 중심 고정, 가장자리 미노출(관객 바닥이 확대 후에도 화면을 덮음), 고정 요소(플레이필드 판) 불변,
    /// 확대된 NOVA가 무대(플레이필드 안·판정선 위)에 남는지.
    /// </summary>
    public class StageCameraTests
    {
        static readonly Vector2 Pivot = new Vector2(GhostAvatarView.StageX, GhostAvatarView.FloorY);

        [Test]
        public void Zooms_AreWideToNova_AndOrdered()
        {
            Assert.AreEqual(1f, StageCamera.Wide);
            Assert.Greater(StageCamera.CountdownZoom, StageCamera.Wide);
            Assert.Greater(StageCamera.OutroZoom, StageCamera.CountdownZoom, "곡 종료에서 한 번 더 다가간다");
            Assert.LessOrEqual(StageCamera.OutroZoom, 1.4f, "배경 연출: 크게 튀지 않게");
        }

        [Test]
        public void Move_IsSmooth_KeepsPivotFixed_AndEndsExactly()
        {
            var go = new GameObject("StageCamTest");
            var target = new GameObject("Group").transform;
            try
            {
                var sc = go.AddComponent<StageCamera>();
                sc.Bind(Pivot, target);
                Assert.AreEqual(1f, target.localScale.x);
                Assert.AreEqual(Vector3.zero, target.localPosition);

                const double dur = 1.5;
                sc.MoveTo(StageCamera.CountdownZoom, dur);
                double t0 = sc.MoveEndsAt - dur;
                float prev = 1f;
                var probe = new Vector2(-3f, 2f);
                for (int i = 1; i <= 30; i++)
                {
                    sc.Step(t0 + dur * i / 30.0);
                    Assert.GreaterOrEqual(sc.Zoom, prev - 1e-6f, "단조 증가");
                    prev = sc.Zoom;
                    // 중심은 그대로, 다른 점은 중심에서 멀어진다
                    Assert.Less(Vector2.Distance(target.TransformPoint(Pivot), Pivot), 1e-4f);
                    Assert.Less(Vector2.Distance(target.TransformPoint(probe), sc.Map(probe)), 1e-4f);
                }
                Assert.IsFalse(sc.Moving);
                Assert.AreEqual(StageCamera.CountdownZoom, sc.Zoom, 1e-6f);

                // 시작·끝 속도 0(smootherstep): 첫·마지막 1% 구간의 변화가 평균보다 훨씬 작다
                sc.ResetView();
                sc.MoveTo(StageCamera.CountdownZoom, dur);
                t0 = sc.MoveEndsAt - dur;
                float span = StageCamera.CountdownZoom - 1f;
                sc.Step(t0 + dur * 0.01); float a = sc.Zoom - 1f;
                sc.Step(t0 + dur * 0.99); float b = StageCamera.CountdownZoom - sc.Zoom;
                Assert.Less(a, span * 0.01f * 0.1f);
                Assert.Less(b, span * 0.01f * 0.1f);

                // 일시정지: Hold 뒤에는 시간이 지나도 그대로, 다음 무브는 거기서 이어진다
                sc.ResetView();
                sc.MoveTo(StageCamera.CountdownZoom, dur);
                sc.Hold();
                float held = sc.Zoom;
                sc.Step(sc.MoveEndsAt + 10);
                Assert.AreEqual(held, sc.Zoom);
                sc.MoveTo(StageCamera.OutroZoom, 0.5);
                sc.Step(sc.MoveEndsAt - 0.5 + 1e-4);
                Assert.AreEqual(held, sc.Zoom, 1e-3f, "끊기지 않고 이어진다");

                sc.ResetView();
                Assert.AreEqual(1f, sc.Zoom);
                Assert.AreEqual(Vector3.one, target.localScale);
                Assert.AreEqual(Vector3.zero, target.localPosition);
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(target.gameObject);
            }
        }

        [Test]
        public void PlayingShots_AlternateAndReturnToTheSameViewAfterRewind()
        {
            var go = new GameObject("StageCamTest");
            try
            {
                var camera = go.AddComponent<StageCamera>();
                camera.FramePlay(1, 24);
                var first = camera.Pivot;
                Assert.Greater(first.x, 0);
                camera.FramePlay(9, 24);
                Assert.That(camera.Pivot.x, Is.EqualTo(-first.x).Within(0.001f));
                camera.FramePlay(1, 24);
                Assert.AreEqual(first, camera.Pivot);
                camera.FramePlay(25, 24);
                Assert.AreEqual(StageCamera.CountdownZoom, camera.Zoom);
                Assert.AreEqual(GhostAvatarView.StageX * 0.5f, camera.Pivot.x);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(1)]
        public void Outro_FramesWinnerOrBoth_WithoutRevealingBackdropEdges(int winnerSide)
        {
            var go = new GameObject("StageCamTest");
            try
            {
                var camera = go.AddComponent<StageCamera>();
                camera.Bind(new Vector2(-Pivot.x, Pivot.y));
                var duetPivot = new Vector2(Pivot.x * 0.5f, Pivot.y);
                camera.MoveTo(StageCamera.CountdownZoom, duetPivot, 1);
                camera.Step(camera.MoveEndsAt);
                var winner = new Vector2(winnerSide * Pivot.x, Pivot.y);
                float before = Mathf.Abs(camera.Map(winner).x);
                var winnerPivot = new Vector2(winner.x * 3.5f, Pivot.y);
                camera.MoveTo(StageCamera.OutroZoom, winnerPivot, 1);
                camera.Step(camera.MoveEndsAt - 0.5);
                Assert.That(camera.Pivot.x, Is.EqualTo((duetPivot.x + winnerPivot.x) * 0.5f).Within(0.001f));
                camera.Step(camera.MoveEndsAt);
                Assert.Less(Mathf.Abs(camera.Map(winner).x), before);
                Assert.That(Mathf.Abs(camera.Pivot.x), Is.LessThan(PlayfieldLayout.OrthoSize * 1.33f));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // 전체 화면(세로 긴 폰 ~ 넓은 태블릿)과 16:9 뷰포트
        static readonly float[] Aspects = { 16f / 9f, 2.17f, 1.33f, 2.4f };

        [Test]
        public void Backdrop_NeverRevealsScreenEdge_AndFieldStaysFixed([ValueSource(nameof(Aspects))] float aspect)
        {
            float visibleHalf = PlayfieldLayout.OrthoSize * aspect;
            // 확대(배율 ≥ 1, 중심이 화면 안)의 역상은 원래 화면 안: 화면 네 모서리의 원래 자리가 화면 안
            foreach (float s in new[] { StageCamera.CountdownZoom, StageCamera.OutroZoom })
                foreach (var corner in new[] { new Vector2(-visibleHalf, -PlayfieldLayout.OrthoSize), new Vector2(visibleHalf, PlayfieldLayout.OrthoSize),
                                               new Vector2(-visibleHalf, PlayfieldLayout.OrthoSize), new Vector2(visibleHalf, -PlayfieldLayout.OrthoSize) })
                {
                    var src = Pivot + (corner - Pivot) / s;
                    Assert.That(Mathf.Abs(src.x), Is.LessThanOrEqualTo(visibleHalf + 1e-4f));
                    Assert.That(Mathf.Abs(src.y), Is.LessThanOrEqualTo(PlayfieldLayout.OrthoSize + 1e-4f));
                }

            var stageGo = new GameObject("StageTest");
            var camGo = new GameObject("StageCamTestCam");
            var scGo = new GameObject("StageCamTest");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = true; cam.orthographicSize = PlayfieldLayout.OrthoSize;
                var stage = stageGo.AddComponent<StageView>();
                stage.Build(cam);
                typeof(StageView).GetMethod("RebuildCrowd", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage, new object[] { visibleHalf });
                bool hasSides = visibleHalf - PlayfieldLayout.HalfWidth >= 0.6f;
                Assert.IsTrue(stage.BackdropCovers(visibleHalf), "배율 1");

                var field = stageGo.transform.Find("Field");
                var fieldPos = field.position; var fieldScale = field.lossyScale;
                var sc = scGo.AddComponent<StageCamera>();
                sc.Bind(Pivot, stage.BackdropRoot);
                foreach (float s in new[] { StageCamera.CountdownZoom, StageCamera.OutroZoom })
                {
                    sc.MoveTo(s, 0.1); sc.Step(sc.MoveEndsAt + 1);
                    Assert.AreEqual(s, sc.Zoom, 1e-6f);
                    Assert.IsTrue(stage.BackdropCovers(visibleHalf), $"배율 {s}: 관객 바닥이 화면 좌우·아래 끝까지(가운데 이음 포함)");
                    Assert.AreEqual(fieldPos, field.position, "플레이필드 판(배경·판정선)은 고정");
                    Assert.AreEqual(fieldScale, field.lossyScale);
                }
                if (hasSides)
                {
                    // 연출 중 비율이 바뀌어 관객을 다시 만들어도 연출 변환이 유지된다
                    float zoom = sc.Zoom;
                    foreach (Transform c in stage.BackdropRoot) Object.DestroyImmediate(c.gameObject);
                    typeof(StageView).GetMethod("BuildCrowd", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage, new object[] { visibleHalf });
                    Assert.AreEqual(zoom, stage.BackdropRoot.localScale.x, 1e-6f);
                }
            }
            finally
            {
                Object.DestroyImmediate(scGo);
                Object.DestroyImmediate(stageGo);
                Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void ZoomedPerformer_StaysOnStage_WithFeetOnZoomedFloor()
        {
            var ambientMode = RenderSettings.ambientMode;
            var ambient = RenderSettings.ambientLight;
            var go = new GameObject("PerformerZoomTest");
            var scGo = new GameObject("StageCamTest");
            GhostAvatarView view = null;
            try
            {
                view = go.AddComponent<GhostAvatarView>();
                view.Build(null);
                if (!view.HasModel) Assert.Ignore("아바타 모델 없음(실루엣 대체 경로)");
                var sc = scGo.AddComponent<StageCamera>();
                sc.Bind(Pivot, view.transform);
                var floor1 = view.StageFloorPosition;
                var h1 = view.PoseSweepBounds.size.y;
                foreach (float s in new[] { StageCamera.CountdownZoom, StageCamera.OutroZoom })
                {
                    sc.MoveTo(s, 0.1); sc.Step(sc.MoveEndsAt + 1);
                    Assert.IsTrue(view.InsideStage, $"배율 {s}: 루프 경계 {view.PoseSweepBounds}");
                    Assert.AreEqual(h1 * s, view.PoseSweepBounds.size.y, 1e-3f, "NOVA가 함께 커진다");
                    var floor = view.StageFloorPosition;
                    Assert.Less(Vector2.Distance(floor, sc.Map(floor1)), 1e-4f, "무대 바닥·그림자도 같은 변환");
                    for (int k = 0; k < 8; k++)
                    {
                        view.Tick(k * 0.5 + 0.25, 1f, 1f);
                        Assert.Less(Mathf.Abs(view.FootGap), 0.01f);
                        Assert.AreEqual(GhostAvatarView.FloorY, view.FootWorldY, 0.02f, "발은 바닥(확대 중심 높이)에");
                    }
                }
            }
            finally
            {
                if (view != null) view.Release();
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(scGo);
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientLight = ambient;
            }
        }
    }
}
