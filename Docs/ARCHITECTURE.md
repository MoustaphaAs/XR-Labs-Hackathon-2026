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

## Visual style (full colour since the expansion)

Full colour everywhere. `TrafficDemo/Mono` keeps its name (every material references it) but renders full colour by default
(`_Saturation` = 1): albedo = original texture x colour, with the original UVs and cut-out masks, in both the full and the light
(Focus 3) city. `_Saturation` 0 brings back the earlier grey style. Officer uniform slots get colours baked once with the
expansion's `ColourBake` into 8x8 PNG textures (`Materials/Officer/`, Android override) on white-tinted materials; only the tutorial
ghost stays translucent. Cars without textures get a paint colour per vehicle. State is still shown by shape and text as well as colour:

| State | Shown as |
|---|---|
| Stopped by order | red roof marker, `■ STOP` |
| Allowed to go | green emissive marker, `▲ GO` |
| Braking | red brake lights |
| Selected | pulsing yellow outline, yellow marker, `● SELECTED` |
| Released by beckon | cyan, `▲ RELEASED` |
| Held by palm stop | red, `■ HELD` |
| Distracted | flashing magenta marker and outline, `(!) DISTRACTED`; HUD and jury banner `DISTRACTED DRIVER FROM …` |
| Ambulance | blue marker, `+ AMBULANCE`, blue roof lamps and siren |
| Turning | amber indicators front and rear on the turn side, from 36 m before the centre until the end of the curve |
| Clearing the box | orange, `» CLEARING` |
| Gridlock / emergency warning | board countdown; HUD and jury banner turning from amber to red as time runs out |

## Expansion (Assets/RoadIncidentKit, namespace `RoadIncidents`)

The kit is copied as supplied, with five documented adaptations: `ImpactBlocks.KeepClearOf` / `KeepClearRadius` keep crash pieces away from the headset (the game uses 4 m); `RoadFx` gained `densityFloor` (fog never thinner than needed to hide
the city's cut edge at the far plane), `particleScale` (0.45 on Focus 3) and `viewCamera`; `Route` uses a 5 m left and 11 m right turn
entry (was 6.25 / 13 / 15) so every class, the 12 m truck's tail swing included, stays inside the city's 4 m-radius kerb corners and at
least 1.9 m from the officer (measured from the top-down render; checked by `Routes_AllTwelve_StayOnTheRealRoad_AndClearTheOfficer`).
The kit's standalone check still passes 111/111 with these changes.

* **One traffic authority.** `TrafficSim` runs Endless, Timer, tutorial and demo traffic on `RoadIncidents.Route` (straight, left,
  right), with the kit's vehicle classes (`VehicleProfile.FromClass`: hatchback = Golf model, sedan = generated body, SUV = Land
  Cruiser, van = Van, 12 m box truck, ambulance), one cruise speed sampled per trip, cornering speed `sqrt(2.5 m/s^2 x R)`, lane
  sharing until the curves diverge, merge-aware following after the junction, left turners yielding to oncoming traffic, and route
  conflicts from a 12 x 12 swept-path table (straight routes give exactly the old crossing-axis rule). The straight-through sponsor
  demo and the rehearsal scene keep `turnShare` 0.
* **Collisions** are `Contact.Touch` on the actual oriented footprints of every pair at every 20 ms step (max 0.25 m per step) and are
  classified by `Contact.Classify` from that pair's facts: a driver who missed the officer's stop (`RunningStop`), or a vehicle released
  by beckon into conflicting traffic (`PrematureRelease`, recorded at box entry; in game modes a beckoned driver trusts the officer and
  does not check cross traffic). Scored runs end with `end_distracted`, `end_early_release` or `end_collision`, plus the kit's debrief.
* **Emergency vehicles** carry their own `BlockedClock`: it runs only while the ambulance is stationary (speed <= 0.05 m/s) and waiting
  before the junction during active play, resets on real progress, and ends a scored run at 5.00 s (`end_emergency`). Scheduled per
  difficulty (95 / 70 / 45 s, endless 90 s shrinking to 40 s), one at a time, and on demand (pause menu or `J`).
