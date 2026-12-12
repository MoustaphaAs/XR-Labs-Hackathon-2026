# Road Police XR: technical architecture

Unity 6000.3.30f1 (the brief asks for 6000.3.6f1, same 6000.3 stream; opening in 6000.3.6f1 is unverified). Built-in render pipeline, Linear colour space. Uses only Unity packages already in the project plus VIVE OpenXR 2.5.1. No uGUI: all UI is quads + `TextMesh`, so it renders the same in the headset and on the desktop.

## Layers of the code

```
           headset (LiveXRInputSource)          desktop (SyntheticBody + keys)
                        \                         /
                         BodyFrame  (head, two wrist trackers, hand joints)
                                   |
                         GestureRecognizer   Gestures.cs       arms, torso, point, beckon, whistle, palm, pinch
                                   | Order
                         TrafficController   TrafficCore.cs    lane policy, selection, held cars, rejections
                                   | LanePolicy (versioned)
                         TrafficSim          TrafficCore.cs    vehicles, reaction delay, no-return, collisions
                                   |
       DemoPipeline (one tick) ----+---- TrafficDemoRunner (scene: visuals, logs, keys, OnGUI jury HUD)
                                                  |
                                   GameDirector   (city scene only: menu, modes, tutorial, ghost, avatars, world HUD)
                                     |  GameSession / SpawnScheduler / TutorialController / Loc   (GameCore.cs, pure logic)
```

Everything above the runner is plain C# with no `MonoBehaviour`, so the EditMode tests drive it directly and deterministically.

| File (Assets/TrafficDemo/...) | Responsibility |
|---|---|
| `Runtime/TrafficCore.cs` | `SimConfig` (`City()` preset), `VehicleProfile` (car, 9.6 m box truck), `Vehicle`, `TrafficSim`, `LanePolicy`, `TrafficController`, `Order` |
| `Runtime/Gestures.cs` | `GestureConfig`, `Calibration`, `GestureRecognizer`, `PinchDetector` |
| `Runtime/GameCore.cs` | `GameRules`, `DifficultyPreset`, `SpawnScheduler`, `GameSession`, `TutorialController`, `Loc` (EN/FR/NL) |
| `Runtime/DemoPipeline.cs` | one fixed 50 Hz tick: frame -> recognizer -> controller -> sim |
| `Runtime/Rehearsal.cs` | `SyntheticBody` (keyboard officer, also drives the tutorial ghost), CSV `SessionLog` |
| `Runtime/TrafficDemoRunner.cs` | scene runner for both scenes; monochrome vehicle feedback when `monochrome` is on |
| `Runtime/GameDirector.cs` | game state machine, menu pages, tutorial staging, ghost, avatars, world HUD, spectator overlay |
| `Runtime/WorldPanel.cs`, `RayCursor.cs` | world-space panels and buttons, ray hit test, hand-ray cursor |
| `Runtime/OfficerAvatar.cs` | two-bone arm IK, head, finger curls for the CC_Base (Male_13) and Mixamo (Start Plank) rigs |
| `Runtime/VehicleFactory.cs` | procedural monochrome box truck |
| `Runtime/SpectatorView.cs` | jury cameras: overview, behind officer, top-down, orbit, officer's eyes |
| `XR/LiveXRInputSource.cs` | Focus 3 head, Ultimate Tracker wrists, XR Hands joints (incl. thumb tip for pinch) |
| `Editor/CityEnvironmentBuilder.cs` | imports `City_1_Map_FBX.fbx`, extracts its 163 textures, bakes Full/Light city prefabs |
| `Editor/RoadPoliceSceneBuilder.cs` | builds `RoadPoliceCity.unity` and `RoadPoliceCity_Light.unity`, game config, builds |
| `Shaders/Mono.shader`, `MonoGhost.shader` | luminance-only lit shader with shadows; translucent rim-lit ghost |

## Body recognition (two wrist trackers, no chest tracker, no controllers)

