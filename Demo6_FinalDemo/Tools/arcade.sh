#!/usr/bin/env bash
# ViR Arcade command-line workflow. Close the Unity Editor before running batch-mode commands.
#
#   Tools/arcade.sh compile     # import + compile only; fails on compiler errors
#   Tools/arcade.sh setup       # configure Quest/XR/passthrough, import TMP, create the Arcade scene
#                               #   (add --rebuild to regenerate the scene)
#   Tools/arcade.sh preview     # render stills to Builds/Previews/ (needs a GPU; no headset)
#   Tools/arcade.sh validate    # check the scene, shaders and Quest settings
#   Tools/arcade.sh build       # build Builds/Quest/ViRArcade.apk                    (add --dev)
#   Tools/arcade.sh install     # adb install the APK on a connected Quest and launch it
#   Tools/arcade.sh logcat      # stream Unity logs from the headset
set -euo pipefail

PROJECT="$(cd "$(dirname "$0")/.." && pwd)"
UNITY_VERSION="$(sed -n 's/^m_EditorVersion: //p' "$PROJECT/ProjectSettings/ProjectVersion.txt")"
UNITY_APP="/Applications/Unity/Hub/Editor/$UNITY_VERSION"
UNITY="${UNITY:-$UNITY_APP/Unity.app/Contents/MacOS/Unity}"
ADB="$(command -v adb || echo "$UNITY_APP/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb")"
LOGS="$PROJECT/Logs/cli"
APP_ID="com.reaganpastor.virarcade"
APK="$PROJECT/Builds/Quest/ViRArcade.apk"
mkdir -p "$LOGS"

if [[ -f "$PROJECT/Temp/UnityLockfile" ]] && pgrep -f "Unity.app/Contents/MacOS/Unity.*-projectPath $PROJECT" >/dev/null 2>&1; then
  echo "The project appears to be open in the Unity Editor. Close it first." >&2
  exit 2
fi

run_unity() { # name, extra args...
  local name="$1"; shift
  local log="$LOGS/$name.log"
  local graphics=(-nographics)
  [[ "$name" == preview ]] && graphics=()
  echo "→ Unity $name (log: $log)"
  set +e
  "$UNITY" -batchmode "${graphics[@]+"${graphics[@]}"}" -projectPath "$PROJECT" -buildTarget Android -logFile "$log" "$@"
  local code=$?
  set -e
  grep -E "error CS[0-9]+|Shader error|\[VIR-CLI\]" "$log" | sed 's/^/   /' || true
  if [[ $code -ne 0 ]]; then echo "✗ $name failed (exit $code)"; exit $code; fi
  if grep -qE "error CS[0-9]+" "$log"; then echo "✗ $name: compiler errors"; exit 1; fi
  echo "✓ $name succeeded"
}

case "${1:-}" in
  compile)  run_unity compile -quit ;;
  setup)    run_unity import-tmp -executeMethod ViR.Editor.ProjectSetup.ImportTMPEssentials
            extra=(); [[ "${2:-}" == "--rebuild" ]] && extra=(-rebuild)
            run_unity setup -quit -executeMethod ViR.Editor.ProjectSetup.Run "${extra[@]+"${extra[@]}"}" ;;
  preview)  run_unity preview -quit -executeMethod ViR.Editor.ScenePreview.Capture
            ls "$PROJECT/Builds/Previews" ;;
  validate) run_unity validate -quit -executeMethod ViR.Editor.ProjectValidator.Run ;;
  build)    extra=(); [[ "${2:-}" == "--dev" ]] && extra=(-development)
            run_unity build -quit -executeMethod ViR.Editor.BuildQuest.Build "${extra[@]+"${extra[@]}"}"
            ls -lh "$APK" ;;
  install)  "$ADB" install -r "$APK"
            "$ADB" shell monkey -p "$APP_ID" -c android.intent.category.LAUNCHER 1 ;;
  logcat)   "$ADB" logcat -s Unity ;;
  *) sed -n '2,12p' "$0"; exit 1 ;;
esac
