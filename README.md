# OpenWeightLoss

OpenWeightLoss is a local-first weight and calorie planner for the web and Android. The dashboard opens with sample data. Choose **Create plan** to begin. A sample entry only lasts for the current session.

## Run the web app

Use the .NET 11 SDK. In Rider, open `OpenWeightLoss.slnx`, select **OpenWeightLoss** in the run configuration menu and click **Run**. The optional development host serves the Blazor client. No application server, database or account is required for distribution.

For the command line, add the SDK directory to your PATH if needed.

```bash
dotnet restore OpenWeightLoss.slnx
dotnet run --project OpenWeightLoss.Api --launch-profile OpenWeightLoss
```

Open [OpenWeightLoss](http://127.0.0.1:5260). Use the same address each time. Local data belongs to that browser profile and origin. Clearing site data or uninstalling the APK removes the local plan.

For distribution, run `dotnet publish OpenWeightLoss.Web -c Release`. Serve the contents of `OpenWeightLoss.Web/bin/Release/net11.0/publish/wwwroot` from the root of a static HTTPS site with the `application/wasm` MIME type for WebAssembly. Once the service worker finishes caching the published client, you can reopen it without internet. Use a dedicated, trusted origin because its scripts and updates can read local data. The development build does not cache the client.

## Android

The Android app includes the published Blazor client inside a platform WebView. Local planning works from first launch without a server. Use a current Android System WebView.

Build from Linux with JDK 17, Python 3, curl, sha256sum, Android platform 36 and build tools 36.0.0. Set `JAVA_HOME` and `ANDROID_HOME` if needed. The first build downloads checksum-pinned Java dependencies from Maven Central into the ignored `bin/dependencies` directory.

```bash
./OpenWeightLoss.Android/build.sh
```

The output is `OpenWeightLoss.Android/bin/OpenWeightLoss.apk`. This is a debug-signed build for testing. The script uses `~/.android/debug.keystore` by default. Set `OPENWEIGHTLOSS_DEBUG_KEY` to reuse a specific debug key. Updates require the same signing key. Use your own release signing and a higher version code for distribution.

## Health Connect on Android 14+

Create a plan and open **Settings → Health Connect**. Select the data types you want and choose **Save and sync**. Approve the requested Android permissions. In Samsung Health or another provider, enable the corresponding Health Connect permissions. Samsung Health must write the data you want to import and read the types you want it to receive. See [Samsung’s integration guide](https://developer.samsung.com/health/health-connect-faq.html).

- Import weight, nutrition energy and workouts. No steps, routes or background health access are requested. The app reads the last 30 calendar days, starting no earlier than your plan. Automatic sync runs while the app is open after launch, foregrounding or a saved change. Reopen Health Connect and press **Save and sync** for a manual refresh.
- Workouts need same-source calorie intervals contained within the session. The planner uses total calories if available and subtracts estimated usual expenditure for that duration. For active calories, it subtracts only the non-resting portion of usual expenditure. Extra energy is floored at zero. Overlapping sessions are counted once. Daily totals and workouts without matching energy are skipped. Avoid manually logging the same workout or enabling multiple providers for the same meals.
- Imports are identified by source and record ID. Edit them in the source app. Removing an imported entry locally hides it from future imports for this plan. A successful refresh reconciles source changes and removals within the window. Revoking a category leaves previous imports intact.
- Optional exports send logged weights and food kcal in the same window, including desktop edits. They exclude imported entries, notes and workouts. Changes use stable client IDs and higher versions. Removing an exported entry in the logbook also removes the app’s corresponding Health Connect record on the next enabled sync.
- Imports are included in private JSON backups. For a plan with imports, Wi-Fi sync pauses until you allow sharing under **Sync devices** on Android. Update both devices before pairing. **Disconnect** disables health sync for this plan. Use **Manage Android permissions** to revoke access and Health Connect to remove previously exported data.

The native bridge uses Android’s platform APIs. Earlier Android versions retain offline planning and Wi-Fi sync. For Google Play distribution complete the [Health Connect permissions and privacy declarations](https://developer.android.com/health-and-fitness/health-connect/get-started).

## Sync a computer and Android phone

1. Open both apps on the same Wi-Fi network. The computer can use Ethernet on the same LAN. Both devices must be able to reach each other. Guest Wi-Fi may block this.
2. On the computer, open **Sync devices → Pair Android phone**. In the Android app, choose **Sync devices → Scan computer QR code**. Allow camera access. The QR expires in three minutes.
3. Check the site address on the phone and compare the six digits on both screens. Approve only your own computer with a matching code. Allow local network access in the browser if prompted.
4. If only one device has a plan, the other receives a copy. If both have plans, choose one or combine their histories under one goal on the computer. Check the preview before applying. Distinct entries with identical values count separately. Entries before the chosen start date are excluded. You can cancel and disconnect without replacing either copy.

The browser checks every four seconds while visible. The Android listener runs in the foreground on the phone's private Wi-Fi IPv4 address, TCP port 42761. Neither app needs internet to sync. Edits save immediately on each device. The computer merges entries by ID against the last shared version and asks about conflicting edits, deletions or schedule changes. Complete any open forms first. Use **Sync now** to retry.

**Connection options** lets you enter the phone address shown in the Android sync panel if the random `.local` hostname does not resolve. Clear an outdated address to go back to automatic discovery. If browser settings block direct requests, choose **Connect in local tab**, allow the popup and return to the main app. Keep that tab open while syncing. The phone page only relays pairing public data and encrypted packets. It should never request a password, a plan or a backup. Browser and network policies can also block this fallback.

Each browser profile pairs with one phone. **Forget device** removes the local pairing key without deleting either plan. Forget the old pairing on both devices before pairing again. Appearance preferences stay local.

### Privacy and backups

The static site supplies app files only. The QR carries a temporary public key. The apps use Web Crypto P-256 ECDH, HKDF-SHA-256 and AES-GCM with a fresh single-use challenge for each exchange. The local HTTP connection can expose connection metadata such as device addresses and packet sizes. Plan contents travel encrypted. Device data and recovery copies live in IndexedDB, protected by your device and browser profile. Use separate profiles on shared computers.

Under **Sync devices**, **Export backup** creates a private, unencrypted JSON file without pairing credentials. Keep a copy in a safe place before clearing site data, changing website addresses or uninstalling the APK. **Import backup** accepts JSON up to 4 MB. Check the preview before restoring. Restore disconnects the pair. **Recover previous plan** is a single local recovery slot saved before replacing or combining existing plans, resolving conflicts or restoring a backup.

### Upgrade from the old account service

Existing local plans migrate from localStorage on first launch at the same origin or after a signed APK upgrade. Old account plans were stored separately. **Before retiring the old deployment**, place `migration/export.html` in its published web root. Sign in to the old site, open `/export.html` in that profile and download the account plan. If the previous service worker displays the dashboard, force-reload the export URL. Keep the old database and server keys until exports have been verified.

Open the new app and use **Sync devices → Import backup**. Export any separate local plan before restoring. To combine both histories, load one on each device and pair them. The static client cannot reach a retired account service.

## Settings

Open the gear in the header to choose Tokyo Night (default), Nord, Solarized, Catppuccin, Gruvbox or Mint. The sun and moon switch changes between the light and dark versions of the selected palette. Appearance changes apply immediately and stay on this device.

Under **Weekly adjustments**, choose how the planner responds to differences between your weight trend and schedule. Select **Save strategy** to update the plan.

## Model and logging

- **1W**, **1M** and **3M** center the chart on today with 3, 14 and 45 days on either side. **All** fits the full plan. The shaded area shows the forecast. Dates before the plan starts stay blank.
- Drag or swipe horizontally to pan. Zoom with the mouse wheel, a pinch or the **+** and **−** buttons. **Today** recenters without changing the zoom. With the chart focused, use the arrow keys, **+**, **−** and **Home**.
- Choose **Log meal** or **Log activity**. Either form also accepts a weigh-in by itself. For an activity, leave duration blank to enter extra kcal directly. For total burn, enter minutes (1–1,440). The app subtracts estimated daily maintenance × minutes / 1,440, rounded to whole kcal, with a zero floor. It uses the weight entered or the most recent weight at the time of the activity, falling back to starting weight. Only the extra calories affect the theoretical curve. Daily totals sum calories and use the last weigh-in by time. Activity means calories burned beyond the usual activity level selected during setup.
- The planner uses the workbook's resting-energy equation, an activity multiplier and an approximate 7,700 kcal/kg. Weight follows a constant percentage curve recalculated from the goal date. Missing food data assumes the planned deficit only for the theoretical line. Partial days may distort that estimate.
- The graph separates measurements, rolling averages, weekly milestones and calorie-based estimates. Select a legend item to toggle a series. **My plan** shows the weekly results and revisions.
- The weekly review needs three distinct weigh-in dates in the last seven days. It compares each weight to the matching planned date, takes the median difference and ignores deviations below 0.25% of trend weight. Corrections can span the next seven days, the remaining schedule or a proposed change of finish date. Date changes require confirmation.
- Tracking can continue after acknowledging a rapid-loss or low-intake warning. Calorie suggestions are withheld for those plans. Dates requiring a deficit at least as large as estimated expenditure are rejected. These estimates cannot determine an individual's medical limits.

## Verification

```bash
dotnet test OpenWeightLoss.Tests
OPENWEIGHTLOSS_WORKBOOK="/path/to/workbook.xlsx" dotnet test OpenWeightLoss.Tests
```

The second command compares all 365 ideal daily values against the original workbook. The private workbook is neither shipped nor required at runtime.

Run the chart, addressing and encryption tests with Node.js 24 using `node --test OpenWeightLoss.Tests/*.test.mjs`.

After building the APK, run `node OpenWeightLoss.Tests/device-sync.cjs` from the repository root with Playwright available to Node, `unzip`, JDK 17 and Chromium. Override `CHROMIUM` if needed. Set `OWL_BROWSER=firefox` or `OWL_BROWSER=webkit` for the corresponding Playwright engine. The harness serves the published APK assets on loopback, emulates the Android WebView bridge, decodes the QR using ZXing and runs the Java listener. It uses two isolated profiles and synthetic plans on ports 42761 and 42762.

Run `OWL_HEALTH=1 node OpenWeightLoss.Tests/device-sync.cjs` to exercise the packaged UI with a simulated Android Health Connect bridge. On a real Android 14+ phone verify permission denial, partial grants, source edits and deletion, export units, and Samsung Health workout matching with test records.

Before release, test the signed APK on physical Android with Chrome, Edge, Firefox and Safari using the real HTTPS site. Check camera approval and denial, mDNS and manual IP after reconnecting, local permissions, foreground and background transitions, the temporary tab, offline Wi-Fi with internet disconnected, and backup restore through the Android document picker.

Inter, Lucide icons, qrcode-generator 2.0.4 and Chart.js are bundled locally. Their license files are in `OpenWeightLoss.Web/wwwroot/vendor`. Android library licenses are bundled from `OpenWeightLoss.Android/third-party.txt`.
