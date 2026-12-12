# Scene wiring guide

Everything in the game scenes is generated. Do not hand-edit `RoadPoliceCity*.unity`: change the builder and rebuild.

## Rebuild order (menu **XR Labs**)

1. **Traffic Demo > City > Build City Environment (Full + Light)**: needs `Assets/TrafficDemo/City/City_1_Map_FBX.fbx` and the 163 extracted textures in `City/Textures/`. Writes `City/Materials/`, `City/Generated/CityMeshes_*.asset`, `City/CityJunction_Full.prefab`, `City/CityJunction_Light.prefab`, and a report in `Logs/TrafficDemo/city_build.txt`.
2. **Road Police > Build Game Scenes**: writes `Scenes/RoadPoliceCity.unity` (full city) and `Scenes/RoadPoliceCity_Light.unity` (Focus 3), the grey materials in `Materials/Mono/`, and `Config/RoadPoliceGame.asset` (created once, then kept). It puts both scenes first in Build Settings. `Scenes/TrafficDemo.unity`, the original rehearsal scene, stays untouched.

Batch equivalents: `TrafficDemo.EditorTools.CityEnvironmentBuilder.BuildBothBatch`, `TrafficDemo.EditorTools.RoadPoliceSceneBuilder.BuildBothBatch`.

## Large assets kept out of Git (see `.gitignore`)

| Asset | Where it comes from |
|---|---|
| `City/City_1_Map_FBX.fbx` (138 MB) | `FilesGameJam.zip` > `FilesGameJam/City_1_Map_FBX.fbx` |
| `City/Textures/` (163 images) | `python -I Tools/fbx_extract_media.py City_1_Map_FBX.fbx <out>` |
| `City/Generated/` | step 1 above |
| `Models/Officer/Male_13.fbx` | `FilesGameJam.zip` > `Male_13_Character_FBX.Fbx` |
| `Models/Officer/StartPlank.fbx` | `Start Plank decapitated.fbx` (team download) |

Without the officer FBX files the scene still builds; the avatars are skipped with a warning.

## What is in the scene

| Object | Components | Wiring |
|---|---|---|
| `Sun` | Light (directional) | soft shadows (full) / hard shadows (light); colour and intensity driven by `Weather` |
| `City` / `City (light)` | city prefab instance | junction centre at the origin, roads along X and Z |
| `Horizon ground` | plane | under the fog edge |
| `XR Rig / Head Camera` | Camera, AudioListener | culls layer 9 (spectator body); driven by `LiveXRInputSource` on `XR Rig` |
| `Spectator Camera` | Camera, `SpectatorView` | culls layer 8 (first-person body), except in the officer's-eyes view |
| `TrafficDemo` | `TrafficDemoRunner` | `sim` = `SimConfig.City()`, game presentation on, `fullColour` on, `paintTemplate` = `Materials/Mono/PaintGlow.mat` (Standard, emission variant), car models Golf/Van/LandCruiser, `liveSource` = `LiveXRInputSource`; creates the `Impact pool` (`ImpactBlocks`) |
| `Officer (spectator view)` | Male_13 + `OfficerAvatar` (CCBase), layer 9 | uniform colours baked into `Materials/Officer/*.png` |
| `Officer (first person)` | Male_13 + `OfficerAvatar` (CCBase, firstPerson), layer 8 | head drawn as shadow only; same colours |
| `Tutorial ghost` | Male_13 + `OfficerAvatar`, `MonoGhost` material | active only in the tutorial |
| `Game Director` | `GameDirector` | references runner, config, three avatars, menu, HUD, two hand-ray cursors |
| `World Menu`, `World HUD` | `WorldPanel` | content is built at runtime by the director |
| `Hand Ray L/R` | `RayCursor` | line + dot, headset only |
| `Weather` | `RoadIncidents.RoadFx` | `sun`, `weatherAnchor` = head camera, `viewCamera` = head camera, `densityFloor` = 1.73 / far plane, `particleScale` 1 (full) / 0.45 (light) |
| `Cloud cover` | `SkyClouds` | `weather` = Weather, `material` = Line (Sprites/Default) |
| `Incident Training` | `RoadIncidents.IncidentSession` | unit scale at the origin, `environmentFx` = Weather, `vehicleMaterial` = PaintGlow, `viewer` = head camera, `tickInUpdate` off, `showWorldBoard` off; referenced by the director |

Layers: 8 `OfficerFirstPerson`, 9 `OfficerThirdPerson` (in `ProjectSettings/TagManager.asset`).

## Tuning

Edit `Assets/TrafficDemo/Config/RoadPoliceGame.asset` in the Inspector: `rules` (timer, gridlock seconds, points, the three difficulty presets, endless ramp), `city` (geometry, speeds, reaction delay), `gestures` (recognition thresholds). Rebuild the scenes after changing it, because the runner keeps a serialized copy of `city`.