* **Incident training** (`GameMode.Training`): the kit's `IncidentSession` under a unit-scale root at the junction, stepped by the
  director once per active simulation step (`TrafficDemoRunner.SimStepped`, `tickInUpdate` off, world board off), after a 3 s get-ready
  phase in which the vehicles hold their start poses and gestures already count from time zero (the supplied early-release pair only
  collides for releases in its first 1.25 s, faster than any real point-and-beckon; the phase makes that failure demonstrable). Live or rehearsal
  gestures go through the same recognizer; accepted orders map to `InputEvent`s (whistle -> Whistle, general stop -> AllStop,
  palm stop at A -> StopTarget, beckon releasing A -> Release, directional opening A's road -> Release / DirectPriority). Driver A has a
  stand-in `Vehicle` (`External`) in the selection system so pointing and palm stops target it by its real position. Pause and
  tracking loss pause the session; `Finished` (subscribed once) freezes the run and shows the result page with `Debrief.Title` and
  `Debrief.Advice`; Retry clears fragments, selection, audio and the stand-in.
* **Presentation:** each vehicle has a `VehicleView` on its centred pivot (indicators, ambulance lamps and positional siren, horn on hard
  braking, truck horns); `ImpactBlocks` breaks the two vehicles of a run-ending contact into render-only pieces on unscaled time
  (never on an emergency timeout). `RoadFx` sets sun, ambient, sky, fog and local rain/snow (anchored to the headset) plus street,
  rain and wind beds; `SkyClouds` adds visible cloud cover. Weather is visual and audible only: braking and gesture thresholds are
  unchanged.
* **Body:** `OfficerAvatar` turns the whole model (feet, pelvis, torso, shoulders) toward the recognizer's torso heading at 330 deg/s
  before arm IK; head-only looks never change it; the XR origin and camera are never rotated.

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

## Update 3 (vehicle looks, general stop, distraction schedule, whistle, fog, emergency countdown, arms-only body, rotation, fingers, inaction)

* **Vehicle looks** (`VehicleLibrary`, built by `VehicleLookBuilder`, menu XR Labs > Road Police > Build Vehicle Looks and every scene
  build). The supplied FBX files contain no textures (the Golf's only material was a UV-checker placeholder; the Van's texture
  slots are empty), and there is no supplied sedan, truck or ambulance model. Each supplied mesh is split into parts and saved under
  `Models/Generated/<model>/` (the FBX files are not modified): Van and Land Cruiser by their own material slots and mesh names,
  the single Golf body mesh by geometry (wheels around the axles, glass above the belt line, headlamps / grille / tail lamps on the
  front and rear faces, lower trim). Every part has its own saved Standard material in `Materials/Vehicles/`: eight paint finishes
  (metallic silver, pearl white, midnight black, dark blue, red, grey, dark green, champagne), tinted glass (transparent), tyres,
  metallic rims, chrome, black trim, a mesh grille texture, emissive headlamps / tail lamps / indicators, interior, underbody,
  plate. Paint is picked per trip at spawn (seeded by run and trip id, weighted per type) and kept by that vehicle. The sedan, 12 m
  truck and ambulance (the kit's generated bodies) use the same library materials through `VehicleView.PartMaterial`. A realtime
  reflection probe, rendered once at start, gives metallic paint and chrome something to reflect. No manufacturer badges are added:
  none were supplied. Check renders: `Logs/TrafficDemo/photos/vehicle_parts.png` (part colours) and the `u3_*` captures.
* **General stop:** a hand more than 15 cm above the headset (8 cm to stay) is a raised arm from the wrist tracker alone: no finger
  tracking, no elbow extension, no head direction needed. Highest priority as before; it clears any selection and pending release.
  A fresh general stop alerts every distracted driver (`AlertAll`); it never grants movement. Vehicles past their point of no
  return finish crossing; everyone else stops before the crossing; new spawns see the standing order. The banner says
  `GENERAL STOP — ALL APPROACHES STOPPED` only when nothing within 40 m of a line is still braking or clearing, otherwise
  `STOPPING: n braking · m clearing`.
* **Distraction schedule** (`SpawnScheduler`): exactly one distracted driver in every group of ten ordinary spawns, at a random
  slot, and only on an approach with no approaching vehicle (it always leads its queue); if no approach is empty the spawn waits
  0.5 s and is not counted. Ambulances and scripted vehicles are not counted. Easy (and the first minute of Endless) stays fully
  compliant, as specified earlier. *Supersedes* the independent per-spawn probability.
* **Whistle sound:** `Audio/Whistle.wav` (original synthesis: ~3.1 kHz pea whistle with a 26 Hz trill, 0.45 s). One sound per
  recognized whistle order (the recognizer re-arms only after the hand leaves the mouth) plus a 0.8 s cooldown; 2D source on the
  head, `GameDirector.whistleVolume`.
* **Fog:** `RoadFx.fogDensity` 0.045 (exp-squared: ~85 % clear at 10 m, ~40 % at 35 m, < 2 % at 70 m); smooth transition; lamps
  three times brighter in fog (twice in rain and snow); the spectator camera renders the same fog at 60 % density (`FogScale`) so the
  jury still sees the traffic from its distant viewpoints.
* **Emergency countdown:** `EmergencyBadge` above every blocked ambulance (and the training ambulance): icon, `EMERGENCY`, seconds
  left and a shrinking ring; green 5-3 s, yellow 3-2 s, orange 2-1 s, flashing red 1-0 s; faces the active camera, scales with distance;
  shown only while the vehicle's own `BlockedClock` runs (the HUD reads the same clock). No emergency convoys exist in the game.
* **Arms-only first person:** `OfficerAvatar.armsOnly` keeps, on the skin and shirt meshes, only triangles skinned to arm, hand and
  finger bones (sleeves and all fingers), and disables every other mesh; the full skeleton stays for the IK. The spectator body and
  the tutorial ghost stay complete. Known limit: the sleeve ends at the top of the upper arm (visible only when looking at your
  own shoulder).
* **Rotation fix:** the torso heading used to update only after 0.6 s of stillness and rejected any new heading more than 135 deg from
  the last one, so after turning around it stayed on the old direction and the shoulders ended up on the wrong sides (crossed
  arms). Now: every recognizer step follows the wrist baseline (left -> right tracker identities fixed at calibration, never world X)
  when it moves less than 25 deg, and accepts a larger change only when the headset agrees within 50 deg (recovery after an arm pose
  or tracking loss); crossed wrists (baseline opposite to the head) are rejected. Pointing, palm stops, one-arm poses and one-sided
  reaches hold the heading. The traffic axis still changes only from a heading held steady for 0.6 s, so a turn in progress never
  toggles roads. The avatar rotates its whole hidden body to that heading before arm IK; the XR origin and camera are never rotated.
* **Fingers:** `HandPoseClassifier` per hand: each finger's state from the sum of its three measured flexion angles (all 26 joints)
  with hysteresis (extended <= 44 deg, stays to 70; curled >= 120, stays to 100), per-finger extension and confidence, and a
  three-frame confirmation. Poses: point (index only; the thumb never counts), two, open, palm, fist, other. Missing joints are
  never a pose; with only the ten named joints the earlier tip-distance test applies.
* **Point and release:** unchanged state machine, now visible: `● SELECTED / WAITING FOR COMMAND`; only the selected trip id can
  be released; the beckon uses the open hand and the wrist trajectory; the next car advances to the line and waits.
* **Officer inaction** (`GameSession.TickInaction`, scored modes and incident 4): starts when a general stop holds a waiting ordinary
  vehicle, every vehicle within 40 m of its line has stopped and nothing is committed in the junction; keeps running while the stop
  holds someone (re-raising the arm does not reset it); a directional order, a beckon release or an emergency release ends the stop
  and resets it; not in menus, pause, calibration, tutorial, sponsor demo, tracking loss or the get-ready phase. Horns at 2 s,
  more at 3 s plus the warning, restless lead car and urgent countdown at 4 s; at 5.00 s the lead car charges toward the officer
  (controlled animation; the camera never moves), impact sound, dark fade, and the WASTED screen with reason, advice, cleared
  vehicles, score, survival time and difficulty (Retry, Main menu, Practise this scenario). *Supersedes* the 15 s gridlock loss for
  general stops (gridlock still applies to directional holds).

## Update 4 (icon UI, time-of-day shifts, dense fog with ground mist, body pivot)

Details and Inspector steps: [UPDATE4_SETUP.md](UPDATE4_SETUP.md).

**New files:**
- `UiIcons`, `IconBuilder`: generated PNG icons.
- `TimeOfDay`: the three shifts.
- `GroundMist` and the `TrafficDemo/Mist` shader.

**Changed:**
- `WorldPanel`: icon tiles, accent styling.
- `GameDirector`: pages, HUD, day and mist wiring.
- `RoadFx`: `SetDayLight`; fog density 0.058.
- `GestureRecognizer`: optical-wrist baseline, persistent-heading acceptance, `AvatarYaw` head-follow.
- `OfficerAvatar`: smoothed pivot to `AvatarYaw`.
- `SpawnScheduler` and `Vehicle`: impatient drivers in the evening rush.

**Superseded:**
- Easy, Medium and Hard are now labelled Morning shift, Midday traffic and Evening rush. The `Difficulty` enum and button ids are unchanged.
- The avatar body no longer uses `BodyYaw` directly: it uses `AvatarYaw`, which equals `BodyYaw` whenever a wrist baseline exists.
- The fog preset is denser (0.045 to 0.058). The Update 3 fog test's "80 % clear at 10 m" becomes "65 % at 10 m, under 25 % at 25 m, under 2 % at 70 m".
