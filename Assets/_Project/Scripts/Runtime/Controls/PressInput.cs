using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace Rhythm.Controls
{
    /// <summary>
    /// 누름 입력을 "발생 시각"과 함께 모은다. 프레임 시각이 아니라 이벤트 타임스탬프를 쓰기 때문에
    /// 프레임률이 낮아도 판정 시각이 밀리지 않는다.
    ///
    /// - 모바일: EnhancedTouch의 Touch.startTime (손가락마다 따로 들어오므로 동시 입력 가능)
    /// - 에디터/PC 테스트: 마우스 왼쪽, Space, F, J 키
    /// 두 타임스탬프 모두 Time.realtimeSinceStartup과 같은 시간축이다.
    /// </summary>
    public sealed class PressInput : MonoBehaviour
    {
        public struct Press
        {
            public double Realtime;     // realtimeSinceStartup 기준
            public Vector2 ScreenPosition;
            public int FingerId;        // 키보드/마우스는 -1
            /// <summary>자동 검수 등 코드가 넣은 입력. 이런 입력이 섞인 판은 최고 기록을 저장하지 않는다.</summary>
            public bool Synthetic;
        }

        readonly List<Press> pending = new List<Press>();
        InputAction desktopPress;

        void OnEnable()
        {
            EnhancedTouchSupport.Enable();
            Touch.onFingerDown += OnFingerDown;

            desktopPress = new InputAction("DesktopPress", InputActionType.PassThrough);
            desktopPress.AddBinding("<Mouse>/leftButton");
            desktopPress.AddBinding("<Keyboard>/space");
            desktopPress.AddBinding("<Keyboard>/f");
            desktopPress.AddBinding("<Keyboard>/j");
            desktopPress.performed += OnDesktopPress;
            desktopPress.Enable();
        }

        void OnDisable()
        {
            Touch.onFingerDown -= OnFingerDown;
            EnhancedTouchSupport.Disable();

            desktopPress.performed -= OnDesktopPress;
            desktopPress.Disable();
            desktopPress.Dispose();
            desktopPress = null;
        }

        void OnFingerDown(Finger finger)
        {
            var t = finger.currentTouch;
            pending.Add(new Press { Realtime = t.startTime, ScreenPosition = t.startScreenPosition, FingerId = finger.index });
        }

        void OnDesktopPress(InputAction.CallbackContext ctx)
        {
            // PassThrough는 눌림과 뗌 모두에서 호출되므로 눌림만 받는다.
            if (!ctx.ReadValueAsButton()) return;
            Vector2 pos = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;
            pending.Add(new Press { Realtime = ctx.time, ScreenPosition = pos, FingerId = -1 });
        }

        /// <summary>쌓인 입력을 발생 시각 순으로 정렬해 result에 넣고 비운다.</summary>
        public void Drain(List<Press> result)
        {
            pending.Sort((a, b) => a.Realtime.CompareTo(b.Realtime));
            result.AddRange(pending);
            pending.Clear();
        }

        public void Clear() => pending.Clear();

        /// <summary>검수·테스트용 입력을 넣는다(Synthetic 표시). 이후 경로는 실제 입력과 같다.</summary>
        public void Inject(Press press)
        {
            press.Synthetic = true;
            pending.Add(press);
        }
    }
}
