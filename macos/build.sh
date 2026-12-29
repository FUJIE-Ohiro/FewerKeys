#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
[[ "$(uname -m)" == arm64 && "$(uname)" == Darwin ]]
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
fetch() {
  curl --proto '=https' --proto-redir '=https' -fLsS --retry 3 "$1" -o "$tmp/lib.tgz"
  echo "$2  $tmp/lib.tgz" | shasum -a 256 -c -
  tar xzf "$tmp/lib.tgz" -C "$tmp"
}
fetch https://github.com/handy-computer/transcribe.cpp/releases/download/v0.6.0/transcribe-native-0.6.0-macos-arm64-metal.tar.gz fd0449374270bf29e38669dbb503d9ab646b0ee6f04a6fff208f2e76c41bde2a
fetch https://github.com/ggml-org/llama.cpp/releases/download/b13368/llama-b13368-bin-macos-arm64.tar.gz 615d610946ca893197d29d6fe4fced29db4a65aafc06c6883617902cdf8b066c
app="$tmp/FewerKeys.app"
c="$app/Contents"
res="$c/Resources"
lib="$c/Frameworks"
asr="$tmp/transcribe-native-macos-arm64-metal"
llm="$tmp/llama-b13368"
mkdir -p "$c/MacOS" "$res" "$lib" "$lib/Editor"
cp "$asr"/*.dylib "$lib/"
cp -R "$asr/licenses" "$res/transcribe-licenses"
cp "$llm/LICENSE" "$res/llama-license.txt"
cp "$llm/llama-server" "$llm/libllama-server-impl.dylib" "$lib/Editor/"
for name in ggml ggml-base ggml-blas ggml-cpu ggml-metal ggml-rpc llama llama-common mtmd; do
  cp -L "$llm/lib$name.1.dylib" "$lib/Editor/"
done
cp LICENSE THIRD_PARTY.md assets/basic.txt "$res/"
cp macos/Info.plist "$c/"
plutil -lint "$c/Info.plist"
# Derive application icons from the same logo used on Windows.
icons="$tmp/AppIcon.iconset"
mkdir "$icons"
sips -s format png assets/FewerKeys.ico --out "$tmp/icon.png" >/dev/null
for n in 16 32 128 256 512; do
  sips -z $n $n "$tmp/icon.png" --out "$icons/icon_${n}x$n.png" >/dev/null
  sips -z $((n*2)) $((n*2)) "$tmp/icon.png" --out "$icons/icon_${n}x$n@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$res/AppIcon.icns"
swiftc -swift-version 5 -target arm64-apple-macos14.0 -O -parse-as-library -import-objc-header macos/Bridge.h \
  macos/*.swift -L "$lib" -ltranscribe -Xlinker -rpath -Xlinker @executable_path/../Frameworks -o "$c/MacOS/FewerKeys"
for bin in "$lib"/*.dylib "$lib/Editor/"* "$c/MacOS/FewerKeys"; do
  lipo -verify_arch arm64 "$bin"
  codesign -fs - "$bin"
done
codesign -fs - "$app"
codesign --verify --deep --strict "$app"
"$lib/Editor/llama-server" --version
"$c/MacOS/FewerKeys" --self-test
mkdir -p dist/mac
ditto -c -k --keepParent "$app" dist/mac/FewerKeys-Mac-Preview-1-arm64.zip
(cd dist/mac && shasum -a 256 *.zip > SHA256SUMS.txt)
ditto -x -k dist/mac/FewerKeys-Mac-Preview-1-arm64.zip "$tmp/unpacked"
codesign --verify --deep --strict "$tmp/unpacked/FewerKeys.app"
"$tmp/unpacked/FewerKeys.app/Contents/MacOS/FewerKeys" --self-test
if [[ -n "${GITHUB_OUTPUT:-}" ]]; then
  ditto "$tmp/unpacked/FewerKeys.app" "$RUNNER_TEMP/FewerKeys.app"
fi