* **Torso yaw** = `Cross(flat(rightWrist - leftWrist), up)` while both arms are in a symmetric, reliable pose. It is **not** updated during one-arm orders, pointing, palm stop, or a one-sided reach (wrist-to-neck distances differ by more than `asymmetricReach` = 0.30 m): the last reliable torso is held.
* **Head** may turn up to `headYawFree` = 65 deg from the torso. Head yaw never changes the torso or the permissions; beyond 65 deg only the torso-confidence flag drops.
* **Quarter turn**: with arms lowered, a stable torso change above `axisSwitchDeg` = 55 deg (stable for 0.6 s) swaps the stopped axis (`BodyAxis` order). Head movement alone cannot trigger it.
* **Orders**: vertical arm = general stop; horizontal arm(s) = directional stop (persists when arms are lowered); index point at one waiting lead car + beckon = release that car only; open palm toward one approaching car (arm extended, fingers up, held 0.4 s) = targeted stop; hand to mouth (within 0.12 m, 0.25 s) = whistle, which wakes distracted drivers and grants no movement.
* **Menu pinch**: thumb tip to index tip, close below 0.02 m, release above 0.04 m, one click per pinch. Traffic is paused while a menu is open and the recognizer output is discarded, so a pinch never issues an order. A pose held while paused is reset on resume.

## Traffic rules

* Right-hand traffic, two lanes per direction; cars use the outer lane (5.25 m from the centre line).
* Measured on the real city: stop bar **16.6 m** from the junction centre, zebra 11.0 to 14.5 m, kerb at 7 m. Cars stop before the zebra; cars already past the no-return point finish crossing.
* Priority to the right when no order is in force. Officer orders override it.
* Reaction delay 0.4 to 0.9 s per decision (sampled from a seeded RNG). No-return uses the vehicle's own maximum deceleration (trucks brake at 4.0 m/s2, cars harder), so trucks commit earlier.
* Safe following gap per vehicle (trucks 3.5 m), downstream exit clearance, continuous spawning, despawn beyond 95 m.
* **Distracted drivers** miss the next stop order and keep going on the old one; a whistle or a palm stop aimed at them brings them back. Running a stop, they ignore cross traffic, which is what causes collisions.
* **Collisions**: footprint overlap, logged once per pair. **Congestion**: a lane with a waiting car and nothing moving.
* The 10 s courtesy rule (a car waiting too long goes anyway) exists only in the six-beat sponsor demo / rehearsal.

## Game flow

`Boot -> Calibration (headset only) -> Menu -> Playing -> Paused / Results -> Menu`

| Mode | Spawning | Loses on |
|---|---|---|
| Tutorial | staged per lesson | nothing |
| Endless | Easy preset, then every minute: interval x0.85 (min 1.2 s), trucks +5 % (max 40 %), distracted +4 % (max 25 %) | collision, queue at the spawn boundary, a lane gridlocked 15 s |
| Timer 180 s | Easy 5-7 s, 5 % trucks, 0 % distracted; Medium 3.5-5 s, 15 %, 8 %; Hard 2.5-3.5 s, 25 %, 20 % | same; surviving 180 s is a victory |
| Six-beat sponsor demo | the original demo staging | nothing |

Score: 100 per car and 150 per truck that clears the junction safely. Warnings: gridlock countdown from 8 s, queue reaching the edge.

Tutorial: lesson 1 whistle, 2 vertical arm, 3 horizontal arms + persistence (arms down 1 s) + quarter turn, 4 point and beckon, then targeted palm stop. Three independent repetitions each, shown as dots and `n/3`. The ghost officer (translucent Male_13, 3 m in front) loops the current gesture using the same synthetic skeleton as the tests.

## Visual style

Monochrome everywhere. The city keeps its textures, converted to luminance with contrast by `TrafficDemo/Mono` (lit, shadows). Vehicle states use value, outline, icon and text:

| State | Shown as |
|---|---|
| Stopped by order | black roof marker, `■ STOP` |
| Allowed to go | bright emissive roof marker, `▲ GO` |
| Braking | rear lights turn white |
| Selected | pulsing white outline, `● SELECTED` |
| Released by beckon | `▲ RELEASED` |
| Held by palm stop | `■ HELD` |
| Distracted | flashing roof and outline, `(!) DISTRACTED` |
| Clearing the box | `» CLEARING` |
| Gridlock warning | approach board pulses with a seconds countdown; HUD banner |

Car identities: Golf light grey, Van white, Land Cruiser dark grey, truck mid grey.

## VR budget

* Light city (Focus 3): 105 meshes, 654k vertices, 444k triangles, 51 materials; only the blocks around the junction; fog 45 to 115 m; head camera far plane 125 m; hard shadows.
* Full city (desktop): 298 meshes, 2.18M vertices, 1.56M triangles; soft shadows; fog 60 to 165 m.
* Textures capped at 1024 px, ASTC 6x6 on Android, mipmaps on. Traffic signals and long sliver triangles near the junction were removed during the bake.
* **Frame rate on the Focus 3 is not measured** (no device here).
