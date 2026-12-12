using UnityEngine;
using RI = RoadIncidents;

namespace TrafficDemo
{
    // Difficulty shown as a shift: Morning (Easy), Midday (Medium), Evening rush (Hard). Each has its own light (sun angle, colour,
    // ambient, sky and fog tint) on top of the chosen weather, and headlights are brighter in the evening. Endless moves through
    // the day as its traffic ramps up.
    public enum DayTime { Morning, Midday, Evening }

    public static class TimeOfDay
    {
        public static DayTime For(Difficulty d) => d == Difficulty.Easy ? DayTime.Morning : d == Difficulty.Medium ? DayTime.Midday : DayTime.Evening;
        public static Difficulty DifficultyOf(DayTime t) => t == DayTime.Morning ? Difficulty.Easy : t == DayTime.Midday ? Difficulty.Medium : Difficulty.Hard;

        // Endless: morning for the first two minutes, midday until four, then the evening rush (its traffic keeps tightening).
        public const float EndlessMiddayMinute = 2f, EndlessEveningMinute = 4f;
        public static DayTime ForEndless(float minutes) => minutes < EndlessMiddayMinute ? DayTime.Morning : minutes < EndlessEveningMinute ? DayTime.Midday : DayTime.Evening;

        public static string Icon(DayTime t) => t == DayTime.Morning ? "tod_morning" : t == DayTime.Midday ? "tod_midday" : "tod_evening";
        public static string NameKey(DayTime t) => t == DayTime.Morning ? "menu_easy" : t == DayTime.Midday ? "menu_medium" : "menu_hard";

        public static float LampBoost(DayTime t) => t == DayTime.Evening ? 3.6f : t == DayTime.Morning ? 1.4f : 1f;

        public static RI.RoadFx.DayLight Light(DayTime t)
        {
            switch (t)
            {
                case DayTime.Morning: // low warm sun from the east, soft golden light
                    return new RI.RoadFx.DayLight { Pitch = 16, Yaw = 70, Power = 0.85f, Ambient = 0.9f, Light = new Color(1f, 0.80f, 0.58f), Sky = new Color(1.12f, 0.92f, 0.80f), Fog = new Color(1.08f, 0.94f, 0.84f) };
                case DayTime.Evening: // sun on the horizon in the west, dusk sky, dim blue ambient: headlights carry the scene
                    return new RI.RoadFx.DayLight { Pitch = 6, Yaw = 250, Power = 0.62f, Ambient = 0.66f, Light = new Color(1f, 0.6f, 0.38f), Sky = new Color(0.68f, 0.48f, 0.62f), Fog = new Color(0.62f, 0.53f, 0.64f) };
                default:              // high bright noon sun
                    return new RI.RoadFx.DayLight { Pitch = 62, Yaw = 170, Power = 1.05f, Ambient = 1.05f, Light = Color.white, Sky = Color.white, Fog = Color.white };
            }
        }
    }
}
