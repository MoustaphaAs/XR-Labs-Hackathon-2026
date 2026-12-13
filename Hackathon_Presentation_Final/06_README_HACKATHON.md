# Road Police VR: Gesture-Based Traffic Control Training

![Road Police VR: the officer at the junction](08_Selected_Screenshots/01_officer_at_junction_midday.png)

**XR Labs Belgium · CrossTechXperience Hackathon 2026 · 13 December 2026**

| | |
|---|---|
| Team | [Team name] |
| Students | [Student name] ([school / university]) · [Student name] ([school / university]) · [Student name] ([school / university]) · [Student name] ([school / university]) |
| Organisation | [Organisation / schools] |
| Team picture | `[add team_photo.jpg and link it here]` |
| Presentation | [Canva or slides link] |
| Repository | https://github.com/MoustaphaAs/XR-Labs-Hackathon-2026 |

## Pitch (about 200 words)

Belgian road police direct traffic with three legal arm gestures, and all three mean stop. Who may drive depends on how the officer's body faces each road. Training this on a real road is risky, so XR Labs Belgium asked whether an officer could practise it in virtual reality, with the HTC VIVE equipment their simulator already uses.

That is harder than it sounds. The trackers on the trainees' hands can block the headset cameras that read the fingers. The official signals, an arm straight up or arms out to the side, leave the camera view. The headset measures where the officer looks, not where the body faces. And a pointing gesture should reach one driver only.

Road Police VR combines two tracking sources. VIVE Ultimate Trackers on both wrists give the arm signals everywhere. The Focus 3 cameras add finger gestures such as pointing and beckoning. The body direction is taken from the line between the wrists, not from the gaze, so officers can look around freely without changing an order. No controllers or chest tracker are needed.

Virtual drivers follow the Belgian rules: officer orders override priority to the right, stops persist, and cars past the point of no return clear the junction. The prototype passes 135 automated tests on the desktop. Headset validation is the next step.

## Problem statement

XR Labs builds a VR simulator for police, customs and defence, in which trainees wear trackers on the backs of their hands. The challenge: let an officer direct traffic at a four-way intersection with arm and hand gestures, and make virtual drivers respond correctly. Four difficulties come from the brief:

1. Trackers on the hand may disrupt camera hand tracking.
2. Vertical and horizontal arm signals fall outside the camera view.
3. Who must stop depends on the officer's body orientation, while the headset only measures the head.
4. Gestures are directed: pointing selects one driver.

## Solution

- **Hybrid tracking:** Ultimate Trackers on both wrists for arm signals, including above the head and to the side. The headset camera hand tracking provides up to 26 joints per hand when the headset reports them as valid, for pointing, beckoning, palm stop and menu pinch.
- **Body, not gaze:** the torso direction is perpendicular to the horizontal line between the wrists. The head may turn up to 65° either side without changing any order. A quarter turn changes the stopped roads once the new direction holds for 0.6 s.
- **Safe tracking loss:**
  - Lost fingers pause the finger gestures and cancel a selection; arm signals keep working.
  - A lost tracker blocks that arm and shows a warning.
  - No tracking data is ever invented.
- **Traffic simulation:**
  - Priority to the right, and officer precedence over it.
  - Persistent directional stops.
  - Reaction delays of 0.4–0.9 s.
  - A braking point of no return, safe following distances and continuous spawning.
  - Trucks that brake later, turning cars with indicators.
  - Distracted and impatient drivers, ambulances, collisions and gridlock detection.
- **Training game:**
  - Tutorial with a ghost officer.
  - Incident training: distracted driver, early release, ambulance priority, officer inaction.
  - Endless and Timer modes, with Morning, Midday and Evening rush shifts.
  - Five weathers.
  - English, French and Dutch.

## Technology stack

- Unity 6000.3.30f1 (the brief requested 6000.3.6f1, in the same Unity 6.3 line; opening in 6.6f1 is untested), built-in render pipeline, C#.
- OpenXR 1.16.1 with the official HTC VIVE OpenXR 2.5.1 package (VIVE XR Tracker and VIVE XR Hand Tracking features).
- Unity XR Hands 1.7.3, Input System 1.20.1, XR Interaction Toolkit 3.3.2 (dependency).
- Unity Test Framework: 113 EditMode and 22 PlayMode tests.

