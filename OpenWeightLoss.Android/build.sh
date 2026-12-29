#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
sdk="${ANDROID_HOME:-$HOME/Android/Sdk}"
tools="$sdk/build-tools/36.0.0"
android="$sdk/platforms/android-36/android.jar"
if [[ -n "${JAVA_HOME:-}" ]]; then export PATH="$JAVA_HOME/bin:$PATH"; fi
out="$PWD/OpenWeightLoss.Android/bin"
work="$(mktemp -d)"
mkdir -p "$out" "$work/res/drawable-nodpi" "$work/classes" "$work/dex"
trap 'python3 -c "import shutil,sys; shutil.rmtree(sys.argv[1])" "$work"' EXIT
dotnet publish OpenWeightLoss.Web -c Release -o "$work/web" -m:1 --disable-build-servers "$@"
assets="$work/web/wwwroot"
cp "$assets/icon-192.png" "$work/res/drawable-nodpi/openweightloss.png"
"$tools/aapt2" compile --dir "$work/res" -o "$work/res.zip"
"$tools/aapt2" link -I "$android" --manifest OpenWeightLoss.Android/AndroidManifest.xml -o "$work/app.apk" "$work/res.zip"
javac -source 8 -target 8 -bootclasspath "$tools/core-lambda-stubs.jar:$android" -d "$work/classes" OpenWeightLoss.Android/MainActivity.java
"$tools/d8" --min-api 26 --lib "$android" --output "$work/dex" "$work/classes/org/openweightloss/app/"*.class
# aapt ignores names beginning with an underscore, including Blazor's _framework folder.
python3 - "$work" <<'PY'
from pathlib import Path
import sys, zipfile
work=Path(sys.argv[1])
assets=work/'web/wwwroot'
with zipfile.ZipFile(work/'app.apk','a',zipfile.ZIP_DEFLATED) as apk:
    apk.write(work/'dex/classes.dex','classes.dex')
    for f in sorted(assets.rglob('*')):
        if f.is_file() and f.suffix not in {'.gz','.br','.map','.pdb'}:
            apk.write(f,'assets/'+f.relative_to(assets).as_posix())
PY
"$tools/zipalign" -f 4 "$work/app.apk" "$work/aligned.apk"
key="${OPENWEIGHTLOSS_DEBUG_KEY:-$HOME/.android/debug.keystore}"
if [[ ! -f "$key" ]]; then
    mkdir -p "$(dirname "$key")"
    keytool -genkeypair -keystore "$key" -storepass android -keypass android -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 -dname 'CN=Android Debug,O=Android,C=US'
fi
"$tools/apksigner" sign --ks "$key" --ks-pass pass:android --key-pass pass:android --out "$out/OpenWeightLoss.apk" "$work/aligned.apk"
"$tools/apksigner" verify --verbose "$out/OpenWeightLoss.apk"
echo "Debug-signed APK: $out/OpenWeightLoss.apk"
