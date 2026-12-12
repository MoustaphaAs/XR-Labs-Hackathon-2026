# Headset testing checklist (VIVE Focus 3)

Nothing in this list has been seen on a real headset yet. Record each attempt in `Headset_Tests.xlsx` with Input = `Focus 3`; never enter desktop or synthetic results there.

## Before the session

- [ ] Firmware is 6.0.999.980 or later (hand tracking): `adb shell getprop ro.build.display.id`.
- [ ] Developer mode and USB debugging are on.
- [ ] Both Ultimate Trackers are paired and charged; the trackers are mounted on the backs of the wrists.
- [ ] Install: `adb install -r Builds\Focus3\TrafficControlVR_Focus3.apk`.

## Start-up

- [ ] Diagnostics (F2 or the head-locked text) show `Loader: OpenXRLoader`, `Ext tracker: True`, `hand: True`, `Tracker bindings resolved: UT0,UT1`.
- [ ] Calibration prompts appear in the world menu; after them `trkL:OK trkR:OK` with LEFT and RIGHT on the correct wrists.
- [ ] You stand at the centre of the junction in the city; the menu floats at 1.5 m in front at eye height.
- [ ] Look down: you see the headless first-person body; its hands follow the trackers.

## Menu

- [ ] A ray appears from each tracked hand; the dot lands on the buttons.
- [ ] A pinch clicks exactly once; a pinch while aiming at nothing does nothing.
- [ ] Pinching in the menu issues no traffic order (traffic stays frozen).
- [ ] Language buttons change every label.

## Gestures (5 tries each; note false triggers)

| Id | Do | Pass |
|---|---|---|
| A01 | right arm straight up | `GENERAL STOP`, approaching cars stop before the zebra |
| A02 | both arms out to the sides, then lower them | directional stop, order stays after lowering |
| B02 | keep arms down, turn only the head 60 degrees left and right | orders unchanged |
| B03 | arms down, turn the whole body 90 degrees | stopped axis swaps; committed cars finish |
| D01 | point at a waiting lead car, then beckon | only that car leaves |
| P01 | open palm at one approaching car | only that car stops (`■ HELD`) |
| W01 | hand to mouth | `(!) DISTRACTED` drivers become normal; no car is released |
| F01 | trackers off, bare hands: point at the same cars | finger tracking quality without trackers |
| F02 | trackers on: point at the same cars | finger tracking quality with trackers on the wrists |
| N01 | scratch your head, adjust the headset, reach for something | no order |

## Game

- [ ] Tutorial: the ghost officer is 3 m in front, mirrored, demonstrating each gesture; dots count 1/3, 2/3, 3/3.
- [ ] Timer Hard for 180 s: frame rate stays smooth (note any stutter and the scene).
- [ ] The HUD is readable, low on the left, and the Pause button works with a pinch.
- [ ] Game over and victory panels appear in front of you.

## Afterwards

- [ ] `adb pull /sdcard/Android/data/com.xrlabs.trafficcontrolvr/files/Logs` and keep the CSV and diagnostics files with the workbook rows.

## Thresholds to revisit only with real data

`GestureConfig` in `Config/RoadPoliceGame.asset`: hold 0.35 s, extension 0.75/0.65 of reach, vertical dir.y 0.88/0.80, lateral 0.85/0.75, whistle radius 0.12 m and hold 0.25 s, palm hold 0.4 s, head free 65 deg, axis switch 55 deg, pinch 0.02/0.04 m.
