using UnityEngine;

namespace TrafficDemo
{
    [CreateAssetMenu(menuName = "XR Labs/Road Police Game Config")]
    public sealed class GameConfig : ScriptableObject
    {
        public int seed = 2026;
        public GameRules rules = new GameRules();
        public SimConfig city = SimConfig.City();
        public GestureConfig gestures = new GestureConfig();
    }
}
