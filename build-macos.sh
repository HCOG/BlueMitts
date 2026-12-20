#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"

case "$(uname -s)-$(uname -m)" in
    Darwin-arm64) rid=osx-arm64 ;;
    Darwin-x86_64) rid=osx-x64 ;;
    *) echo "请在 Apple 芯片或 Intel Mac 上运行本脚本。" >&2; exit 1 ;;
esac
if ! command -v dotnet >/dev/null || ! dotnet --list-sdks | grep -q '^10\.'; then
    echo "请先安装 .NET 10 SDK https://dotnet.microsoft.com/download/dotnet/10.0" >&2
    exit 1
fi

out="$PWD/build/macos"
mkdir -p "$out"
stage="$(mktemp -d "$out/.stage.XXXXXXXX")"
app="$stage/BlueMitts.app"
bin="$app/Contents/MacOS"
mkdir -p "$bin" "$app/Contents/Resources"
cp desktop/Info.plist "$app/Contents/Info.plist"
cp desktop/BlueMitts.icns "$app/Contents/Resources/"
plutil -lint "$app/Contents/Info.plist"
# Keep managed assemblies inside the apphost. Contents/MacOS should contain
# only native binaries, not loose .NET DLLs that codesign treats as nested code.
dotnet publish desktop/BlueMitts.Desktop.csproj -c Release -r "$rid" \
    --self-contained true -p:PublishSingleFile=true -p:DebugType=None -o "$bin"
chmod +x "$bin/BlueMitts.Desktop"

# Ad-hoc signing for this machine. No identity, keychain import or notarization.
for lib in "$bin"/*.dylib; do
    if ! codesign --verify --strict "$lib" 2>/dev/null; then
        codesign --force --timestamp=none --sign - "$lib"
    fi
done
codesign --force --timestamp=none --sign - "$app"
codesign --verify --deep --strict "$app"

# Only replace the previous build after the new bundle passes verification.
if [[ -e "$out/BlueMitts.app" ]]; then
    mv "$out/BlueMitts.app" "$stage/previous.app"
    echo "上一次构建保留在 $stage/previous.app"
fi
mv "$app" "$out/BlueMitts.app"
if [[ ! -e "$stage/previous.app" ]]; then rmdir "$stage"; fi
printf '已构建 %s。启动请运行 open build/macos/BlueMitts.app\n' "$rid"
