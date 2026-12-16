# Dad-Planner 2 (DP2)

<img width="2140" height="1259" alt="DP2-2026-09-18_08-53" src="https://github.com/user-attachments/assets/0e192d23-002b-492a-afad-bfd3e96fd4fc" />

Dad-Planner 2 is an offline-first desktop app for logging sexual activity, personal reproductive-health observations, and clinical test results. It is built for people who want detailed local records for topics that ordinary calendar apps do not cover well, such as semen-analysis appointments (including OHSU protocols), prostate-health routines, supplement tracking, and personal activity patterns.

The project is personal: its creator hopes to become a dad, though that is still uncertain at the time of writing. DP2 was built for others who want to take control of their own records. It supports recurring health cycles and captures thermal stress, personalized biometrics, diurnal and supplement-saturation patterns, clinical variables, and local statistical analysis. Sensitive records stay on your machine. Wishing you the best of luck—and more than a few “swimmers” jokes.

DP2 is the second-generation version of the project. It replaces the original web wrapper with a compiled C# desktop app built on Avalonia.

## Contents

- [Project values and privacy](#project-values-and-privacy)
- [What the app tracks](#what-the-app-tracks)
- [Technology and dependencies](#technology-and-dependencies)
- [Repository layout](#repository-layout)
- [Install and run](#install-and-run)
- [Updates and releases](#updates-and-releases)
- [Data and backups](#data-and-backups)
- [Development and testing](#development-and-testing)
- [Build and publish](#build-and-publish)
- [Interpretation and safety](#interpretation-and-safety)

## Project values and privacy

DP2 is open source. If you find a bug, open an issue; if you want to contribute, fork the repository and open a pull request. The project commits to:

- No ads or sponsored content.
- No paywalls, subscriptions, or freemium features.
- No telemetry, background tracking, or data harvesting.
- No forced logins or cloud dependencies.
- No support for proprietary, closed-source forks.

The project aims to keep the main repository free of unnecessary software clutter. If you see a feature that would genuinely improve men's health or fertility tracking, write the code and open a pull request.

## What the app tracks

### Events, biometrics, and clinical data

- **Biometric capacity calibration:** Enter sonographic length, width, and height measurements. DP2 applies the Lambert formula (`L × W × H × 0.71`) to estimate bilateral volume, then uses that value to scale its senescence-decay curve and maximum-gap thresholds instead of relying on a generic 30 mL reference.
- **Telemetry HUD:** Shows time since the most recent event, rolling average and maximum event gaps, and a four-phase model: Recharging, Optimal Viability, Extended Reserve, and Viability Fading.
- **Configurable boundaries:** Set a minimum “Floor” (the minimum refractory interval intended to avoid volume depletion) and a maximum “Ceiling” for hours between routine maintenance.
- **Senescence alert:** This hardware-level behavioral alert uses a full-screen, flashing overlay. By default, a gap longer than 144 hours triggers it and blocks interaction until dismissed.
- **Four event modes:** Maintenance (solo, blue), Playtime (recreational, purple), Baby-Making (conception, green), and Clinical-Lab (medical baseline, slate) each have dedicated logging behavior.
- **Clinical measurements:** Record clinical volume (mL), concentration (M/mL), total motility (%), progressive motility (%), morphology (%), and pH.
- **Lab-report PDF vault:** Attach original lab PDFs to records. Files are stored as SQLite BLOBs and can be opened through the operating system's document viewer.
- **Pre-log context:** Track subjective volume, release count, volume confidence, a four-level Thermal Stress Index, and notes about context or symptoms.
- **Supplements:** Track Zinc, Maca, Vitamin D3, Vitamin C, and Tadalafil.
- **Readiness and activity (v1.0.5):** Keep optional 1–5 self-reported readiness scores alongside event history. Scores 4–5 mean “ready,” 1–2 mean “not ready,” and 3 means “unsure.” The dashboard and 90-day report distinguish recent self-reports or data-derived rebound estimates from behavioral event cadence. Cadence uses the median and median absolute deviation (MAD); the app also displays release frequency and estimated reserve. Check-ins are stored locally, editable, and included in data exports.

### Analytics and dashboards

- **Chartless diurnal analysis:** A silent background analyzer looks at the time-of-day distribution of historical high-yield and clinical sessions to estimate a circadian peak. The result appears as a small hint during log entry rather than another chart.
- **Supplement decay overlay:** Graphs mathematical elimination curves (`C = C₀ · e⁻ᵏᵗ`) for tracked supplements directly beneath the macro-trend graph. Example half-lives used by the app include Zinc at 12 days and Maca at 20 hours; the overlay shows how estimated serum levels overlap.
- **365-day activity matrix:** A native XAML, GitHub-style heatmap shows yearly event frequency and maximum daily volume yields. Selecting a day locates and scrolls to the corresponding log.
- **Macro-trend enthusiasm chart:** A 14-day rolling expenditure graph compares cumulative biological output with a mathematical baseline derived from the configured recovery thresholds.
- **Interactive charts:** LiveCharts powers Cartesian timelines, pie charts, and stacked-row profiles.
- **Careful chart interaction:** Tooltips use quadrant and spatial calculations to stay within the UI instead of covering adjacent controls or grids. Pointer-event gates prevent background charts from calculating or projecting overlays while modal dialogs are open.

### Medical workflows and reports

- **Clinical Delta Matrix:** Compare any two stored Clinical-Lab records. The matrix calculates absolute changes and relative percentage changes in volume, concentration, motility, progressive motility, and morphology. It also compares average event gaps, thermal events, and Zinc saturation in the preceding 74-day spermatogenesis window.
- **74-day Thermal Shadow:** A severe heat event—such as a fever above 101°F or prolonged hot-tub/sauna exposure—marks the system as compromised for 74 days. The app uses this window to protect statistical baselines and avoid premature clinical testing.
- **Ground-truth clinical override:** A later lab result meeting the app's normal-baseline thresholds (concentration ≥15 M/mL and motility ≥40%) clears an active Thermal Shadow. DP2 treats the result as evidence to restore analytical tracking.
- **Supplement saturation analysis:** Estimates supplement buildup over a rolling window and compares results across contiguous, uncompromised datasets. Thermal-shadow-affected records are excluded when assessing whether supplements correlate with volume yield or recovery speed.
- **Auto-calibration:** Recommends a personalized floor from the 25th percentile of successful intervals and a ceiling from the 90th percentile of observed intervals. It excludes thermal-shadow-affected intervals, requires at least three successful observations, and does not apply percentage adjustments to clinical lab values.
- **90-day PDF report:** Produces a printable retrospective with print-ready 2× charts, the biometric profile, clinical delta analysis, and high-level statistics instead of repetitive date loops. A setting controls whether personal session notes are included in the clinical export.
- **Clinical Blackout Mode:** Use a scheduled appointment to track the abstinence window and visually suppress event interference before a medical baseline test. The app tracks WHO 2021 guidance: ideal abstinence is 48–72 hours; acceptable abstinence is 48–168 hours.

### Security, audit history, and local data

- **Offline-first operation:** There is no telemetry, cloud sync, or background network activity. Data stays in the local `inventory.db` file. GitHub is contacted only when you explicitly start an update check in Settings.
- **Immutable edit history:** Editing a log creates a snapshot in `LogEditHistory` with what changed, when it changed, and the previous values. The edit dialog lets you inspect and restore snapshots.
- **Automatic backups:** SQLite WAL mode and busy-timeout protection help avoid database locks. On exit, if data changed, DP2 creates a transactionally consistent backup with SQLite's `VACUUM INTO` and retains the newest 10 files.
- **Pre-migration snapshots:** The app creates a database snapshot before schema migrations or column additions.
- **Stealth Mode:** Press the `Escape` hardware keybinding to apply a hardware-accelerated Avalonia blur across the entire UI and obscure sensitive information from nearby viewers.
- **Sandbox Mode:** Swap the live database into a backup partition and view 300 procedurally generated, biologically weighted fake records. Turning Sandbox Mode off restores the real database.

## Technology and dependencies

| Area | Technology |
| --- | --- |
| Backend | C# and .NET 10, including native OS file handling, background processing, and QuestPDF report generation |
| UI | Avalonia UI 11 with XAML and MVVM; native, hardware-accelerated rendering |
| Charts and graphics | LiveCharts and SkiaSharp for high-performance UI drawing and headless rendering for PDF charts |
| Database | Local SQLite3, WAL mode, direct C# `SqliteConnection` access, and BLOB storage for medical files |
| Tests | MSTest integration and service tests targeting .NET 10 |

Core NuGet packages:

- **Avalonia and Avalonia.Desktop:** Cross-platform native UI in place of the former HTML/JavaScript frontend.
- **LiveChartsCore.SkiaSharpView.Avalonia (v2.0.0-rc3):** Skia-rendered timelines, event distributions, and yield profiles.
- **QuestPDF:** Native vector-PDF generation, combined with LiveCharts headless Skia rendering for offline chart creation.
- **Microsoft.Data.Sqlite:** Local SQLite access.
- **SkiaSharp.NativeAssets.Linux, SkiaSharp.NativeAssets.macOS, and SkiaSharp.NativeAssets.Win32:** Platform-specific native libraries needed for headless PDF rendering and hardware-accelerated charts.

## Repository layout

The app project is at the repository root; tests are in `Tests/`.

| Path | Purpose |
| --- | --- |
| `DadPlanner2.csproj` | Main Avalonia application |
| `App.axaml`, `MainWindow.axaml` | Application and desktop UI definitions |
| `ViewModels/` | MVVM presentation logic |
| `Models/` | Persisted domain models |
| `services/` | SQLite, export, analysis, reporting, and validation services |
| `Tests/` | MSTest integration and service tests |
| `dadplanner-2-run.sh` | Linux development launcher |
| `dadplanner-2-run.bat` | Windows development launcher |
| `dadplanner-2-run.command` | macOS development launcher |
| `dadplanner-2-install-desktop.sh` | User-local Linux application-menu installer |

The launch scripts are intended for a source checkout. They resolve their own location, so they also work when started from another current directory.

## Install and run

### Prerequisites

- .NET SDK 10.0 or later.
- On Linux, WebKit2GTK is not required. The app uses native Avalonia rendering through Skia.

Clone the repository:

```bash
git clone https://github.com/ArchKaine/DadPlanner2.git
cd DadPlanner2
```

### Start the app from source

Use the launcher for your operating system:

**Linux (Fedora/Nobara):**

```bash
./dadplanner-2-run.sh
```

**macOS:** Apple's Gatekeeper flags unsigned scripts by default. Grant execute permission and clear the quarantine flag before running:

```bash
chmod +x dadplanner-2-run.command
xattr -c dadplanner-2-run.command
./dadplanner-2-run.command
```

**Windows:**

```cmd
dadplanner-2-run.bat
```

### Add the Linux application-menu entry

From the repository root, install a user-local `.desktop` entry. The same installer works from an extracted Linux release package:

```bash
./dadplanner-2-install-desktop.sh
```

The entry is installed under `${XDG_DATA_HOME:-~/.local/share}/applications`; root access is not required. The installer adds the app icon and window identity so supported desktop environments can group DP2 correctly on the taskbar or dock.

- A source checkout launches through the pre-flight script.
- An extracted release package launches the self-contained app directly.
- If you move the application folder, run the installer again to refresh the saved path.

## Updates and releases

### Check for updates

Start the check manually from **Settings → Check & Install GitHub Update**. The app does not check in the background.

- **Source checkout:** Updates fast-forward from `origin/main` only when the checkout is on `main` and source files are clean. Source changes and divergent branches are never overwritten. Tracked `bin/` and `obj/` build outputs are reset before updating because the launcher regenerates them.
- **Installed release build:** Downloads the matching platform package, verifies its SHA-256 digest from GitHub, replaces the app, and restarts it. The app directory must be writable for the update to install.

Source-checkout updates use `main`; installed builds update when a newer public release is available. The release workflow runs when a `v*` version tag is pushed. It tests the tagged source, builds packages for Linux x64, Windows x64, macOS x64, and macOS ARM64, and attaches them to a GitHub Release. Linux packages include the desktop-launcher installer and icon.

### Recent updates (v1.0.5)

- **Dual-track readiness and activity:** Track optional 1–5 readiness self-checks alongside event cadence. The dashboard and 90-day report distinguish self-reported or observed rebound estimates from behavioral event gaps. Check-ins are stored in the local log and included in exports.
- **Linux desktop integration:** Add Dad Planner 2 to the application menu with its own icon and window identity. The installer works from a source checkout or an extracted Linux release package.
- **GitHub updates:** Check on demand in Settings. Source checkouts update from `main` only when clean and fast-forwardable; installed builds download and verify the matching platform package before replacing the app and restarting.
- **Release packages:** Version tags build Linux x64, Windows x64, macOS x64, and macOS ARM64 archives. Linux packages include the desktop installer and icon.

## Data and backups

DP2 creates `inventory.db` under the platform-specific application-data directory selected by .NET:

| Platform | Typical database directory |
| --- | --- |
| Fedora/Nobara | `~/.local/share/PIMS/` |
| Windows | The current user's local application-data directory |
| macOS | `~/Library/Application Support/PIMS/` |

Backups are stored alongside the application's data in the configured backup directory. The app retains the newest 10 snapshots.

## Development and testing

Run the test suite from the repository root:

```bash
dotnet test Tests/DadPlanner2.Tests.csproj
```

## Build and publish

DP2 can be published as a self-contained, single-file executable with the .NET SDK.

**Linux (primary target; tested on Nobara/KDE):**

```bash
dotnet publish -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true
```

**Windows:**

```bash
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

**macOS x64:**

```bash
dotnet publish -c Release -r osx-x64 --self-contained true -p:PublishSingleFile=true
```

Publish output is written under `bin/Release/` and includes the complete application output. The repository launchers are for development: they require the .NET 10 SDK and restore NuGet packages before starting the project.

To publish update packages, push a semantic-version tag such as `v1.0.0`. The `Publish release` workflow runs tests, builds the platform archives—including macOS ARM64—and attaches them to a GitHub Release.

## Interpretation and safety

Dad Planner 2 organizes personal observations. It does not diagnose infertility, assess medical risk, or establish that a supplement caused an outcome. Recovery gaps, saturation percentages, Thermal Shadow filtering, pharmacokinetic curves, and supplement comparisons are observational calculations; their quality depends on consistent logging and adequate samples.

Readiness check-ins are self-reported, and rebound estimates are derived from logged outcomes. Neither is a clinical assessment. Discuss clinical values and attached reports with a qualified medical professional.

The local database contains sensitive health information. Protect the operating-system account, backups, exported files, and any artifacts you publish.
