using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // Sets the Game view zoom to 1x from a menu (the toolbar slider has no menu equivalent). Uses the editor's internal
    // GameView.SnapZoom; logs a note instead of failing if a future Unity version renames it.
    public static class GameViewScale
    {
        [MenuItem("XR Labs/Road Police/Game View 1x")]
        public static void OneX()
        {
            var type = typeof(Editor).Assembly.GetType("UnityEditor.GameView");
            if (type == null) { Debug.LogWarning("[RoadPolice] GameView type not found"); return; }
            var view = EditorWindow.GetWindow(type, false, null, false);
            var snap = type.GetMethod("SnapZoom", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (snap == null) { Debug.LogWarning("[RoadPolice] GameView.SnapZoom not found: set Scale to 1x by hand"); return; }
            snap.Invoke(view, new object[] { 1f });
            view.Repaint();
        }
    }
}
