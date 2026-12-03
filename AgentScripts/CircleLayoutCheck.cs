using UnityEditor;
using UnityEngine;
using Rhythm.Core;
using Rhythm.Gameplay;
using Rhythm.Songs;
// 실제 5곡 × 2난이도 채보로 서클 배치를 점검: 범위, 이어지는 노트 간격, 화면에 함께 있는 원끼리의 겹침.
var lib = AssetDatabase.LoadAssetAtPath<SongLibrary>("Assets/_Project/Songs/SongLibrary.asset");
var sb = new System.Text.StringBuilder();
float diam = CircleLayout.Radius * 2f / PlayfieldLayout.HalfWidth;
sb.Append($"maxX={CircleLayout.MaxX:0.000} maxY={CircleLayout.MaxY:0.000} diam={diam:0.000} tol={CircleLayout.TouchTolerance:0.000}\n");
foreach (var e in lib.Playable())
foreach (var diff in new[] { "쉬움", "어려움" })
{
    var c = CirclePattern.Layout(e.Chart.ToChart(diff), e.id, CircleLayout.MaxX, CircleLayout.MaxY);
    double minStep = 9; int overlaps = 0; float mx = 0, my = 0;
    for (int i = 0; i < c.Taps.Count; i++)
    {
        var a = c.Taps[i];
        mx = Mathf.Max(mx, Mathf.Abs(a.X)); my = Mathf.Max(my, Mathf.Abs(a.Y));
        if (i > 0) minStep = System.Math.Min(minStep, Vector2.Distance(new Vector2(a.X, a.Y), new Vector2(c.Taps[i - 1].X, c.Taps[i - 1].Y)));
        // 같은 시점에 화면에 함께 보이는(ApproachTime 안) 원끼리 겹침
        for (int j = i + 1; j < c.Taps.Count && c.Taps[j].Time - a.Time < CircleLayout.ApproachTime; j++)
            if (Vector2.Distance(new Vector2(a.X, a.Y), new Vector2(c.Taps[j].X, c.Taps[j].Y)) < diam) overlaps++;
    }
    sb.Append($"{e.id}/{diff}: n={c.Taps.Count} |x|≤{mx:0.00} |y|≤{my:0.00} minStep={minStep:0.000} overlapPairs={overlaps}\n");
}
return sb.ToString();
