# مصروفي (ExpenseApp)

[English](README.md) | [العربية](README.ar.md)

A personal expense-tracking application built with **.NET MAUI** and **.NET 10**. The app helps users record and review expenses, organize transactions by category, and understand spending through summaries and charts.

## Overview

- **Application name:** مصروفي
- **Android package:** `com.melkicompany.masrofi`
- **Current project version:** `1.3.4` (version code `8`)
- **Primary platform:** Android
- **Additional targets:** Windows, iOS, and Mac Catalyst (subject to the required platform tooling)

## Features

- Record and manage expenses.
- Organize expenses by category and review spending summaries.
- View spending information through charts, with right-to-left layout support for Arabic.
- Arabic and English localization.
- Scheduled expense reminders and reminder rescheduling after device restart.
- Local SQLite database powered by Entity Framework Core.
- Manual database backup and restore workflows.
- Safe legacy database migration with integrity checks and protection against overwriting an existing non-empty database.
- Automated tests for core logic and database migration scenarios.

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
| Tests | .NET test project |

## Requirements

- .NET 10 SDK
- .NET MAUI workload
- Android SDK and Android build tools for Android builds
- Visual Studio 2022 with the .NET MAUI workload, or the .NET CLI
- Windows 10/11 for Windows development; macOS with the relevant workloads for iOS and Mac Catalyst

The Android application declares Android API 24 as its minimum supported platform version.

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

If the Android SDK is installed in the standard location used by this development environment:

```powershell
dotnet build -c Release -f net10.0-android -p:AndroidSdkDirectory="$env:LOCALAPPDATA\Android\Sdk"
```

If your Android SDK is installed elsewhere, replace the SDK directory with its actual path.

### Run the automated tests

```powershell
dotnet test .\ExpenseApp.Tests\ExpenseApp.Tests.csproj -c Release
```

### Build for Windows

On a Windows machine with the required MAUI workloads:

```powershell
dotnet build -c Release -f net10.0-windows10.0.19041.0
```

## Project Structure

The repository contains the MAUI application, platform-specific configuration, shared resources, and a dedicated test project.

- `Pages/` — application pages and screens.
- `Platforms/` — platform-specific configuration and implementation.
- `Resources/` — images, fonts, localization, and UI styles.
- `ExpenseApp.Tests/` — automated tests.

## Data and Privacy

Expense data is stored locally in an SQLite database. Android automatic backup is disabled in the application manifest to avoid unintended system-level copying of database and preference files. Use the application's supported manual backup workflow to create and transfer backups.

## Development Workflow

The project uses two primary branches:

- `development` — day-to-day development and verification.
- `main` — stable version.

Changes should be developed and tested on `development`. Merge into `main` only after review and explicit approval.

## Releases

Published Android APK releases are distributed separately through the [MelkiApps-Releases](https://github.com/smailmelki/MelkiApps-Releases) repository.

## License

No open-source license has been specified in this repository. All rights remain with the copyright holder unless a license is added.
