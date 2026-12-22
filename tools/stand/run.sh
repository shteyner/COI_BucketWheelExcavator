#!/bin/bash
# Plays a save without the game: run.sh <file.save> [ticks]
# SCRIPT="<tick> <command> [arguments];..."  what to do on the way, the commands are in play.cs
# EVERY=<ticks>  how often the state is printed; NOBUILD=1  skips the compiler
# COI_ROOT  folder of the game, if it is not the usual one of Steam
# Needs the mod in dist/ (tools/build.ps1), Visual Studio Build Tools and a Unity editor for its Mono.
HERE="$(cd "$(dirname "$0")" && pwd -W)"
DIST="$HERE/../../dist/BucketWheelExcavator"
OUT="$HERE/../../bin/stand"
GAME="${COI_ROOT:-C:/Program Files (x86)/Steam/steamapps/common/Captain of Industry}"
M="$GAME/Captain of Industry_Data/Managed"
CSC=$(ls "C:/Program Files (x86)/Microsoft Visual Studio"/*/*/MSBuild/Current/Bin/Roslyn/csc.exe | tail -1)
MONO=$(ls "C:/Program Files/Unity/Hub/Editor"/*/Editor/Data/MonoBleedingEdge/bin/mono.exe | tail -1)
[ -f "$1" ] || { echo "usage: run.sh <file.save> [ticks]"; exit 1; }
SAVE="$(cd "$(dirname "$1")" && pwd -W)/$(basename "$1")"
mkdir -p "$OUT" && cp "$HERE/stubs.txt" "$OUT/"
if [ -z "$NOBUILD" ]; then
    "$CSC" -nologo -langversion:latest -optimize+ -unsafe "-out:$(cd "$OUT" && pwd -W)/sim.exe" -preferreduilang:en-US "-r:$M/Mafi.dll" "-r:$M/Mafi.Core.dll" \
        "-r:$M/Mafi.Base.dll" "-r:$M/netstandard.dll" "-r:$M/UnityEngine.CoreModule.dll" -r:System.Runtime.Remoting.dll \
        "-r:$DIST/0Harmony.dll" "-r:$DIST/BucketWheelExcavator.dll" "$HERE/sim.cs" "$HERE/play.cs" "$HERE/tube.cs" | grep -a error && exit 1
fi
cd "$OUT" && "$MONO" sim.exe "$SAVE" "$M" "$DIST" "$GAME/DLCs/Mafi.TrainsDlc" "${2:-600}" 2>&1 | grep -a -v "internal call"
