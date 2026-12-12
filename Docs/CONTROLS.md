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
| J | Endless / Timer: send an ambulance now (also in the pause menu) |
| Y | next weather (Sunny, Cloudy, Fog, Rain, Snow; also in the main, incident and pause menus) |

Tracking test page: **Rotation check** (torso vs head, each wrist on its own side) and **Hand pose check** (open, fist, one finger, two fingers, with a live per-finger table).

## Menu (Update 4)

The menu is mostly icons:
- **Top row:** Tutorial, Incidents, Endless, Timer, Demo.
- **Weather:** sun, cloud, fog, rain, snow.
- **Language:** UK, French and Dutch flags.
- **Tools:** tracking test, calibrate, recenter.

**Timer** opens the shift choice: **Morning shift** (easy), **Midday traffic** (medium) and **Evening rush** (hard, dusk, impatient drivers). Hovering over a shift previews its light. On the desktop, use the mouse, or the arrow keys and Enter. `Y` cycles the weather; Fog adds ground mist.

## Incident training (main menu > Incident training)

Three replayable exercises in the real city; Retry or Main menu on the result screen. Each starts with a 3-second GET READY: the vehicles hold still, your gestures already count (from time zero), and no blocked time accumulates.

| Exercise | Lose | Clear (desktop keys / gestures) |
|---|---|---|
| 1 Distracted driver | do nothing: the blue car missed your earlier stop and hits the crossing truck | within about 2 s: `W` whistle, `2` arm up again, or `G` palm stop at the blue car |
| 2 Early release | `P` then `K` (point at the blue car, beckon) right away, during GET READY, while the truck is still in the crossing | wait until the truck's rear has cleared (about 11 s after GET READY), then `P`, `K` |
| 4 Officer inaction | do nothing for 5 s after GET READY (everyone is held by a general stop) | `3` (open a road) or `P` + `K` (wave one car through) within 5 s |
| 3 Emergency priority | leave the ambulance stopped for 5.00 s (the HUD counts the blocked time and the time left) | `2` (stop the other road), then `P` at the ambulance and `K`; or `3`/`B` so its road is open and the crossing road stopped |

## Test plan on the desktop

1. Menu appears; traffic is frozen. Switch Français / Nederlands / English: every label changes.
2. **Tutorial**: W three times (lesson 1), 2 three times with 1 in between (lesson 2), 3 then 5 then wait 1 s then B, three times (lesson 3), P then K three times (lesson 4), G three times (palm stop).
3. **Timer > Evening rush** (Hard): let it run. Use 2/3/4/B to stop roads, P+K to release single cars, W when a `(!) DISTRACTED` car appears. Leave one road stopped: after 8 s its board counts down, after 15 s the run ends with the gridlock result.
4. **Endless**: traffic density and trucks increase every minute until a loss.
5. **Six-beat sponsor demo**: the original six beats, straight through, unchanged.
6. **Incident training**: each exercise once lost and once cleared (table above); change the weather between runs.
7. **Ambulance in a scored run**: Timer > Midday traffic (Medium), press `J`; stop the crossing road and wave the ambulance through within 5 s.
