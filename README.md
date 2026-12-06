<p align="center">
  <img src="Xaplix%20Logo.png" alt="Xaplix logo" width="160" />
</p>

# Xaplix

**Xaplix** is a free Windows desktop app that keeps your PC clean, fast and secure.
It is built with C#, .NET 10 and WPF, and uses no third-party packages.

## Features

### Dashboard
- Live CPU and memory usage
- Windows version, processor, RAM, PC name and uptime
- Free space on every drive
- How much space Xaplix has freed so far
- One-click shortcuts to Disk Cleanup, Optimize Drives, Storage Sense, Windows Update, Windows Security and Task Manager

### Junk Cleaner
Scan first, review what was found, then clean. Files that are in use are skipped, never forced.

| Area | What is cleaned |
| --- | --- |
| Windows | Temporary files (older than 24 h), Windows temp files, thumbnail cache, crash dumps and error reports, Windows Update download cache, Delivery Optimization cache, DirectX shader cache, Recycle Bin |
| Browsers | Cache of Google Chrome, Microsoft Edge, Brave, Opera and Mozilla Firefox (logins, history and bookmarks are **not** touched) |

Items marked **Admin** need Xaplix to run as administrator.

### Startup Apps
- Lists apps that start with Windows, from the registry and the Startup folders
- Turn each one on or off with a switch, the same way Task Manager does, so every change can be undone
- Shows the publisher and opens the file location

### Processes
- Lists running processes sorted by memory use, with search
- Ends a process after you confirm (critical Windows processes are protected)

### Security
A security score based on these checks, with a button to fix each problem:

- Antivirus status (any antivirus registered with Windows Security Center)
- Microsoft Defender real-time protection, virus definition age and last quick scan
- Windows Firewall (or a third-party firewall)
- User Account Control (UAC)
- When Windows updates were last installed
- Remote Desktop
- SMBv1 (the outdated protocol used by WannaCry)
- Secure Boot
- Hidden file extensions (can be fixed in one click)

You can also run a Defender quick scan or update virus definitions from inside Xaplix.

## Requirements

- Windows 10 or Windows 11 (64-bit)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build, or the .NET 10 Desktop Runtime to run a build

## Build and run

```powershell
git clone https://github.com/salman-321-user/Xaplix.git
cd Xaplix
dotnet run --project src/Xaplix
```

Or open `Xaplix.sln` in Visual Studio and press **F5**.

### Make a single .exe

There are two publish profiles:

| Profile | Command | Output | Size | Needs on the target PC |
| --- | --- | --- | --- | --- |
| **SingleExeLite** | `dotnet publish src/Xaplix -p:PublishProfile=SingleExeLite` | `publish\lite\Xaplix.exe` | ~1.3 MB | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |
| **SingleExe** | `dotnet publish src/Xaplix -p:PublishProfile=SingleExe` | `publish\Xaplix.exe` | ~70 MB | Nothing (.NET is built in) |

`SingleExe` downloads the .NET runtime from nuget.org the first time, so it needs access to `api.nuget.org`.
`SingleExeLite` builds fully offline.

## Project structure

```
src/Xaplix
├── Controls/      RingGauge (circular progress control)
├── Core/          MVVM base classes and commands
├── Helpers/       Windows API calls, converters, process and shell helpers
├── Models/        Data shown in the UI
├── Services/      Cleaning, startup, security and system information logic
├── Themes/        Dark theme styles
├── ViewModels/    One view model per page
└── Views/         One view per page
```

## Safety

- Nothing is deleted without a scan and a confirmation first.
- Temporary files changed in the last 24 hours are left alone.
- Startup apps are disabled, never deleted.
- Xaplix does not touch the registry for "cleaning" and does not change system settings without your click.
