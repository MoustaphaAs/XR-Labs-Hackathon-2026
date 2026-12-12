#!/usr/bin/env bash
# Mirror the source of truth (UnityWork) into the isolated test copy, keeping the copy's Library and city import.
S=/c/Users/Asus/UnityWork/TrafficControlVR; D=${1:-/c/Users/Asus/UnityWork/_ci/TrafficControlVR}
mkdir -p "$D/Assets/TrafficDemo"
# Keep GUIDs stable: a .meta the test copy generated for a new main-project file is adopted by the main project first
# (otherwise the mirror would delete it and Unity would mint a new GUID, breaking scene references).
mkdir -p "$D/Assets/RoadIncidentKit"
( cd "$D/Assets" && find TrafficDemo RoadIncidentKit -name '*.meta' -not -path 'TrafficDemo/City*' ) | while read -r m; do
  a="${m%.meta}"; [ -e "$S/Assets/$a" ] && [ ! -e "$S/Assets/$m" ] && cp "$D/Assets/$m" "$S/Assets/$m" && echo "adopted meta: $m"
done
powershell.exe -NoProfile -Command "robocopy '$(cygpath -w $S/Assets/TrafficDemo)' '$(cygpath -w $D/Assets/TrafficDemo)' /MIR /XD City /NFL /NDL /NJH /NJS /NP | Out-Null; robocopy '$(cygpath -w $S/Assets/RoadIncidentKit)' '$(cygpath -w $D/Assets/RoadIncidentKit)' /MIR /NFL /NDL /NJH /NJS /NP | Out-Null; robocopy '$(cygpath -w $S/ProjectSettings)' '$(cygpath -w $D/ProjectSettings)' /MIR /NFL /NDL /NJH /NJS /NP | Out-Null; robocopy '$(cygpath -w $S/Packages)' '$(cygpath -w $D/Packages)' /MIR /NFL /NDL /NJH /NJS /NP | Out-Null; exit 0"
# The City folder (FBX, extracted textures, generated meshes/materials/prefabs) is built in the test copy and pulled back with pull_city.sh.
