# OpenWeightLoss

OpenWeightLoss is a local-first weight and calorie planner for the web and Android. The dashboard opens with sample data. Choose **Create plan** to begin. A sample entry only lasts for the current session.

## Run the web app

Use the .NET 11 SDK. In Rider, open `OpenWeightLoss.slnx`, select **OpenWeightLoss** in the run configuration menu and click **Run**. The API hosts the Blazor client and opens the dashboard in your browser.

For the command line, add the SDK directory to your PATH if needed.

```bash
dotnet restore OpenWeightLoss.slnx
dotnet run --project OpenWeightLoss.Api --launch-profile OpenWeightLoss
```

Open [OpenWeightLoss](http://127.0.0.1:5260). Use the same address each time. Local data belongs to that browser profile and origin. Clearing site data or uninstalling the APK removes the local plan.

To publish the server and client together, run `dotnet publish OpenWeightLoss.Api -c Release`. Run `dotnet OpenWeightLoss.Api.dll` from the published directory. Published builds cache the web client for offline use after the first successful load. Use HTTPS outside localhost.

## Android

The Android app includes the published Blazor client inside a platform WebView. Local planning works from first launch without a server. Use a current Android System WebView.

Build from Linux with JDK 17, Python 3, Android platform 36 and build tools 36.0.0. Set `JAVA_HOME` and `ANDROID_HOME` if needed.

```bash
./OpenWeightLoss.Android/build.sh
```

The output is `OpenWeightLoss.Android/bin/OpenWeightLoss.apk`. This is a debug-signed build for testing. The script uses `~/.android/debug.keystore` by default. Set `OPENWEIGHTLOSS_DEBUG_KEY` to reuse a specific debug key. Updates require the same signing key. Use your own release signing and a higher version code for distribution.

## Optional sync

Sign in or register to use the ASP.NET Core Identity service. For an empty account, choose whether to copy the local plan or start a separate one. An existing account opens its server plan. Signing out returns to the independent local copy. Account changes need a connection. Refresh the page or choose **Refresh synced data** to see changes from another device. Concurrent edits against an old version are rejected.

For Android, enter the HTTPS origin of your trusted deployment in the sign-in dialog. Host the API and web client on the same origin. The APK uses credentialed requests from `https://appassets.androidplatform.net`. Ensure the server sees HTTPS so it can issue the Android session cookie. The localhost preview is for development on this computer.

The server uses SQLite in the working directory by default. Set `ConnectionStrings__Postgres` to an Npgsql connection string to use PostgreSQL. Use an empty database dedicated to this app. The initial schema is created on startup. Switching providers does not transfer existing data. Preserve the database and ASP.NET Core data protection keys across restarts.

## Settings

Open the gear in the header to choose Tokyo Night (default), Nord, Solarized, Catppuccin, Gruvbox or Mint. The sun and moon switch changes between the light and dark versions of the selected palette. Appearance changes apply immediately and stay on this device.

Under **Weekly adjustments**, choose how the planner responds to differences between your weight trend and schedule. Select **Save strategy** to update the plan.

## Model and logging

- **1W**, **1M** and **3M** center the chart on today with 3, 14 and 45 days on either side. **All** fits the full plan. The shaded area shows the forecast. Dates before the plan starts stay blank.
- Drag or swipe horizontally to pan. Zoom with the mouse wheel, a pinch or the **+** and **−** buttons. **Today** recenters without changing the zoom. With the chart focused, use the arrow keys, **+**, **−** and **Home**.
- Enter meals or extra activity individually. Each entry can also include a weight. Daily totals sum calories and use the last weigh-in by time. Activity means calories burned beyond the usual activity level selected during setup.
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

Run the chart navigation tests with Node.js 24 using `node OpenWeightLoss.Tests/chart-navigation.test.mjs`.

Inter, Lucide icons and Chart.js are bundled locally. Their license files are in `OpenWeightLoss.Web/wwwroot/vendor`.
