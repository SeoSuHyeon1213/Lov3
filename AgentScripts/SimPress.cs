using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Rhythm.Timing;

// 박자에 맞춰 Space 이벤트를 넣고, 넣은 순간의 곡 시간과 목표 시각의 차이(=시뮬레이션 자체 지연)를 기록한다.
var clock = Object.FindAnyObjectByType<SongClock>();
var kb = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
InputSystem.QueueStateEvent(kb, new KeyboardState(Key.R)); InputSystem.QueueStateEvent(kb, new KeyboardState());
await Wait.Until(() => clock.Now < 0.5);
var sb = new System.Text.StringBuilder();
for (int i = 0; i < 8; i++)
{
    double target = 2.0 + i * 0.5;
    await Wait.Until(() => clock.Now >= target);
    double at = clock.Now;
    InputSystem.QueueStateEvent(kb, new KeyboardState(Key.Space));
    sb.Append($"#{i} queued +{(at - target) * 1000:0.0}ms; ");
    await Wait.Until(() => clock.Now >= target + 0.1);
    InputSystem.QueueStateEvent(kb, new KeyboardState());
}
return sb.ToString();
