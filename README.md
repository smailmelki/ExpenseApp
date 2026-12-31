# مصروفي (ExpenseApp)

[English](README.md) | [العربية](README.ar.md)

**مصروفي (ExpenseApp)** is a personal expense-tracking Android application built with **.NET MAUI** and **.NET 10**. It helps you quickly record daily expenses, organize spending by custom categories, monitor your monthly wallet budget, explore yearly and monthly bar charts, search expenses across any date range, receive smart reminder notifications during your chosen hours only, and update directly inside the app via **MelkiApps-Releases**.

## Overview

- **Application name:** مصروفي
- **Android package:** `com.melkicompany.masrofi`
- **Current version:** `1.3.6` (version code `10`)
- **Primary platform:** Android (API 24+)
- **Additional targets:** Windows, iOS, and Mac Catalyst (subject to the required platform tooling)
- **Latest APK release:** [ExpenseApp v1.3.6 on MelkiApps-Releases](https://github.com/smailmelki/MelkiApps-Releases/releases/tag/ExpenseApp-v1.3.6)

## Screenshots

| Home Screen | Add Expense | Month Details & Chart |
| :---: | :---: | :---: |
| <img src="docs/screenshots/home.jpg" alt="Home Screen" width="220" /> | <img src="docs/screenshots/add-expense.jpg" alt="Add Expense Popup" width="220" /> | <img src="docs/screenshots/month-details.jpg" alt="Month Details and Chart" width="220" /> |

| Settings (General & Budget) | Settings (Notifications & Backup) |
| :---: | :---: |
| <img src="docs/screenshots/settings-general.jpg" alt="General Settings" width="220" /> | <img src="docs/screenshots/settings-notifications-backup.jpg" alt="Notifications and Backup Settings" width="220" /> |

> *Screenshots captured on `v1.3.5` (dark mode, Arabic RTL).*

## Features

- **Daily & Monthly Expense Tracking:** Add, edit, and delete expenses with category, amount, date/time, and optional notes — including instant Undo on deletion.
- **Wallet Budget & Multi-Currency:** Set your monthly wallet balance and choose your preferred currency (`DZD`, `SAR`, `USD`, `EUR`, `GBP`, `JPY`).
- **Custom Categories:** Create, edit, and color-code expense categories with safe deletion protection for categories linked to existing expenses.
- **Yearly & Monthly Statistics:**
  - Yearly overview with interactive bar charts (**By Category** and **By Month**) supporting horizontal scrolling and clean RTL/LTR Arabic and English labels.
  - Detailed month view with category bar chart and expandable daily breakdown.
  - Cross-year **date-range search** displaying matching transactions, count, and decimal-exact period totals.
- **Smart Time-Window Reminders:** Schedule recurring reminders every **3, 6, or 12 hours** restricted to a configurable daily active window (e.g., daytime `08:00–22:00` or overnight windows), or switch to 24-hour mode — automatically rescheduled after device restart.
- **In-App Updates (`MelkiApps-Releases`):** Check manually from the Settings toolbar icon or update card, download over HTTPS, verify file size and **SHA-256** checksum, and install directly on Android via `FileProvider`.
- **Localization & Themes:** Full **Arabic (RTL)** and **English (LTR)** localization with **Light** and **Dark** mode support.
- **Local Storage & Backup:** Offline-first SQLite database powered by Entity Framework Core 10, manual backup/restore via system file picker, and safe legacy database migration with integrity checks.
- **Automated Tests:** Dedicated xUnit test suite covering financial precision, date-range search, chart layout and yearly aggregation, reminder window scheduling, backup/migration safety, and in-app update verification.

## Technology

| Component | Technology |
|---|---|
| Application framework | .NET MAUI 10 |
| Language | C# |
| UI | XAML |
| Database | SQLite |
| Data access | Entity Framework Core 10 |
| Notifications | Plugin.LocalNotification |
| UI utilities | CommunityToolkit.Maui |
| Updates | Central `MelkiApps-Releases` manifest (HTTPS + SHA-256 + Android `FileProvider`) |
| Tests | xUnit (.NET 10) |

## Requirements

- .NET 10 SDK
- .NET MAUI workload
- Android SDK and Android build tools for Android builds
- Visual Studio 2022 with the .NET MAUI workload, or the .NET CLI
- Windows 10/11 for Windows development; macOS with the relevant workloads for iOS and Mac Catalyst

The Android application declares **Android API 24** as its minimum supported platform version.

## Getting Started

Clone the repository and switch to the development branch:

```powershell
git clone https://github.com/smailmelki/ExpenseApp.git
cd ExpenseApp
git switch development
```

Restore dependencies:

```powershell
dotnet restore
```

### Build for Android

```powershell
dotnet build -c Release -f net10.0-android -p:AndroidSdkDirectory="$env:LOCALAPPDATA\Android\Sdk"
```

### Run the automated tests

```powershell
dotnet test .\ExpenseApp.Tests\ExpenseApp.Tests.csproj -c Release
```

### Build for Windows

```powershell
dotnet build -c Release -f net10.0-windows10.0.19041.0
```

## Project Structure

- `Classes/` — core business logic, reminder scheduler, chart renderer, backup manager, and in-app updater.
- `ItemsView/` — popups and detail views (add/edit expense, categories, month details).
- `Models/` & `Migrations/` — SQLite EF Core context, entities, safe path helper, and migrations.
- `Pages/` — main pages (`HomePage`, `StatePage`, `SettingPage`, `UpdatePage`, `StartupErrorPage`).
- `Platforms/` — platform-specific configuration and Android `FileProvider` setup.
- `Resources/` — icons, fonts, localization (`ar` / `en`), and styles.
- `docs/screenshots/` — app screenshots featured in the README.
- `ExpenseApp.Tests/` — automated unit tests.

## Data and Privacy

Expense data is stored locally in an SQLite database on your device. Android automatic backup is disabled in the manifest to prevent unintended copying of database and preference files; use the in-app manual backup and restore workflow instead. Update checks are strictly manual — no network connection is made on app startup.

## Development Workflow

- `development` — day-to-day development and verification.
- `main` — stable release branch.

Changes are developed and tested on `development` and merged into `main` after review and approval.

## Releases

Signed Android APK releases are published through the central [MelkiApps-Releases](https://github.com/smailmelki/MelkiApps-Releases) repository and delivered directly via the in-app updater.

## License

No open-source license has been specified in this repository. All rights remain with the copyright holder unless a license is added.
