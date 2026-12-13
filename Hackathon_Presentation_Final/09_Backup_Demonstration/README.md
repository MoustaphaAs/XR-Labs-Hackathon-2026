# Backup demonstration

Use this if the headset and the desktop build both fail during the jury demo.

| File | Content |
|---|---|
| `Backup_Demo_Sequence.mp4` | 54-second captioned slideshow: title, the six official scenarios, closing card (1920×1080) |
| `00_backup_frame.png` … `08_backup_frame.png` | The same frames as images, to click through manually |
| `CapturePresentation.cs` | Unity capture script that records real video frames of all six scenarios in the city scene (see below) |

**Honesty:**
- Scenarios 1, 2 and 6 are real desktop captures, made with simulated input (the desktop rehearsal).
- Scenarios 3, 4 and 5 are diagrams, labelled "Diagram, not a screenshot" on every frame.
- Nothing here is headset footage.

## Why scenarios 3–5 are diagrams

A new recording in Unity was blocked on 13 December 2026: Unity Hub's sign-in had expired ("Token not found in cache"), so batch-mode Unity could not start. Simulated keystrokes also don't reach the built desktop game.

## Make a real video of all six scenarios (recommended, 5 minutes)

**Option A, fastest:** run `Builds/Desktop/TrafficControlVR.exe`, press **Win+Alt+R** (Windows Game Bar) to record, click **Demo**, then press **2, 3, 5, H, H, B, P, K** with a few seconds between each. Stop with **Win+Alt+R**. The HUD shows DESKTOP REHEARSAL, so the input is clearly simulated.

**Option B, scripted, best quality:**
1. Sign in to Unity Hub again.
2. Copy `CapturePresentation.cs` into `C:\Users\Asus\UnityWork\_ci\TrafficControlVR\Assets\TrafficDemo\Tests\PlayMode\`. This is the test copy, not your main project.
3. Run:
   ```
   "C:\Program Files\Unity\Hub\Editor\6000.3.30f1\Editor\Unity.exe" -batchmode -projectPath C:\Users\Asus\UnityWork\_ci\TrafficControlVR -runTests -testPlatform PlayMode -testFilter CapturePresentationSet -testResults capture.xml
   ```
4. The frames, captions and stills appear in `_ci\TrafficControlVR\Logs\TrafficDemo\presentation\`.
