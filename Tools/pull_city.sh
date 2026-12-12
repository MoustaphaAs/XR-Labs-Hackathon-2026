#!/usr/bin/env bash
# Copy the generated city (with .meta GUIDs) from the test copy back into the main project.
S=${1:-/c/Users/Asus/UnityWork/_ci/TrafficControlVR}; D=/c/Users/Asus/UnityWork/TrafficControlVR
powershell.exe -NoProfile -Command "robocopy '$(cygpath -w $S/Assets/TrafficDemo/City)' '$(cygpath -w $D/Assets/TrafficDemo/City)' /MIR /NFL /NDL /NJH /NJS /NP | Out-Null; exit 0"
