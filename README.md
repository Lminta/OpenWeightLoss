<p align="center"><strong>This project is entirely AI-generated.</strong></p>

<h1 align="center">OpenWeightLoss</h1>

<p align="center">
  <img src="OpenWeightLoss.Web/wwwroot/icon-192.png" alt="OpenWeightLoss logo" width="112">
</p>

<p align="center">
  <strong>A local-first weight and calorie planner for the web and Android.</strong><br>
  Private on-device tracking, adaptive weekly schedules, offline PWA support, and encrypted Wi-Fi sync.
</p>

<p align="center">
  <a href="https://lminta.github.io/OpenWeightLoss/">Web app</a> &middot;
  <a href="https://github.com/Lminta/OpenWeightLoss/releases">Android APK</a> &middot;
  <a href="#screenshots">Screenshots</a> &middot;
  <a href="#run-locally">Run locally</a>
</p>

> [!WARNING]
> **AI-generated software & health disclaimer:** This project was generated with AI and provides general calorie and weight estimates for adults. It is **not** medical advice — review the built-in screening warnings and consult a doctor before following any dietary plan.

## Screenshots

<p align="center">
  <img src="docs/images/welcome.png" alt="OpenWeightLoss welcome page" width="760">
</p>

<p align="center">
  <img src="docs/images/dashboard-dark.png" alt="OpenWeightLoss dashboard in dark mode" width="760">
</p>

<table>
  <tr>
    <td align="center" width="72%">
      <img src="docs/images/dashboard-light.png" alt="OpenWeightLoss dashboard in light mode" width="100%">
      <br><sub>Light mode (Tokyo Night — 6 palettes available)</sub>
    </td>
    <td align="center" width="28%">
      <img src="docs/images/mobile.png" alt="OpenWeightLoss mobile view" width="100%">
      <br><sub>Mobile &amp; Android layout</sub>
    </td>
  </tr>
</table>

## What it does

On first launch, you can create your own weight-loss schedule, explore the dashboard with sample data, or sync/import an existing plan.

- **Daily calorie budget:** Estimates resting and daily maintenance energy from your profile (Mifflin–St Jeor) and adjusts today's recommended intake as you log meals and extra activity.
- **Adaptive weekly schedule:** Plots your weigh-ins, 7-day average, planned curve, and forecast — then proposes weekly pace or goal-date adjustments when your trend drifts.
- **Quick logging:** Separate **Log meal** and **Log activity** flows (both also accept a weigh-in). For timed workouts, the app subtracts the maintenance calories already included in your plan so extra burn isn't double-counted.
- **Private & offline-first:** No account, cloud database, or tracking. Plans stay in your browser's IndexedDB (or inside the Android app) and work offline once cached.
- **Encrypted local Wi-Fi sync & backups:** Pair a desktop browser and Android phone with a one-time QR code to sync directly over local Wi-Fi using P-256 ECDH + AES-GCM, or export/import plain JSON backups anytime.
- **Android Health Connect:** Optionally import weight, meals, and workouts and export logged weights and food calories on Android 14+.
- **Themeable UI:** 6 color palettes (*Tokyo Night*, *Nord*, *Solarized*, *Catppuccin*, *Gruvbox*, *Mint*) in both light and dark modes.

## Try it now

