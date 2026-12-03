using System.Linq;
using System.Reflection;
using UnityEngine;
using Rhythm.Core;
using Rhythm.Gameplay;
var pc = Object.FindAnyObjectByType<PlayController>();
var session = (TapJudgeSession)typeof(PlayController).GetField("session", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pc);
var chart = (Chart)typeof(PlayController).GetField("chart", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pc);
return $"stray={session.StrayPresses} | " + string.Join("; ", session.History.Take(30).Select(r => $"#{r.NoteIndex}@{chart.Taps[r.NoteIndex].Time:0.00}x{chart.Taps[r.NoteIndex].X:0.00} {r.Grade} {r.Delta*1000:+0;-0}"));
