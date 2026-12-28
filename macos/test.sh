#!/bin/bash
set -euo pipefail
"$RUNNER_TEMP/FewerKeys.app/Contents/MacOS/FewerKeys" --ui-test
say -o "$RUNNER_TEMP/fixture.aiff" "I would like an apple and a glass of water."
"$RUNNER_TEMP/FewerKeys.app/Contents/MacOS/FewerKeys" --synthetic "$RUNNER_TEMP/fixture.aiff"