- **Web (PWA):** Open [lminta.github.io/OpenWeightLoss](https://lminta.github.io/OpenWeightLoss/) — install it to your home screen or desktop for offline use.
- **Android:** Download `OpenWeightLoss.apk` from [GitHub Releases](https://github.com/Lminta/OpenWeightLoss/releases).

> [!NOTE]
> Local data belongs to the browser profile and site origin. Clearing browser site data or uninstalling the APK removes your local plan, so use **Sync devices → Export backup** periodically to keep a safe copy.

## Solution layout

| Project | Purpose |
| --- | --- |
| **OpenWeightLoss.Core** | Portable .NET planning engine, calorie/activity math, weekly adjustments, and conflict-aware sync merge logic. |
| **OpenWeightLoss.Web** | Static Blazor WebAssembly PWA (UI, interactive Chart.js timeline, IndexedDB storage, Web Crypto pairing, service worker). |
| **OpenWeightLoss.Android** | Minimal Android WebView shell with local Wi-Fi sync listener, QR scanner, and Android 14+ Health Connect bridge. |
| **OpenWeightLoss.Api** | Optional local development host for serving the Blazor client during development. |
| **OpenWeightLoss.Tests** | Unit tests for the planner, sync merge, and Health Connect, plus JS and end-to-end device-sync tests. |

## Run locally

Requires the **.NET 11 SDK**:

```sh
git clone https://github.com/Lminta/OpenWeightLoss.git
cd OpenWeightLoss
dotnet restore OpenWeightLoss.slnx
dotnet run --project OpenWeightLoss.Api --launch-profile OpenWeightLoss
```

Open `http://127.0.0.1:5260`. In JetBrains Rider, open `OpenWeightLoss.slnx`, pick the **OpenWeightLoss** run configuration, and click **Run**.

To publish a standalone static build:

```sh
dotnet publish OpenWeightLoss.Web -c Release
```

Serve `OpenWeightLoss.Web/bin/Release/net11.0/publish/wwwroot` over HTTPS with the `application/wasm` MIME type.

## Build the Android APK

On Linux with JDK 17, Python 3, `curl`, `sha256sum`, Android platform `36`, and build-tools `36.0.0`:

```sh
./OpenWeightLoss.Android/build.sh
```

This outputs `OpenWeightLoss.Android/bin/OpenWeightLoss.apk` (debug-signed by default; set `OPENWEIGHTLOSS_KEYSTORE`, `OPENWEIGHTLOSS_STORE_PASS`, `OPENWEIGHTLOSS_KEY_ALIAS`, and `OPENWEIGHTLOSS_KEY_PASS` for release signing).

## Syncing devices & Health Connect

1. Connect your computer and Android phone to the same Wi-Fi/LAN network.
2. On the computer, open **Sync devices → Pair Android phone**.
3. On Android, open **Sync devices → Scan computer QR code**, verify the origin and 6-digit code on both screens, and approve.
4. On Android 14+, open **Settings → Health Connect** after creating a plan to choose which categories to import or export.

## Technical details

<details>
<summary>Calorie model, chart controls, and logging rules</summary>

- **Energy model:** Uses the Mifflin–St Jeor resting-energy equation, your selected activity multiplier, and ~7,700 kcal per kg. Planned weight follows a constant-percentage curve recalculated from your goal date.
- **Timed workouts:** Leave duration blank to enter extra kcal directly. With duration (1–1,440 min), the app subtracts `maintenance × minutes / 1,440` (floored at zero) using the weight entered or the latest weigh-in at that time.
- **Chart navigation:** Use **1W**, **1M**, **3M**, or **All**; drag/swipe to pan; scroll, pinch, or click **+** / **−** to zoom; click **Today** to recenter. Keyboard controls (`←`, `→`, `+`, `-`, `Home`) work when the chart is focused.
- **Screening limits:** The planner flags loss faster than 2% per week and withholds calorie targets at or below 1,200 kcal. These limits do not guarantee that a plan is medically safe.

</details>

<details>
<summary>Wi-Fi sync security, backups, and Health Connect behavior</summary>

- **Transport & encryption:** The QR carries an ephemeral public key. Pairing derives a shared key via Web Crypto P-256 ECDH + HKDF-SHA-256 and encrypts every exchange with AES-GCM and a single-use challenge over the phone's local HTTP listener (TCP port `42761`). Neither app needs internet to sync.
- **Connection options:** If `.local` mDNS does not resolve, enter the phone IP shown in the Android sync panel. If browser policies block direct local requests, use **Connect in local tab**.
- **Backups & recovery:** **Export backup** saves a plain-text JSON copy (without pairing keys). **Import backup** accepts files up to 4 MB with a preview before restoring. **Recover previous plan** keeps a single pre-merge/pre-restore safety snapshot.
- **Health Connect:** Syncs the last 30 days (not earlier than your plan start). Workouts require same-source energy intervals; overlapping sessions are deduplicated. Plans containing Health Connect imports pause computer sharing until you explicitly opt in under **Sync devices** on Android.

</details>

<details>
<summary>GitHub Pages deployment, releases, and running tests</summary>

- **GitHub Pages (`.github/workflows/pages.yml`):** Enable **Settings → Pages → Build and deployment → Source: GitHub Actions**. Pushing to `main` runs tests, adjusts `<base href>` automatically for GitHub Pages (or a custom domain), publishes the static PWA with `.nojekyll` and `404.html`, and deploys it.
- **GitHub Releases (`.github/workflows/release.yml`):** Pushing a `v*` tag (e.g. `v1.3`) builds and publishes `OpenWeightLoss.apk`, `OpenWeightLoss-web.zip`, and `SHA256SUMS.txt`. Optionally configure `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`, and `ANDROID_KEY_PASSWORD` secrets for release APK signing.
- **Tests:**
  ```sh
  dotnet test OpenWeightLoss.Tests -c Release
  node --test OpenWeightLoss.Tests/chart-navigation.test.mjs OpenWeightLoss.Tests/pairing.test.mjs
  ```
  For full end-to-end computer/Android sync verification after building the APK, run `node OpenWeightLoss.Tests/device-sync.cjs` (requires Playwright, `unzip`, JDK 17, and Chromium).

</details>

<details>
<summary>Upgrading from the legacy account service</summary>

Existing local plans migrate from `localStorage` automatically on first open at the same origin. To export an old account-based plan before retiring a legacy deployment, place `migration/export.html` in the old web root, sign in, open `/export.html`, download the backup JSON, and load it via **Sync devices → Import backup**.

</details>

## Third-party licenses

Inter, Lucide icons, `qrcode-generator`, and Chart.js are bundled locally under `OpenWeightLoss.Web/wwwroot/vendor`. Android library licenses are included in `OpenWeightLoss.Android/third-party.txt`.