## Hardware requirements

| Item | Use |
|---|---|
| HTC VIVE Focus 3 (firmware 6.0.999.980 or later, hand tracking enabled) | Head pose and camera hand tracking |
| 2 × VIVE Ultimate Tracker with wrist mounts | Wrist position and rotation, worn on the backs of the wrists |
| Windows PC with USB-C | Installing the APK and collecting logs; also runs the desktop rehearsal build |
| Clear play area of about 2 m × 2 m | As in the brief |

No controllers and no chest tracker are needed.

## Installation

1. **Desktop rehearsal (no headset):** run `Builds/Desktop/TrafficControlVR.exe` and choose **Demo** for the six official scenarios. The keys are listed in `Docs/CONTROLS.md`: 2 general stop, 3 arms out, 5 lower arms, H head turn, B quarter turn, P point, K beckon.
2. **Focus 3:** enable developer mode and USB debugging, pair and map both trackers, connect USB-C, then run `Tools\Deploy-Focus3.cmd`. It installs `Builds/Focus3/TrafficControlVR_Focus3.apk`, launches it and saves logs. Follow the 8 calibration steps in the headset.
3. **Unity project:** open the project with Unity 6000.3.30f1, then use **XR Labs > Road Police > Play Game Scene**. The large city assets (`Assets/TrafficDemo/City`) are not in Git and must be copied separately (see `Docs/SCENE_WIRING.md`).

## Results

| Verified (desktop) | Needs physical validation |
|---|---|
| 113/113 EditMode and 22/22 PlayMode tests pass | Wrist tracker accuracy |
| Windows build and Focus 3 APK (about 75 MB) built | Finger recognition with trackers fitted |
| VIVE OpenXR configuration check: 0 issues | Gesture recognition reliability and latency |
| Six official scenarios run in the desktop rehearsal | Physical body rotation, frame rate, long-session calibration |

No headset measurements have been taken yet, so no accuracy, latency or user-test figures are claimed.

## Known limitations

- Not yet tested on the physical Focus 3 with Ultimate Trackers. Combined hand tracking and trackers in LBE mode is also untested.
- One officer at one four-way intersection. There are no pedestrians, cyclists or traffic lights.
- The slow-down, speed-up and rotating-forearm gestures are not implemented.
- When no wrist baseline exists, for example during a one-arm pose, the traffic direction is held. A turn made then is accepted once the arms are symmetric again.
- Built with Unity 6000.3.30f1 instead of 6000.3.6f1.

## Future improvements

1. Hardware validation on the Focus 3: bare hands versus wrist-mounted trackers, recognition rate, false positives and latency, measured from the existing session logs.
2. Professional validation with XR Labs and Belgian road police instructors.
3. Instructor dashboard, performance analytics, replay and personal feedback.
4. Reuse the gesture recogniser in other professional XR training.

## Assets and references

- XR Labs Belgium, *Hackathon use case: VR traffic control by the road police* (challenge brief), including Wegcode art. 4.2 (Royal Decree of 1 December 1975) and Code van de openbare weg art. 4 (Royal Decree of 3 June 2024).
- Hackathon kit (`FilesGameJam.zip`): city model `City_1_Map_FBX.fbx`, Volkswagen Golf, Toyota Land Cruiser and van models, `Male_13` officer character. Supplied by the organisers.
- RoadPolice expansion kit sounds (horns, sirens, impact, ambience), supplied with the expansion package.
- Created by the team: traffic simulation, gesture recognition, tracking fusion, avatar IK, game modes, UI icons, whistle and defeat sounds, diagrams.
- Unity packages: OpenXR, XR Hands, Input System, XR Interaction Toolkit; HTC VIVE OpenXR 2.5.1.
- Event branding: CrossTechXperience / Interreg France–Wallonie–Vlaanderen, co-funded by the European Union.

*Prepared for review: this file does not replace the repository README and has not been published.*
