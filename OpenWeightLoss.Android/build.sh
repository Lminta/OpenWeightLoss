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
deps="$out/dependencies"
mkdir -p "$deps"
dependency() {
    local file="$deps/${1##*/}"
    if [[ ! -f "$file" ]]; then
        curl -fsSL "https://repo.maven.apache.org/maven2/$1" -o "$work/download.jar"
        mv "$work/download.jar" "$file"
    fi
    echo "$2  $file" | sha256sum --check
}
dependency com/google/zxing/core/3.5.4/core-3.5.4.jar 71de5d89341b5fcf5dd89da7f44e84d825d0e084cdf3ec77c9abe26b0f0ceb13
dependency org/jmdns/jmdns/3.6.2/jmdns-3.6.2.jar 322944f7ce44f4f932a6e46e3c7ffd0f86883bcf035fac4bcc4f9474eca8315f
dependency org/slf4j/slf4j-api/2.0.7/slf4j-api-2.0.7.jar 5d6298b93a1905c32cda6478808ac14c2d4a47e91535e53c41f7feeb85d946f4
dotnet publish OpenWeightLoss.Web -c Release -o "$work/web" -m:1 --disable-build-servers "$@"
assets="$work/web/wwwroot"
cp "$assets/icon-192.png" "$work/res/drawable-nodpi/openweightloss.png"
"$tools/aapt2" compile --dir "$work/res" -o "$work/res.zip"
"$tools/aapt2" link -I "$android" --manifest OpenWeightLoss.Android/AndroidManifest.xml -o "$work/app.apk" "$work/res.zip"
cp OpenWeightLoss.Android/bridge.html "$assets/"
cp OpenWeightLoss.Android/third-party.txt "$assets/"
javac -classpath "$deps/*" -source 8 -target 8 -bootclasspath "$tools/core-lambda-stubs.jar:$android" -d "$work/classes" OpenWeightLoss.Android/*.java
"$tools/d8" --min-api 26 --lib "$android" --output "$work/dex" "$work/classes/org/openweightloss/app/"*.class "$deps/"*.jar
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
if [[ -n "${OPENWEIGHTLOSS_KEYSTORE:-}" ]]; then
    : "${OPENWEIGHTLOSS_STORE_PASS:?Set OPENWEIGHTLOSS_STORE_PASS when OPENWEIGHTLOSS_KEYSTORE is set}"
    export OPENWEIGHTLOSS_KEY_PASS="${OPENWEIGHTLOSS_KEY_PASS:-$OPENWEIGHTLOSS_STORE_PASS}"
    sign_args=(--ks "$OPENWEIGHTLOSS_KEYSTORE" --ks-pass env:OPENWEIGHTLOSS_STORE_PASS --key-pass env:OPENWEIGHTLOSS_KEY_PASS)
    if [[ -n "${OPENWEIGHTLOSS_KEY_ALIAS:-}" ]]; then sign_args+=(--ks-key-alias "$OPENWEIGHTLOSS_KEY_ALIAS"); fi
    "$tools/apksigner" sign "${sign_args[@]}" --out "$out/OpenWeightLoss.apk" "$work/aligned.apk"
    "$tools/apksigner" verify --verbose "$out/OpenWeightLoss.apk"
    echo "Release-signed APK: $out/OpenWeightLoss.apk"
else
    key="${OPENWEIGHTLOSS_DEBUG_KEY:-$HOME/.android/debug.keystore}"
    if [[ ! -f "$key" ]]; then
        mkdir -p "$(dirname "$key")"
        keytool -genkeypair -keystore "$key" -storepass android -keypass android -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 -dname 'CN=Android Debug,O=Android,C=US'
    fi
    "$tools/apksigner" sign --ks "$key" --ks-pass pass:android --key-pass pass:android --out "$out/OpenWeightLoss.apk" "$work/aligned.apk"
    "$tools/apksigner" verify --verbose "$out/OpenWeightLoss.apk"
    echo "Debug-signed APK: $out/OpenWeightLoss.apk"
fi
