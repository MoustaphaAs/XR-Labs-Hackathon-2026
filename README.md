# TrafficControlVR: Road Police XR (XR Labs Hackathon)

**The game** (`Assets/TrafficDemo/Scenes/RoadPoliceCity.unity`): you stand at the centre of the real city junction from `FilesGameJam.zip` and direct traffic with your body. Full colour city, vehicles, officer and hands. World-space menu with Tutorial, **Incident training** (distracted driver, early release, emergency priority), Endless, Timer (Easy / Medium / Hard), the original six-beat sponsor demo, five weathers (Sunny, Cloudy, Fog, Rain, Snow) and English / French / Dutch. Cars turn left and right with indicators; hatchbacks, sedans, SUVs, vans, 12 m trucks and ambulances with sirens; crashes break the vehicles apart and end the run with an explanation. The expansion kit lives in `Assets/RoadIncidentKit` (see Docs/ARCHITECTURE.md, Expansion). Hand ray + pinch in the headset; mouse and keys on the desktop.

| Read | For |
|---|---|
| [Docs/ARCHITECTURE.md](Docs/ARCHITECTURE.md) | code layers, body recognition, traffic rules, modes, visual states, VR budget |
| [Docs/SCENE_WIRING.md](Docs/SCENE_WIRING.md) | how the scenes are generated, which large assets live outside Git, tuning |
| [Docs/CONTROLS.md](Docs/CONTROLS.md) | headset gestures, every desktop key, a desktop test plan |
| [Docs/HEADSET_CHECKLIST.md](Docs/HEADSET_CHECKLIST.md) | what to verify on the Focus 3 |

Builds: desktop game `Builds/Desktop/TrafficControlVR.exe` (full city); Focus 3 `Builds/Focus3/TrafficControlVR_Focus3.apk` (light city). Neither has run on a headset yet.

