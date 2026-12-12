# Controls

## Headset (VIVE Focus 3, two Ultimate Trackers on the wrists, no controllers)

| Action | Gesture |
|---|---|
| Menu: aim | the ray from your hand (shoulder through the index knuckle) |
| Menu: click | pinch thumb and index, then release |
| General stop | one arm straight up, hold briefly |
| Directional stop | one or both arms straight out to the sides; stays in force when you lower your arms |
| Quarter turn | arms down, turn your whole body 90 degrees: the stopped axis follows your body |
| Select a waiting car | point at it with your index finger |
| Release it | beckon toward yourself |
| Stop one approaching car | open palm toward it, arm extended, fingers up |
| Wake distracted drivers | hand to mouth (whistle) |
| Pause | the Pause button on the HUD, low on your left |
| Recalibrate | the calibration runs at start; **Recalibrate** in the main menu, the pause menu or the tracking test page restarts it |
| Tracking test | main menu > **Tracking test**: live status, **Hand skeleton** on/off |

The ray comes only from a raised hand in front of you, and it holds still while you pinch, so the click lands where you aimed. No keyboard or mouse is needed in the headset.

Turning only your head (up to 65 degrees) never changes the orders.

## Desktop (Editor or `TrafficControlVR.exe`)

Menus: **mouse** hover and click, or **Up/Down** and **Enter**. **Esc** pauses and resumes, and goes back from a sub-menu.

Rehearsal keys move a synthetic officer. Orders still come from the gesture recognizer, never from the key directly. In LIVE_XR none of these keys move the body.

| Key | Synthetic officer |
|---|---|
| 1 | neutral (arms down) |
| 2 | raise right arm: general stop |
| 3 | both arms horizontal: directional stop |
| 4 | left arm horizontal |
| 5 | lower arms (order persists) |
| H | head turn (view only, must not change orders) |
| B | body quarter turn |
| P | point at the next waiting lead car |
| K | beckon the selected car |
| G | palm stop toward the nearest approaching car |
| W | whistle (hand to mouth) |
| S | head scratch (must not issue anything) |
| X | ordinary reach (must not issue anything) |
| F | toggle finger-tracking loss |
| T | toggle tracker loss |
| C | calibrate |
| Tab | skip the current tutorial lesson |
| R | restart the current mode |
| M | six-beat demo only: one-car milestone / full demo |
| N | operator reset to priority to the right: six-beat demo only, disabled in scored and tutorial modes |
| V | next jury camera: overview, behind officer, top-down, orbit, officer's eyes |
| E | flush the log |
| F1 | help panel |
| F2 | diagnostics |
| F3 | hand skeleton overlay |

## Test plan on the desktop

1. Menu appears; traffic is frozen. Switch Français / Nederlands / English: every label changes.
2. **Tutorial**: W three times (lesson 1), 2 three times with 1 in between (lesson 2), 3 then 5 then wait 1 s then B, three times (lesson 3), P then K three times (lesson 4), G three times (palm stop).
3. **Timer > Hard**: let it run. Use 2/3/4/B to stop roads, P+K to release single cars, W when a `(!) DISTRACTED` car appears. Leave one road stopped: after 8 s its board counts down, after 15 s the run ends with the gridlock result.
4. **Endless**: traffic density and trucks increase every minute until a loss.
5. **Six-beat sponsor demo**: the original six beats, unchanged.
