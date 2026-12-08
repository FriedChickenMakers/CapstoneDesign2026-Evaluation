#!/usr/bin/env bash
set -euo pipefail
project_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
editor="${UNITY_BIN:-unity-editor}"
cd "$project_dir"
exec "$editor" -batchmode -nographics -quit -buildTarget Android \
    -projectPath "$project_dir" -executeMethod CapstoneDesign.EditorTools.PublicAndroidBuild.Build -logFile -
