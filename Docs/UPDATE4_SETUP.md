# Update 4: icon UI, time-of-day shifts, dense fog, body pivot (setup and Inspector guide)

Everything below is wired automatically by **XR Labs > Road Police > Build Game Scenes**: it generates the icons, the mist
material and both scenes (`RoadPoliceCity`, `RoadPoliceCity_Light`). These steps say what each part is, where to tune it, and how
to wire it by hand in another scene.

## 1. Icon UI (menu and HUD)

| Script | What it does |
|---|---|
| `Editor/IconBuilder.cs` | Draws the original icons (flags EN/FR/NL, Sun/Cloud/Fog/Rain/Snow, Morning/Midday/Evening, modes, actions, incidents) as 128 px PNGs into `Assets/TrafficDemo/UI/Icons/`, and lists them in `Config/UiIcons.asset`. Menu: **XR Labs > Road Police > Build UI Icons**. |
| `Runtime/UiIcons.cs` | The icon list (looked up by file name). |
| `Runtime/WorldPanel.cs` | World-space panel: `TileRow` (icon + short caption, or icon only), `Icons` (non-clickable icon strip), hi-vis accent edge, blue "selected" fill with accent bar, hover highlight. |
| `Runtime/GameDirector.cs` | Builds the pages: main = five mode tiles (Tutorial, Incidents, Endless, Timer, Demo), weather icons, flag buttons, three small tool tiles; shift page; pause and results pages with icon buttons. HUD = mode / shift / weather icons, score and clock. |

Inspector (Game Director object):
1. **Icons**: drag `Assets/TrafficDemo/Config/UiIcons.asset`.
2. **Line Material** (already set): any alpha-blended material that takes `_MainTex` and `_Color` (the scene uses Sprites/Default). Icons are drawn with copies of it.
3. **Menu** and **HUD**: `WorldPanel` components (width 1.2 m and 0.9 m). No other fields to set: colours come from the runner's materials.

To add an icon: add a drawing to `IconBuilder.Art`, rebuild the icons, then use `Ic("name")` in a `TileRow`.

## 2. Time-of-day difficulty

| Shift | Difficulty | Light | Traffic |
|---|---|---|---|
| Morning shift | Easy | sun 16 deg from the east, warm gold, soft ambient | 5-7 s between cars, 5 % trucks, everyone obeys |
| Midday traffic | Medium | sun 62 deg high, white, full ambient | 3.5-5 s, 15 % trucks, one distracted driver in every ten |
| Evening rush | Hard | sun 5 deg in the west, orange; dusk sky; dim blue ambient; headlights x3.6 | 2.5-3.5 s, 25 % trucks, distracted drivers, **30 % impatient drivers** |

* `Runtime/TimeOfDay.cs`: the presets (`TimeOfDay.Light`), icons, names and headlight boost. Edit the numbers there.
* `RoadIncidentKit/Runtime/RoadFx.cs` > `SetDayLight`: multiplies the weather's sky, fog, ambient and sun by the shift and turns the sun. Weather and shift combine (for example, fog at dusk).
* Impatient drivers (`Vehicle.Impatient`): react at the fastest delay (0.4 s) when released, honk when held for more than 5 s, and **never run a stop**. Their share is `GameConfig > rules > hard > impatientShare` (and `endlessImpatient`).
* Endless: morning until 2 min, midday until 4 min, then the evening rush (its traffic keeps tightening).
* The shift page previews the light of the shift under the hand ray before you start.
* The sky is the camera's solid background colour (no skybox asset): the shift tints it.

## 3. Fog

* `RoadFx > Fog Density` = **0.058** (exponential squared): about 50 % fog at 14 m and 90 % at 26 m. Cars appear 25-30 m out, and headlights are 3x brighter in fog. Cloudy uses 0.008.
* **Ground Mist** object (`Runtime/GroundMist.cs`) at the junction centre: 70 slow, low-lying, horizontal soft puffs (45 in the Focus 3 scene) between 0.15 m and 1.4 m high, within 34 m. They drift at about 0.35 m/s, fade in and out over 2.5 s, take the current fog colour, and fade out within 1.5-5 m of the camera so the headset never looks through a sheet.
  * Inspector: **Material** = `Materials/Mono/Mist.mat` (shader `TrafficDemo/Mist`, texture `UI/Mist.png`). Tune **Max Particles**, **Opacity**, **Radius**, **Height Range**, **Size Range** and **Drift**.
  * Game Director > **Mist**: drag the Ground Mist object. It is turned on only in Fog and pauses with the game.

## 4. Body pivot and 360 deg arms

Cause found: the body's heading was updated only while **both wrist trackers** were valid **and** no pointing, palm or one-arm pose was held. Large changes were accepted only when the headset agreed within 50 deg. So the officer body stood still:
* with the trackers missing;
* after turning while holding a pose;
* when looking sideways at the moment a pose ended.

Now (`Runtime/Gestures.cs`, `GestureRecognizer.UpdateTorso`):
1. Wrist trackers give the torso heading as before (`Vector3.Cross(baseline, up)`). Without trackers, the **optical wrists** stand in while both hands are seen.
2. A new heading the headset does not confirm is accepted once it has **held for 0.5 s** and points within **100 deg** of the gaze. A crossed-wrist baseline points behind the gaze, so it is never accepted.
3. **AvatarYaw** (visual body only): equal to the torso heading whenever the wrists give one. Otherwise the body is dragged by the headset once the head turns past **65 deg**, and after **1 s** without any baseline it settles behind the gaze at 45 deg/s.
4. The traffic axis still comes only from a steady wrist heading: head movement alone never changes an order.

`Runtime/OfficerAvatar.cs`: the whole hidden body (pelvis, feet, torso, shoulders) eases to `AvatarYaw` before the arm IK. That is **Body Turn Smoothing** 0.07 s, capped by **Body Turn Rate** 540 deg/s. Arm IK targets stay in tracking space, so the arms follow the trackers through 360 deg.

Inspector:
* Officer (first person) / Officer (spectator view) > `OfficerAvatar`: **Body Turn Smoothing** and **Body Turn Rate**.
* `GameConfig` > gestures: `bodyFollowHeadDeg` (65), `bodySettleAfter` (1 s), `bodySettleRate` (45 deg/s), `baselinePersistTime` (0.5 s), `baselinePersistHeadDeg` (100).

Headset checks: see `HEADSET_CHECKLIST.md`, Update 4.