**Headset in one click:** connect the Focus 3 by USB and double-click `Tools\Deploy-Focus3.cmd` (checks the device, installs, launches, saves logs to `Logs\Headset\`). `Tools\Pull-Focus3-Logs.cmd` fetches logs later. In the headset: a guided 8-step calibration, then menus by hand ray + pinch; your officer body, arms, hands and fingers follow the two wrist trackers and the headset's hand tracking.

**Update 3 (2026-12-12):** part-by-part vehicle materials with eight paint finishes; a tracker-only general stop that also wakes distracted drivers; exactly one distracted driver per ten ordinary spawns (always a queue leader); a synthesized police whistle; denser fog (about 35 m useful visibility); a floating emergency countdown above blocked ambulances; arms and hands only in first person; the crossed-arms-after-turning fix; per-finger pose classification; and a fourth failure, **Officer inaction** (WASTED screen, incident 4). Details and superseded rules: Docs/ARCHITECTURE.md, Update 3. All of it is verified in desktop simulation only.

**Update 4 (2026-12-12):**
- An icon-based menu and HUD, with flags for the languages and icons for the weather.
- Difficulty as shifts: Morning shift, Midday traffic and Evening rush. Each has its own light, and the evening has headlights and impatient drivers.
- Dense fog with low-lying mist.
- The body now pivots with you even when the trackers are lost or you turned while holding a pose.

See Docs/UPDATE4_SETUP.md. All of this has been checked in desktop simulation only.

The rest of this README documents the original rehearsal scene (`TrafficDemo.unity`), which is kept unchanged and still tested.

---


A Unity prototype in which an officer stands at the centre of one four-way junction and directs traffic with the official Belgian arm signals and a point-and-beckon hand gesture. It implements the organizer's six demo beats with a deterministic traffic model.

* **Editor used:** Unity **6000.3.30f1**. The brief specifies 6000.3.6f1, which is not installed on this machine. Both are in the same 6000.3 stream. Opening the project in 6000.3.6f1 should work after Unity's downgrade warning, but **this is unverified**.
* **Project:** no sponsor project was found in the workspace, so this project was created from scratch. Only the Golf, Van and Land Cruiser FBX files were imported from `FilesGameJam.zip`. The 138 MB city model was not imported; the junction is built from primitives, as the brief allows. `Male_13` was also left out: the officer is a capsule avatar with a chest badge and an arm line from each shoulder to its hand.
* **Packages:** Input System 1.20.1, XR Hands 1.7.3, OpenXR 1.16.1, XR Management 4.6.1, Test Framework 1.6.0, plus the official **VIVE OpenXR 2.5.1** (`com.htc.upm.vive.openxr`, git tag `versions/2.5.1`, commit `ae66f9c2`), which pulls in XR Interaction Toolkit 3.3.2 and XR Core Utils 2.6.0.
* **Two targets from one project:** Android = Focus 3 standalone with OpenXR + VIVE features. Standalone (Windows and the Editor) has **no XR loader**, so the desktop rehearsal is unchanged.
* **Colour space is now Linear** (OpenXR validation requires it on Android with OpenGLES). This also applies to the desktop build.

## Where things are

| What | Path |
|---|---|
| Main scene | `Assets/TrafficDemo/Scenes/TrafficDemo.unity` (or menu **XR Labs > Traffic Demo > Build Scene**, which rebuilds it deterministically) |
| Traffic model, lane policy, orders | `Assets/TrafficDemo/Runtime/TrafficCore.cs` |
| Gesture recognizer (arms, torso, finger point, beckon) | `Assets/TrafficDemo/Runtime/Gestures.cs` |
| One tick: frame -> recognizer -> controller -> traffic | `Assets/TrafficDemo/Runtime/DemoPipeline.cs` |
| Synthetic rehearsal body, CSV log | `Assets/TrafficDemo/Runtime/Rehearsal.cs` |
| Scene runner, visuals, HUD, keys | `Assets/TrafficDemo/Runtime/TrafficDemoRunner.cs` |
| Live headset adapter (isolated assembly, compiles only with `com.unity.xr.hands`) | `Assets/TrafficDemo/XR/LiveXRInputSource.cs` |
| Focus 3 XR configuration + XR build entry points (compiles only with the VIVE package) | `Assets/TrafficDemo/XREditor/TrafficXRSetup.cs` (menu **XR Labs > Traffic Demo > Configure Focus 3 (Android OpenXR)**) |
| Scene builder, model report, build entry points | `Assets/TrafficDemo/Editor/TrafficSceneBuilder.cs` |
| Tests | `Assets/TrafficDemo/Tests/EditMode/TrafficDemoTests.cs`, `Assets/TrafficDemo/Tests/PlayMode/TrafficDemoSceneSmokeTest.cs`, `Assets/TrafficDemo/Tests/PlayMode/TrafficDemoSixBeatRehearsal.cs` |
| Backups taken before XR changes | `Backups/pre-xr-config-20261212.zip` (before VIVE install), `Backups/pre-vive-config-20261212.zip` (before the Focus 3 configuration) |
| Test results, model report and preview, smoke screenshot, editor logs | `Logs/TrafficDemo/` |
| Builds (current) | Desktop rehearsal: `Builds/Desktop/TrafficControlVR.exe`. Focus 3 standalone: `Builds/Focus3/TrafficControlVR_Focus3.apk` |

## Launch in the Editor (desktop rehearsal)

1. In Unity Hub, choose **Add > project from disk** and select this folder. Open it with 6000.3.30f1 (or 6000.3.6f1).
2. Open `Assets/TrafficDemo/Scenes/TrafficDemo.unity` and press **Play**, then click inside the **Game** view so it receives the keys. Play mode in the Editor always uses the desktop XR settings (no loader), so it rehearses even when the active platform is Android. The HUD says `INPUT: EDITOR_REHEARSAL`.
3. The keys do not issue orders directly. They move a **synthetic skeleton** (headset, two hand trackers and finger joints, with small jitter). That skeleton goes through the same recognizer, controller and traffic code as the headset. The synthetic finger joints are only valid while the hand is within 65° of the head's forward direction, which mimics the camera's field of view.

| Key | Action |
|---|---|
| 1 | neutral (arms down, head straight) |
| 2 | raise right arm vertical (general stop) |
| 3 | both arms horizontal |
| 4 | left arm horizontal only |
| 5 | lower arms |
| H | head turn ±70° (view only) |
| B | body quarter turn (+90°, arms down) |
| P | look at and point the index finger at the next waiting lead car (cycles N, E, S, W) |
| K | open-hand beckon toward the selected car's direction of travel |
| S / X | head scratch / ordinary reach (false-activation checks) |
| F / T | toggle finger-tracking loss / hand-tracker loss |
| C | calibrate |
| R | reset |
| M | switch between the first milestone (one car) and the full demo |
| E | flush the log |
| N | operator reset: lanes back to priority to the right (logged as `operator`, not a gesture) |
| V | spectator camera: Overview → Behind officer → Top down → Slow orbit (view only, also works in LIVE_XR) |
| F1 | hide help |
| F2 | full diagnostics panel (view only, also works in LIVE_XR) |

**Demo script (seed 7):**
1. Beat 1 starts by itself: S1 waits at its line for E1 (East is on South's right), then follows.
2. Wait for N1/W1 to arrive. Press `2`: approaching cars stop after the 0.8 s reaction delay. Cars already inside the junction, or too close to stop, clear it.
3. Press `3` (or `4`): N and S wait; E and W go when their path is clear.
4. Press `5`: the policy persists. Press `H`: only the view changes.
5. Press `B`: the officer now faces east. E and W wait, N and S go. Committed cars finish.
6. Press `P` until a held lead car is outlined in yellow and marked `SELECTED`, then press `K`. Only that car leaves; its follower and the other held approach keep waiting.

When XR is active (`XRSettings.isDeviceActive`), the runner switches to `LIVE_XR`, starts a new log file and **disables the rehearsal keys**. It never falls back to keyboard input. `C` (calibrate), `E`, `F1`, `F2` and `V` still work.

**Spectator HUD (jury view, desktop window only, not in the headset):** top-left title and input badge (orange `EDITOR REHEARSAL` / green `LIVE VIVE FOCUS 3`); top-centre current lane order, colour coded (grey priority, amber directional, red general stop) with the last order, its source and any selected/released car; top-right compass of the four approaches (STOP / GO / YIELD with queue length) plus cars-through and on-screen counts; bottom-left officer pose, body heading and tracking dots; bottom-centre a toast for the last action; bottom-right the key help. It scales with window height; set the Game view zoom to 1x to see it all.

**Traffic flow:** every approach has a zebra crossing just outside the junction box. The stop line is 1 m before it (11 m from the centre), so a car told to stop waits **before** the crossing. A car already past the line, or too close to stop, finishes crossing. A car past the line that must still yield to cross traffic waits at the box edge, not on the zebra. Cars that leave the junction keep driving at cruise speed and are removed 70 m past the centre, out of view (the asphalt runs to 85 m). New cars arrive on every approach every 6–9 s while fewer than 3 are queued, so the scene never empties; after a long general stop, press `N` (or give a directional order) and the queues drain.

## Headset target (VIVE Focus 3)

### Deployment route: still to confirm with Sam
* **Standalone Android on the Focus 3** (built and configured here). Ultimate Trackers come through `XR_HTC_vive_xr_tracker_interaction`. The app runs on the headset itself.
* **Windows OpenXR app streamed to the Focus 3** (VIVE Business Streaming / SteamVR). Trackers come through `XR_HTCX_vive_tracker_interaction` (HTC VIVE Tracker Profile, SteamVR roles). It can be built with `TrafficXRSetup.BuildWindowsStreamingBatch` (output `Builds/WindowsXR/`). It has **not** been built, because the route is unconfirmed. The batch method puts the desktop target back to "no XR" afterwards.

### What is configured (Android), from `Logs/TrafficDemo/xr_config_android.txt`
* XR Plug-in Management > Android: **OpenXR loader**, initialize on startup.
* OpenXR features on: **VIVE XR Support** (`VIVEFocus3Feature`), VIVE Focus 3 controller profile, **VIVE XR - Interaction Group** with **VIVE XR Tracker** ticked (`ViveXRTracker`, extension `XR_HTC_vive_xr_tracker_interaction`) and VIVE Path Enumeration, and **VIVE XR Hand Tracking** (`ViveHandTracking`, provides the XR Hands subsystem `vive.openxr.feature.xrhandsubsystem`).
* Unity's generic XR Hands "Hand Tracking Subsystem" feature: **off**, so it is not used in place of VIVE's.
* Project Validation: one error (Gamma colour space). Fixed automatically by switching to Linear. Two optional warnings were also auto-applied as scripting defines (`USE_INPUT_SYSTEM_POSE_CONTROL`, `USE_STICK_CONTROL_THUMBSTICKS`); VIVE 2.5.1 supports both. **0 errors remain.**
* Player: `com.xrlabs.trafficcontrolvr`, min API 29, IL2CPP, ARM64.
* To re-apply, use the menu **XR Labs > Traffic Demo > Configure Focus 3 (Android OpenXR)**, or the batch method `TrafficDemo.EditorTools.TrafficXRSetup.ConfigureFocus3AndroidBatch`.

### How the live adapter reads the hardware (`LiveXRInputSource.cs`)
* **Head:** `XRNode.Head`. It drives the rig camera on `onBeforeRender` and in `LateUpdate`.
* **Ultimate Trackers:** Input System actions bound exactly as in HTC's 2.5.1 sample action map (`Samples > Commons > ActionMap`, map `XRTracker`): `<ViveXRTracker>{Ultimate Tracker 0..4}/devicePosition`, `deviceRotation`, `isTracked` and `trackingState`. They are created and enabled at runtime.
  * **Fault fixed:** the earlier version only accepted Input System `TrackedDevice`s. VIVE's `XrTrackerDevice` derives from `OpenXRDevice`, not `TrackedDevice`, so it would have shown **0 trackers**.
  * Any other non-HMD, non-hand device with a `devicePosition` control is also accepted. Legacy `UnityEngine.XR` tracked devices are accepted too, as a fallback.
  * A tracker is valid when `isTracked` is set (or `trackingState` has the Position bit) and the device updated within 250 ms. Tracker **buttons never gate readiness**.
  * The streaming route's `<XRViveTracker>{role}` bindings are also listed, so the same build shows them if the trackers come that way.
* **Roles:** left and right are assigned by moving each hand on its own during calibration, never by slot order. A spare tracker that stays still becomes the chest tracker.
* **Fingers:** the running `XRHandSubsystem`, with freshness taken from its `updatedHands` callback. A hand is valid only if all 10 required joints have a pose this frame.
* **Bare-hand pointing does not need the trackers.** Test `BareHandPointing_WorksWithTrackersOff_AndKeepsPolicy` covers this.
* **A stationary, tracked hand stays valid.** Freshness now comes from the runtime's update age instead of "has the position changed". A pose the runtime stops updating still counts as lost.
* **A lost or ambiguous target cancels the selection and any release the driver has not used yet.** Test `AmbiguousTarget_CancelsPendingRelease` covers this.

### Diagnostics shown on the headset and written to disk
The HUD inside the headset, and `DIAG_<mode>_<session>.txt` next to the CSV (one snapshot per second, flushed on every write), show:
* the build (version, **build GUID**, platform, Unity version), the device model and the **OS/firmware string**;
* the input source; whether editor simulation is ACTIVE or DISABLED;
* the active loader, the OpenXR runtime name, version and API version, whether each extension is enabled (`XR_HTC_vive_xr_tracker_interaction`, `XR_EXT_hand_tracking`, `XR_HTCX_vive_tracker_interaction`), and the enabled features;
* the head pose; which tracker bindings resolved; and, for every device seen, its layout, product and usages, valid flag, `isTracked`, `trackingState`, update age, dropout count and role (`LEFT`/`RIGHT`/`CHEST`);
* the XR Hands subsystem ID and running state, each hand's tracked flag, its valid joints out of 10, and finger dropouts;
* the torso source and body yaw.

Dropouts, recoveries, role assignments and calibration start/end are logged as `xr_event` rows in the CSV. Each change of a stream's validity is logged as a `validity` row.

### Install, run and retrieve logs (no device was connected to this computer)
```powershell
$adb = "C:\Program Files\Unity\Hub\Editor\6000.3.30f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe"
```
```powershell
& $adb devices -l
```
```powershell
& $adb install -r Builds\Focus3\TrafficControlVR_Focus3.apk
```
```powershell
& $adb shell monkey -p com.xrlabs.trafficcontrolvr -c android.intent.category.LAUNCHER 1
```
```powershell
& $adb shell getprop ro.build.display.id
```
```powershell
& $adb pull /sdcard/Android/data/com.xrlabs.trafficcontrolvr/files/TrafficDemoLogs .\Logs\Headset
```
The Focus 3 needs developer mode and USB debugging turned on. Accept the USB-debugging prompt inside the headset. `getprop` prints the firmware build for the workbook. HTC's hand-tracking guide requires firmware **≥ 6.0.999.980**.

### Smallest check for Sam
Launch with both Ultimate Trackers on and look at the line `Tracker bindings resolved:` in the HUD (or the DIAG file).
* `UT0,UT1` (or any two): the trackers are seen. Wave each hand during calibration and confirm that `[LEFT]` and `[RIGHT]` land on the correct hands.
* `NONE` with `Ext tracker: False`: the runtime did not enable `XR_HTC_vive_xr_tracker_interaction`. Check the firmware, that the trackers are paired in the headset's tracker app, and the LBE setting. Then compare with HTC's tracker sample on the same headset.
* `NONE` with `Ext tracker: True`: compare the device line the sample shows with ours. The only place to adapt is `PollCandidates()`.

## Logs

* Every session writes `<mode>_<session>.csv` plus `DIAG_<mode>_<session>.txt`.
* Editor: `Logs/TrafficDemo/EDITOR_REHEARSAL_<session>.csv`. The scripted six-beat rehearsal is kept as `Logs/TrafficDemo/rehearsal_six_beats.csv` and `rehearsal_six_beats_diag.txt`.
* Windows player: `%USERPROFILE%\AppData\LocalLow\DefaultCompany\TrafficControlVR\TrafficDemoLogs\`
* Headset: `/sdcard/Android/data/com.xrlabs.trafficcontrolvr/files/TrafficDemoLogs/LIVE_XR_<session>.csv`. The file stays readable while the app runs. Pull it with:
  ```powershell
  adb pull /sdcard/Android/data/com.xrlabs.trafficcontrolvr/files/TrafficDemoLogs .
  ```

File names start with the input mode, so editor traces never mix with physical trials. Columns: `session_id, build, input_mode, t_sim, utc, event, headset_valid, left/right_tracker_valid, left/right_joints_valid, torso_source, body_yaw, body_axis, recognized_pose, order, selected_id, released_id, lane_policy, policy_version, vehicle_id, detail`. Events include `order_accepted/rejected`, `policy`, `select`, `release`, `selection_expired`, `no_return`, `brake`, `enter`, `clear`, plus a `sample` row every 0.2 s.

**Measured driver delay** is the `brake` row's `t_sim` minus the `order_at=` value in its detail, for brake rows where `policy_v>0` and `why=` names the order. Far cars brake later by design, because they plan a comfortable stop.

**`Headset_Tests.xlsx` was not modified.** No headset trial has been run, so there is nothing observed to record. Its Results formulas (124) and Trials dropdowns (case, input, outcome, pose validity) are untouched. Synthetic rehearsal results belong only in rows with Input = `Editor`, and the six-beat rehearsal log is there if the team wants to enter them.

## How it works (decisions to review)

* **Lane policy is separate from the transient pose.** Modes: `Normal` (priority to the right), `GeneralStop`, and `Directional(stop axis)`, plus one single-use released vehicle ID. Each approach shows `STOP`, `MAY DRIVE` or `PRIORITY TO RIGHT`, and each waiting car shows the reason it is waiting. A general stop or directional order clears any pending release and the selection.
* **Arm rules:** shoulder = head − 0.24 m (calibrated) ± 0.19 m along the *torso* right axis. Hand = tracker + calibrated tracker-to-hand offset.
  * Vertical: reach > 75 % of arm length and `dir.y > 0.88`. Hysteresis keeps it until 65 % reach / `dir.y > 0.80`.
  * Lateral: reach > 75 %, `|dir.y| < 0.42`, and the horizontal direction within ~30° of the body side axis (stays until ~40°).
  * A hand within 0.28 m of the head never counts (head scratch, headset adjustments).
  * A pose must be held 0.35 s.
* **Priority:** vertical > horizontal > finger gestures. Finger gestures are ignored while an arm order pose is up.
* **Rearming:** the pose family that issued the last order must be left for 0.25 s before it can issue again.
* **No accidental lateral stop:** a visible pointing hand, or a visible open hand while a car is selected, never counts as a lateral stop.
* **Torso:**
  * A chest tracker is used if one is identified during calibration (a spare tracker that stays still while the hands wave).
  * Otherwise the heading comes from the left-to-right hand baseline: hands 0.25 to 2.0 m apart, height difference < 0.4 m, stable within 8° for 0.6 s. Finger gestures and samples flipped by more than 135° (crossed hands or swapped roles) are rejected.
  * The axis switches only past 55°, so a skewed pointing pose cannot swap it.
  * The head is never used for heading, so a head turn cannot change the policy. When no reliable estimate exists the HUD shows `Held (n s)`.
  * A body quarter turn re-issues the directional order with the new axis; outside directional mode it is ignored.
* **Pointing:**
  * Valid joints, with the index extended and the middle, ring and little fingers curled (judged by tip vs proximal distance to the wrist). The ray runs from the index proximal joint to the tip.
  * Hit test: a 2.5° cone against car footprints. Exactly one hit for 0.3 s selects the car, but only the lead car of an approach that is being held.
  * More than one hit counts as ambiguous and expires the selection.
* **Beckon:** an open hand moves ≥ 0.10 m toward the neck, then ≥ 0.15 m along the selected car's travel direction, each phase within 0.7 s. It is one-shot (1 s cooldown) and needs a selection; it is never manufactured without one.
* **Selection expiry:** finger joints lost on both hands for > 0.25 s, an ambiguous hit, the target vanishing or entering, a 6 s timeout, or any superseding lane order.
  * Lowering the pointing hand out of camera view therefore expires the selection. Keep the hand in view between point and beckon.
  * Losing fingers never changes the lane policy.
* **Freshness:** a stream counts as valid only if the runtime reports it valid **and** updated it within 0.3 s (Input System trackers: 250 ms; finger joints: 0.2 s from the `updatedHands` callback). A still hand that keeps being updated is valid. A frozen pose the runtime stopped updating counts as lost.
* **Traffic:**
  * Straight-through movements only.
  * Cruise 8 m/s, accel 2, comfort decel 3, emergency 6 m/s², reaction 0.8 s, 2 m queue gap.
  * Point of no return: if `d < v·t_r + v²/(2·6)` when a stop is ordered, the car clears.
  * A car may enter only if no crossing car is inside the junction or committed to it.
  * Priority to the right applies to a lead car within 25 m. An exact four-way tie is broken by letting North go first.
  * Starvation guard (demo courtesy, not in the Belgian code): a lead car that has waited more than 10 s is let through by the car on its right if that car can still stop at its line (braking up to 4.5 m/s²). The longest waiter wins, so two guards never release crossing cars together. Without it a steady stream on the right blocked a road for minutes (seen in the editor on 2026-12-12).
* **Lifecycle:** Approaching → Entered (crossed the box edge) → Cleared (left the box). Cleared cars keep moving and follow the car ahead on their exit road; they are removed at 70 m. (Before 2026-12-12 cleared cars were frozen and never reached the removal distance, which is why cars stopped after the junction.)
* **Pointing occlusion:** if the pointing ray passes through the nearest car's body, cars behind it are hidden and the nearest one is the target. A ray that only grazes cars (passes between them) stays ambiguous.
* **Deliberately not built:** turning movements, the "slow" state, traffic lights, the swinging red light, pedestrians, sound, multiple officers, and the practical gestures beyond the beckon.

## Verification on this machine (6000.3.30f1)

| Check | Command (from the project folder; `$U` = path to `Unity.exe`) | Result (2026-12-12) |
|---|---|---|
| Focus 3 configuration | `& $U -batchmode -projectPath . -buildTarget Android -executeMethod TrafficDemo.EditorTools.TrafficXRSetup.ConfigureFocus3AndroidBatch` | OK. Report: `Logs/TrafficDemo/xr_config_android.txt`. 0 validation errors |
| EditMode tests | `& $U -batchmode -projectPath . -runTests -testPlatform EditMode -testResults Logs/TrafficDemo/editmode-results.xml` | **34/34 passed** (rerun after the traffic/crossing changes, on a copy at `C:\Users\Asus\UnityWork\_ci\TrafficControlVR` because the editor had the project open) |
| PlayMode smoke + scripted six-beat rehearsal + 3-minute continuous traffic | same with `-testPlatform PlayMode -testResults Logs/TrafficDemo/playmode-results.xml` | **3/3 passed** (`smoke_general_stop.png`, `rehearsal_six_beats.csv`, `rehearsal_six_beats_diag.txt`) |
| Desktop build (no XR) | `... -buildTarget StandaloneWindows64 -executeMethod TrafficDemo.EditorTools.TrafficSceneBuilder.BuildWindows` | Succeeded, 93.2 MB, `Builds/Desktop/`, build GUID `a7097310ed4a41d9b329261194673823`. A 15 s headless run logged `xrDeviceActive=False`, `EDITOR_REHEARSAL`, beat 1 |
| Focus 3 APK (OpenXR + VIVE) | `... -buildTarget Android -executeMethod TrafficDemo.EditorTools.TrafficXRSetup.BuildFocus3Batch` | **Succeeded**, `Builds/Focus3/TrafficControlVR_Focus3.apk`, 36.8 MB, SHA-256 `ce889cd3…ce19ba`. Built from a copy at `C:\Users\Asus\UnityWork\TrafficControlVR` (see the note below). Manifest checked with `aapt`: `org.khronos.openxr.intent.category.IMMERSIVE_HMD`, OpenXR permissions, `wave.feature.handtracking`, `wave.feature.tracker`; libs `libopenxr_loader.so`, `libUnityOpenXR.so`, `libUnityOpenXRHands.so`, `libviveopenxr.so`, arm64-v8a, API 29. **Not installed: no device connected.** Built before the 2026-12-12 traffic/HUD changes: rebuild before the event |

**Main working project (from 2026-12-12): `C:\Users\Asus\UnityWork\TrafficControlVR`**, outside OneDrive. Android builds inside OneDrive failed, because OneDrive locks files under `Library/Bee` (Gradle `AccessDeniedException`, `Unable to rename state file`). The old copy at `C:\Users\Asus\OneDrive\Claude\TrafficControlVR` is frozen and is no longer updated. It was first copied over with:

```powershell
robocopy C:\Users\Asus\OneDrive\Claude\TrafficControlVR C:\Users\Asus\UnityWork\TrafficControlVR /MIR /XD C:\Users\Asus\OneDrive\Claude\TrafficControlVR\Library\Bee C:\Users\Asus\OneDrive\Claude\TrafficControlVR\Temp C:\Users\Asus\OneDrive\Claude\TrafficControlVR\Builds C:\Users\Asus\OneDrive\Claude\TrafficControlVR\Logs C:\Users\Asus\OneDrive\Claude\TrafficControlVR\Backups
```

The tests cover:
* default priority (yield to the right), a four-way tie without deadlock;
* the general stop: cars inside clear, cars too close clear;
* the measured 0.8 s driver delay;
* horizontal with both arms, the left arm and the right arm;
* a permissive approach yielding to an occupied junction;
* lowering the arms;
* head turn vs body quarter turn; a committed car finishing after a turn; a body turn with no directional order;
* a general stop overriding a directional order and a pending release;
* a unique target release (follower and other approach keep waiting); no release without a target;
* finger loss, timeout and ambiguous-target expiry;
* neutral motion and pointing at a side car producing no order;
* tracker loss, a frozen (no longer updated) pose, a still but updated hand staying valid, crossed hands;
* bare-hand pointing and beckon with the trackers off; an ambiguous target cancelling a pending release;
* the CSV format;
* regression (cars stopping after the junction): a cleared car keeps driving and is removed at 70 m; cleared cars never stop or overlap under any order;
* a stopped car waits before the zebra; a car already on the crossing finishes when a stop is given; a car past the line held by cross traffic waits at the box edge;
* a steady stream on the right does not starve a road, and crossing cars are never in the box together;
* 3 minutes of continuous traffic in the real scene (never empty, > 30 cars removed, queues capped, no overlaps, no car waiting > 35 s, every approach gets through), then a 40 s general stop and `N` drains the queues.

**Model check** (`Logs/TrafficDemo/model_report.csv`, `model_preview.png`):

| Model | Normalized length | Renderers | Triangles | Note |
|---|---|---|---|---|
| Golf | 4.25 m | 2 | 9.5k | long axis was X: rotated 90° |
| Van | 4.9 m | 8 | 15.6k | front faced −Z: flipped 180° |
| Land Cruiser | 4.95 m | 29 | 21k | front faced −Z: flipped 180° |

The preview shows the bonnet facing the travel marker for all three. The models have no textures and are tinted per model. Imported colliders are removed: pointing uses the car footprint, not physics. With at most about 12 cars this stays well under a mobile budget, though the Land Cruiser's 29 renderers are the main draw-call cost if frame rate drops.

## Still awaiting the headset

Nothing below has been observed. **No device was connected** (`adb devices -l` listed none).
1. **Route:** standalone or PC streaming (the question for Sam). If it is streaming, build `BuildWindowsStreamingBatch` instead.
2. **Editor version:** this project uses 6000.3.30f1; the brief names 6000.3.6f1. Ask Sam whether the jury machine needs 6000.3.6f1. Opening the project there is untested.
3. **Firmware** (`adb shell getprop ro.build.display.id`) ≥ 6.0.999.980, and the LBE mode setting.
4. The APK starts on the Focus 3 and the HUD shows `Loader: OpenXRLoader`, the runtime name, `Ext tracker: True` and `hand: True`.
5. Both Ultimate Trackers resolve (`UT0`/`UT1`…) with update ages under 250 ms, and the roles land on the correct hands.
6. Finger joints 10/10 with **bare hands, trackers off** (F01), then with **trackers mounted and on** (F02), at the same car positions.
7. Thresholds on real arms (A01–A03, N01), the tracker-to-hand offset, and the camera field of view (the rehearsal assumes 65°).
8. **Head turn vs physical quarter turn** with arms lowered (B02/B03), using the hand-baseline torso estimate or a spare chest tracker.
9. Point, then beckon, on a real hand (D01), plus finger loss and ambiguity (D02/D03).
10. Driver delay and gesture latency taken from the `LIVE_XR` logs.

### Field card (wearer and observer)
1. **First milestone:** put on the headset with the trackers on the backs of both hands, launch the app and follow the five calibration prompts (3 s each).
   * **Pass:** the HUD shows `trkL:OK trkR:OK`, with `[LEFT]` and `[RIGHT]` on the correct hands.
   * **A01:** raise the right arm straight up for half a second. The HUD shows `Order: GeneralStop [LIVE_XR]` and the approaching car stops.
2. **F01:** turn both trackers off and point a bare index finger at a held lead car five times. Pass means it is marked `SELECTED`.
3. **F02:** repeat F01 five times with both trackers mounted and on.
4. **B02:** with N/S stopped (both arms horizontal, then lowered), turn only the head. The policy version must not change. **B03:** turn the whole body a quarter turn with arms lowered. The stopped axis changes to E/W.
5. **D01:** point at a held lead car, keep the hand in view, and beckon toward its direction of travel. Only that car leaves.
6. After each case, run the `adb pull` command and enter one row per attempt in `Headset_Tests.xlsx` (Trials sheet, Input = `Focus 3`), with the session ID from the CSV name. Mark a real miss as Fail, an attempt stopped by a missing prerequisite as Blocked, and leave cases you didn't run blank.

### Jury explanation
"An officer stands in the middle of the junction wearing a VIVE Focus 3, with an Ultimate Tracker on the back of each hand. The trackers give the arm signals: a raised arm stops everyone, and horizontal arms stop the traffic in front and behind. The headset's cameras read the index finger, to point at one waiting car, and the beckon that waves it through. The officer's body orientation, not head gaze, decides which road is stopped, so looking around never changes an order. The cars obey with a realistic reaction time, and a car that is too close to stop safely is allowed to clear." Only state numbers from the workbook's Focus 3 rows.
