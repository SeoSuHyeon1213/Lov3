using NUnit.Framework;
using Rhythm.Gameplay;
using UnityEngine;

namespace Rhythm.Tests
{
    /// <summary>판정 글자가 다음 노트의 길을 가리지 않는지(기본·서클).</summary>
    public sealed class JudgeLabelPlacementTests
    {
        [Test]
        public void Lane_LabelSitsBelowJudgementLine_InsideField()
        {
            foreach (float x in new[] { -1f, -0.5f, 0f, 0.5f, 1f })
            {
                var p = JudgeLabelPlacement.Lane(x);
                Assert.Less(p.y + JudgeLabelPlacement.LabelHalf.y, PlayfieldLayout.LineY, "글자 상자 위쪽이 판정선 아래");
                Assert.Greater(p.y - JudgeLabelPlacement.LabelHalf.y, -PlayfieldLayout.OrthoSize, "화면 아래로 잘리지 않음");
                Assert.LessOrEqual(Mathf.Abs(p.x) + JudgeLabelPlacement.LabelHalf.x, PlayfieldLayout.HalfWidth + 1e-4f, "플레이필드 안");
            }
        }

        [Test]
        public void Circle_LabelAvoidsNextNoteAndPath_ForAllDirections()
        {
            var r = CircleLayout.Radius;
            // 다양한 위치·방향 조합: 다음 원과 두 원을 잇는 길에 겹치지 않아야 한다
            for (float hx = -0.8f; hx <= 0.81f; hx += 0.4f)
                for (float hy = -0.9f; hy <= 0.91f; hy += 0.45f)
                    for (int a = 0; a < 8; a++)
                    {
                        var hit = CircleLayout.ToWorld(hx * CircleLayout.MaxX, hy * CircleLayout.MaxY);
                        var dir = new Vector2(Mathf.Cos(a * Mathf.PI / 4), Mathf.Sin(a * Mathf.PI / 4));
                        var next = hit + dir * 2.2f;
                        if (Mathf.Abs(next.x) > PlayfieldLayout.HalfWidth - r || Mathf.Abs(next.y + 0.35f) > 3.25f - r) continue;
                        var p = JudgeLabelPlacement.Circle(hit, next);
                        Assert.IsFalse(JudgeLabelPlacement.LabelHitsPath(p, next, next, r), $"다음 원과 겹침: hit {hit} next {next} label {p}");
                        Assert.IsFalse(JudgeLabelPlacement.LabelHitsPath(p, Vector2.Lerp(hit, next, 0.5f), next, r), $"다음 원으로 가는 길과 겹침: hit {hit} next {next} label {p}");
                    }
        }

        [Test]
        public void Circle_NoNext_GoesBelow_AndStaysOnScreen()
        {
            var hit = CircleLayout.ToWorld(0, 0);
            Assert.Less(JudgeLabelPlacement.Circle(hit, null).y, hit.y);
            var low = CircleLayout.ToWorld(0, -CircleLayout.MaxY);
            var p = JudgeLabelPlacement.Circle(low, low + Vector2.up * 2f); // 아래가 화면 밖 → 옆으로
            Assert.Greater(p.y - JudgeLabelPlacement.LabelHalf.y, -PlayfieldLayout.OrthoSize);
            Assert.IsFalse(JudgeLabelPlacement.LabelHitsPath(p, low + Vector2.up * 2f, low + Vector2.up * 2f, CircleLayout.Radius));
        }
    }
}
