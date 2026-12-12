# Headset testing checklist (VIVE Focus 3 + two Ultimate Trackers, no controllers)

Nothing in this list has been seen on a real headset yet. Record each attempt in `Headset_Tests.xlsx` with Input = `Focus 3`; never enter desktop or synthetic results there.

## Before the session

- [ ] Firmware is 6.0.999.980 or later (needed for hand tracking). `Tools\Deploy-Focus3.cmd` prints it.
- [ ] Developer mode and USB debugging are on in the headset settings.
- [ ] Both Ultimate Trackers are paired with the headset and charged (in the headset's tracker settings), and the tracking map is set up.
- [ ] The trackers are strapped to the **backs of the wrists** (not on the palm side), so the headset cameras can still see the fingers.
- [ ] Hand tracking is enabled in the headset settings.

## Deploy (one click)

- [ ] Plug in the USB-C cable, double-click `Tools\Deploy-Focus3.cmd`.
  - "unauthorized": put the headset on, accept "Allow USB debugging" (tick Always allow), run it again.
  - It installs `Builds\Focus3\TrafficControlVR_Focus3.apk`, launches the game and saves logs in `Logs\Headset\<time>\` after 30 s.
- [ ] Later logs: double-click `Tools\Pull-Focus3-Logs.cmd`.

## Guided calibration (starts by itself; "Recalibrate" in the menu, the pause menu or the tracking test page restarts it)

| Step | What you do | Pass |
|---|---|---|
| 1 | put the headset on | ● Headset |
| 2 | switch both trackers on | "Trackers: 2" (a third tracker farther than 1.5 m is ignored) |
| 3 | hold both hands in front of you (or raise the LEFT hand above your head) | "L/R ●" |
| 4 | hold both hands in front of the headset, fingers spread | "Left hand 26/26", "Right hand 26/26" |
| 5 | open and close both hands | L ●● R ●● |
| 6 | stretch both arms sideways at shoulder height | moves on after 1 s |
| 7 | lower both arms | moves on after 1 s |
| 8 | stand straight facing the NORTH road | eye height and arm length shown |

A step that cannot be met times out with a warning (for example no trackers -> bare-hand mode, arm orders off). "Skip step" moves on by hand.

## First-person body

- [ ] Look down: your officer body, arms and hands are where your real arms are; no head inside the camera; no second pair of hands.
- [ ] Open and close your hands: the virtual fingers open and close; thumb moves; pointing shows a pointing index finger.
- [ ] Turn your wrists: the virtual hands turn the same way without twisting the forearm.
- [ ] Raise both arms above your head and stretch them sideways (hands outside the cameras' view): the arms keep following (trackers).
- [ ] Hide one hand behind your back: its fingers relax slowly to a neutral pose; show it again: they follow again.
- [ ] Crouch a little: the body lowers instead of the shoulders entering the camera.

## Tracking test page (main menu > Tracking test)

- [ ] Headset connected/tracked; **camera-head offset about 0 cm** (anything larger means a pose is applied twice: report it).
- [ ] Left/right tracker tracked, data age under ~50 ms.
- [ ] Left/right hand detected with 26/26 joints when in view.
- [ ] Pinch shows PINCH while thumb and index touch; the click counter rises once per pinch.
- [ ] "Hand skeleton: ON" draws white bones on your real fingers and a cube on each tracker; the cube's small bar shows the tracker's forward axis.
- [ ] Frame rate (note the value in the full city scene and during Timer Hard).

## Menus with hands only

- [ ] A ray appears from a raised hand; hanging hands show no ray.
- [ ] Button under the ray turns light; a pinch clicks once; holding the pinch does not repeat.
- [ ] Do with hands only: language, Tutorial, Endless, Timer > Easy/Medium/Hard, Pause (HUD button), Resume, Restart, Return to menu, Recalibrate.

## Police gestures (5 tries each; note false triggers)

| Id | Do | Pass |
|---|---|---|
| A01 | one arm straight up | `GENERAL STOP`; approaching cars stop before the zebra |
| A02 | both arms out sideways, then lower them | directional stop; order stays after lowering |
| B02 | arms down, turn only the head 60° left and right | orders unchanged |
| B03 | arms down, turn the whole body 90° | stopped roads swap; committed cars finish |
| D01 | point at a waiting lead car, then beckon | only that car leaves |
| P01 | open palm at one approaching car | only that car stops (`■ HELD`) |
| W01 | hand to mouth | distracted drivers wake; no car released |
| L01 | hide your fingers while a car is selected | selection cancelled; arm orders still work |
| L02 | cover a tracker / switch one off | HUD "TRACKER LOST: arm orders off"; no arm order until it returns |
| N01 | scratch your head, adjust the headset, reach for something | no order |

## Expansion (colour, weather, traffic, incidents)

- [ ] Colours look right in both eyes: city textures, officer vest (yellow), shirt (light blue), trousers (navy), skin, hands.
- [ ] Each weather from the menu: rain streaks and snowflakes around you in both eyes, no flicker; menus stay readable in fog.
- [ ] Frame rate in Rain and Snow during Timer Hard (tracking page). Particles are already reduced to 45 % on Focus 3.
- [ ] Siren: comes from the ambulance's direction and follows it; stops after it clears and on Return to menu.
- [ ] Turning cars: amber indicators visible from the officer's position before the car enters; cars curve without crossing kerbs.
- [ ] A crash: pieces fly briefly and stop; nothing passes through you; the result screen explains what happened.
- [ ] Incident training with real gestures: each exercise lost once and cleared once.
- [ ] Turn your whole body 90 degrees with arms down: the first-person feet and body turn with you; turning only your head does not.

## Update 3 checks

- [ ] Raise one arm with the hand outside the headset cameras, fingers untracked, head turned: banner GENERAL STOP; every road stops; the banner says ALL APPROACHES STOPPED only once they have.
- [ ] Look down: only sleeves, arms, hands and fingers; no torso, legs or head. Shoulder end of the sleeve visible only when looking at your shoulder.
- [ ] Turn 45, 90, 180, 270, 360 degrees with arms relaxed: Rotation check page shows both wrists OK; virtual arms never cross. Look sideways: torso unchanged.
- [ ] Hand pose check: open, fist, one finger, two fingers recognized on each hand; one-finger point never reads as two.
- [ ] Point at a waiting car (SELECTED / WAITING FOR COMMAND), open the hand and beckon: only that car goes; the next stops at the line.
- [ ] Whistle: one sound per hand-to-mouth gesture, audible over rain and the siren; holding the hand there does not repeat.
- [ ] Fog: nearby cars clear, distant ones fade; menus readable; spectator view still shows traffic.
- [ ] Ambulance countdown readable from the centre and changing colour; disappears after it passes.
- [ ] Hold everyone with a general stop for 5 s: horns, warning, restless car, then the WASTED screen; the view never moves by itself; hand ray and pinch work on the result screen.
- [ ] Car close-ups: separate glass, tyres, rims, lamps, grille; different paint finishes.

## Bare hands versus trackers mounted

Run the same 10 points and pinches twice and fill in:

| Measure | Bare hands (trackers off) | Trackers on the wrists |
|---|---|---|
| Joints valid (tracking page, hands in front) | /26 | /26 |
| Finger dropouts per minute (page counter) | | |
| Correct car selected out of 10 points | /10 | /10 |
| Pinch clicks out of 10 tries | /10 | /10 |
| Arms above head / sideways still followed | no (cameras only) | |

## Update 4 checks (icon menu, shifts, fog, body pivot)

- [ ] Menu by hand ray + pinch: mode tiles, the five weather icons and the three flags each select on one pinch. The selected weather and flag show a blue tile with a yellow bar.
- [ ] Shift page: point at each shift and see the city light change (morning gold, noon white, dusk orange with headlights) before starting.
- [ ] Evening rush: headlights readable; frame rate at dusk in the light scene.
- [ ] Fog: cars visible from about 25-30 m; ground mist drifting around the junction, no flat sheets in front of the eyes when looking down; frame rate with mist (45 puffs in the Focus 3 scene).
- [ ] Body pivot with trackers on: turn 90, 180 and 360 deg with arms down. Look down: shoulders, arms and hands turn with you, no crossing.
- [ ] Turn while pointing at a car, then lower the arm while looking back over the shoulder: within about half a second the body (and, once steady, the traffic axis) takes the new direction.
- [ ] Trackers switched off (or out of range): turn around. The visible body follows the head once it turns more than about 65 deg, then settles behind the gaze within a few seconds. No traffic order changes.
- [ ] Bare hands only (trackers off): with both hands in front of the headset, a turn moves the body (optical wrists).

## Afterwards

- [ ] `Tools\Pull-Focus3-Logs.cmd`; keep the CSV, diagnostics and logcat files with the workbook rows.

## Thresholds to revisit only with real data

`GestureConfig` in `Config/RoadPoliceGame.asset`: hold 0.35 s, extension 0.75/0.65 of reach, vertical dir.y 0.88/0.80, lateral 0.85/0.75, whistle radius 0.12 m and hold 0.25 s, palm hold 0.4 s, head free 65°, axis switch 55°, pinch 0.02/0.04 m. Avatar: wrist smoothing 12 ms, finger smoothing 40 ms, wrist limit 85°.
