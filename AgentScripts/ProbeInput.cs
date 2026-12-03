using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Rhythm.Controls;
var pi = Object.FindAnyObjectByType<PressInput>();
var pending = (IList)typeof(PressInput).GetField("pending", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pi);
var action = (InputAction)typeof(PressInput).GetField("desktopPress", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(pi);
var mouse = Mouse.current;
int fired = 0;
System.Action<InputAction.CallbackContext> h = c => fired++;
action.performed += h;
InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(1170, 300), buttons = 1 });
{ int f0 = Time.frameCount; await Wait.Until(() => Time.frameCount >= f0 + 3); }
bool pressedNow = mouse.leftButton.isPressed;
int pend = pending.Count;
InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(1170, 300), buttons = 0 });
{ int f0 = Time.frameCount; await Wait.Until(() => Time.frameCount >= f0 + 3); }
action.performed -= h;
return $"mouseDevices={InputSystem.devices.Count} mouse={mouse?.name} enabled={action.enabled} controls={action.controls.Count} pressed={pressedNow} fired={fired} pendingAfter={pend} updateMode={InputSystem.settings.updateMode} bg={InputSystem.settings.backgroundBehavior}";
