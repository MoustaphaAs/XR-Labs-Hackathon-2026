using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace TrafficDemo
{
    // Desktop keyboard and mouse through whichever input backend the project has enabled (Player > Active Input Handling).
    // Never used for orders in LIVE_XR: the runner only reads it to move the synthetic rehearsal body.
    public static class DeskInput
    {
#if ENABLE_INPUT_SYSTEM
        static Key Map(KeyCode k) => k switch
        {
            KeyCode.Alpha1 => Key.Digit1, KeyCode.Alpha2 => Key.Digit2, KeyCode.Alpha3 => Key.Digit3, KeyCode.Alpha4 => Key.Digit4, KeyCode.Alpha5 => Key.Digit5,
            KeyCode.Escape => Key.Escape, KeyCode.Return => Key.Enter, KeyCode.KeypadEnter => Key.NumpadEnter, KeyCode.Tab => Key.Tab,
            KeyCode.UpArrow => Key.UpArrow, KeyCode.DownArrow => Key.DownArrow,
            KeyCode.F1 => Key.F1, KeyCode.F2 => Key.F2, KeyCode.F3 => Key.F3,
            >= KeyCode.A and <= KeyCode.Z => Key.A + (k - KeyCode.A),
            _ => Key.None
        };
        public static bool Down(KeyCode k) { var kb = Keyboard.current; var key = Map(k); return kb != null && key != Key.None && kb[key].wasPressedThisFrame; }
        public static bool AnyDown => Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame;
        public static Vector3 MousePosition => Mouse.current != null ? (Vector3)Mouse.current.position.ReadValue() : Vector3.zero;
        public static bool MouseDown() => Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
#else
        public static bool Down(KeyCode k) => Input.GetKeyDown(k);
        public static bool AnyDown => Input.anyKeyDown;
        public static Vector3 MousePosition => Input.mousePosition;
        public static bool MouseDown() => Input.GetMouseButtonDown(0);
#endif
    }
}
