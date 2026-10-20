#!/usr/bin/env bash
# unity-webgl-playtest: batch WebGL build of a SEPARATE copy of the project (own Library, never the shared Editor).
#   Tools/build_webgl.sh rsync    <copy-dir>  <output-dir> [<log>] [<timeout-s>]   uncommitted work included (copies Assets Packages ProjectSettings Library)
#   Tools/build_webgl.sh worktree <worktree>  <output-dir> [<log>] [<timeout-s>]   committed work only; make it first: git worktree add <scratch>/<game>-webgl HEAD
# Exit: 0 built, 2 build failed, 3 bad args, 124 timeout. The game repo is untouched; delete <dir> when done, keep only <output-dir>.
# Save as Tools/build_webgl.sh in the game repo (rsync mode finds the game as the parent of this script's folder) and edit the 3 lines below.
set -u
METHOD=__GAME_NAMESPACE__.EditorTools.WebGLBuild.Build            # <-- EDIT: namespace used in WebGLBuild.cs
SDK_DIRS="Plugins ExternalDependencyManager FacebookSDK GoogleMobileAds UnityFigImporter GeneratedLocalRepo"   # <-- EDIT: git-IGNORED folders under Assets/ (worktree mode only)
UNITY=${UNITY:-/Applications/Unity/Hub/Editor/6000.0.84f1/Unity.app/Contents/MacOS/Unity}   # <-- EDIT: the project's editor version
MODE=${1:?mode: rsync|worktree}; DIR=${2:?copy/worktree dir}; OUT=${3:?output dir}; LOG=${4:-$OUT/../webgl-build.log}; SECS=${5:-3600}
mkdir -p "$OUT"
case "$MODE" in
  rsync)
    SRC=$(cd "$(dirname "$0")/.." && pwd); mkdir -p "$DIR"
    # Library is copied (minus Bee) so the copy skips a full reimport; Firebase has no WebGL support
    for d in Assets Packages ProjectSettings Library; do
      rsync -a --delete --exclude 'Library/Bee' --exclude 'Assets/Firebase' --exclude 'Assets/Firebase.meta' "$SRC/$d" "$DIR/" || exit 3
    done
    rm -f "$DIR/Library/ArtifactDB-lock" "$DIR/Temp/UnityLockfile" ;;
  worktree)
    # a fresh worktree lacks the git-IGNORED SDK folders: copy them from the main repo; Firebase stays out
    MAIN=$(cd "$(git -C "$DIR" rev-parse --git-common-dir)/.." && pwd) || exit 3
    if [ "$MAIN" != "$(cd "$DIR" && pwd)" ]; then
      for d in $SDK_DIRS; do
        [ -e "$MAIN/Assets/$d" ] && [ ! -e "$DIR/Assets/$d" ] && cp -R "$MAIN/Assets/$d" "$MAIN/Assets/$d.meta" "$DIR/Assets/"
      done
      rm -rf "$DIR/Assets/Firebase" "$DIR/Assets/Firebase.meta"
    fi ;;
  *) echo "mode must be rsync or worktree"; exit 3 ;;
esac
# macOS has no `timeout`: perl alarm kills the child with SIGALRM (142)
perl -e 'alarm shift; exec @ARGV' "$SECS" "$UNITY" -batchmode -nographics -quit -projectPath "$DIR" -buildTarget WebGL \
  -executeMethod "$METHOD" -webglOut "$OUT" -logFile "$LOG"
rc=$?; [ $rc = 142 ] && rc=124
grep -E "WEBGL BUILD:|error CS" "$LOG" | sort -u | head -20
echo "exit: $rc"; exit $rc
