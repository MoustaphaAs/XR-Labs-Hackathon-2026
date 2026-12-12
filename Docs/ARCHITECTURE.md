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
| `Runtime/OfficerAvatar.cs` | arm IK, wrist rotation, measured finger joints, height/arm calibration, smoothing |
| `Runtime/HandPoseMath.cs` | 26-joint hand: palm normal, hand frame, finger flexion, joint limits, synthetic hand builder |
| `Runtime/LiveCalibration.cs` | the guided 8-step calibration (pure logic, tested without a headset) |
| `Runtime/HandSkeletonOverlay.cs` | debug bones on the tracked joints and tracker axes |
| `Runtime/DeskInput.cs` | desktop keys and mouse through whichever input backend is active |
| `Runtime/VehicleFactory.cs` | procedural monochrome box truck |
| `Runtime/SpectatorView.cs` | jury cameras: overview, behind officer, top-down, orbit, officer's eyes |
| `XR/LiveXRInputSource.cs` | Focus 3 head, Ultimate Tracker wrists, all 26 XR Hands joints, guided calibration, diagnostics |
| `Editor/CityEnvironmentBuilder.cs` | imports `City_1_Map_FBX.fbx`, extracts its 163 textures, bakes Full/Light city prefabs |
| `Editor/RoadPoliceSceneBuilder.cs` | builds `RoadPoliceCity.unity` and `RoadPoliceCity_Light.unity`, game config, builds |
| `Shaders/Mono.shader`, `MonoGhost.shader` | luminance-only lit shader with shadows; translucent rim-lit ghost |

## Hybrid hand tracking (Ultimate Trackers + Focus 3 cameras)

| Source | Used for | Code |
|---|---|---|
| Ultimate Tracker on each wrist (`<ViveXRTracker>{Ultimate Tracker N}`) | wrist position and rotation, large arm movements, arms above the head or sideways (outside the cameras' view), all arm-based orders | `LiveXRInputSource.PollCandidates` |
| Focus 3 optical hand tracking via **VIVE XR Hand Tracking** -> Unity **XR Hands** (`XRHandSubsystem`) | all 26 joints per hand with per-joint validity: fingers, thumb, pointing, open/closed, pinch, palm orientation, beckon, whistle | `LiveXRInputSource.Joints` |
| Headset | head pose, camera | `LiveXRInputSource.Head` / `DriveCamera` |

* **One coordinate system, one transform.** VIVE's provider locates hand joints in the current app space, the same space as the head and the tracker devices. Every pose gets the single calibration alignment `W()` exactly once when it is read; nothing else moves the camera (no TrackedPoseDriver, no XR Origin). The tracking test page shows the camera-head offset, which must stay ~0 cm on the device.
* **Mounting offsets.** Calibration step 4 measures, per wrist, the wrist joint and palm position and the hand orientation in the tracker's own frame (averaged over ~1 s while both are seen). The avatar then places the wrist at `tracker + rot * offset` and rotates the hand by `trackerRot * mountRot` when the cameras lose the hand.
* **Avatar sampling.** The recognizer runs at a fixed 50 Hz; the avatar samples a fresh pose every rendered frame (`ILiveBodyExtras.FillVisual`, read-only) for low latency.
* **Never invented.** A joint the runtime did not report is not drawn and not used. Fingers are measured only when all 26 joints are present; otherwise the avatar's fingers ease to a neutral pose (0.3 s) and the finger gestures pause. Pointing selections are cancelled after 0.25 s without fingers. A lost wrist tracker removes that arm from recognition (no arm orders) and the HUD warns.

### Avatar (`OfficerAvatar`)

* First-person body: **Male_13** with its head drawn as a shadow only. `Start Plank decapitated.fbx` was inspected: its rig has only thumb and index finger chains (`HandThumb1-4`, `HandIndex1-4`), so it cannot show individual middle/ring/little fingers. It stays available (`RoadPoliceSceneBuilder.FirstPersonStartPlank`). Male_13 maps 30 finger bones (5 x 3 per hand, `CC_Base_{L,R}_{Thumb,Index,Mid,Ring,Pinky}{1-3}`).
* Height: shoulders at the calibrated eye height minus 12.6 %. Crouching lowers the whole body instead of pushing the shoulders into the camera.
* Arm length: upper arm and forearm bones scaled to the calibrated reach (0.85-1.2x) so the virtual hands meet the real ones.
* Arm IK: two-bone, elbow hint down/back/out, turning out and back as the hand rises above the shoulder.
* Wrist: the tracked hand frame (forward to the knuckles, up = back of the hand) from the optical joints, else from the tracker and its measured mount rotation; limited to 85° from the forearm; half the twist goes to the forearm bone (no candy-wrapper wrist).
* Fingers: flexion per joint measured from joint positions only (independent of the runtime's joint-axis convention), in the plane of each finger so sideways spread is not read as bending; clamped to anatomical ranges (MCP 90°, PIP 105°, DIP 80°, thumb 50/60/80°, 10° hyperextension).
* Smoothing: wrist 12 ms, fingers 40 ms, 120 ms crossfade when the wrist source switches between tracker and camera.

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

## VIVE OpenXR configuration (Android, checked 2026-12-12)

From `Logs/TrafficDemo/xr_config_android.txt` and the installed VIVE OpenXR 2.5.1 package source (HTC's developer pages could not be read by the build machine, so the package code itself was the reference):

| Setting | State | Why |
|---|---|---|
| OpenXR loader, initialize on startup | on | |
| VIVE XR Support (`VIVEFocus3Feature`) | on | Focus 3 runtime |
| VIVE Focus 3 controller profile | on | an interaction profile must exist; no controller is used |
| VIVE XR Interaction Group + VIVE XR Tracker (`ViveXRTracker`) | on | `XR_HTC_vive_xr_tracker_interaction`, Ultimate Trackers as `<ViveXRTracker>{Ultimate Tracker N}` |
| VIVE XR Hand Tracking (`ViveHandTracking`, id `vive.openxr.feature.hand.tracking`) | on | `XR_EXT_hand_tracking`; registers the XR Hands subsystem `vive.openxr.feature.xrhandsubsystem` |
| Unity's own Hand Tracking Subsystem (`UnityEngine.XR.Hands.OpenXR.HandTracking`) | off | two providers would compete for the same subsystem |
| OpenXR validation | 0 issues | |
| Player: IL2CPP, ARM64, min API 29, Linear colour | set | |

Note: the project's **Active Input Handling** was changed to "Input System Package (New)" outside this work; desktop keys and mouse now go through `DeskInput`, which works with either setting.
