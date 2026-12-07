<p align="center">
  <img src="Xaplix%20Logo.png" alt="Xaplix logo" width="160" />
</p>

# Xaplix

**Xaplix** is a free Windows desktop app that keeps your PC clean, fast and secure.
It is built with C#, .NET 10 and WPF, and uses no third-party packages.

## Features

### Dashboard
- **PC health score** out of 100, from junk files, memory, startup apps, free disk space and security, with a button to fix each issue and a **Fix issues** button that cleans junk and frees memory in one go
- Live CPU and memory usage, with graphs of the last 60 seconds
- Disk read/write speed and network download/upload speed
- Windows version, processor, RAM, PC name, uptime and free space on every drive
- How much space Xaplix has freed so far

### Junk Cleaner
Scan first, review what was found, then clean. Files that are in use are skipped, never forced.

| Area | What is cleaned |
| --- | --- |
| Windows | Temporary files (older than 24 h), Windows temp files, thumbnail cache, crash dumps and error reports, Windows Update download cache, Delivery Optimization cache, DirectX shader cache, Recycle Bin |
| Browsers | Cache of Google Chrome, Microsoft Edge, Brave, Opera and Mozilla Firefox (logins, history and bookmarks are **not** touched) |

- **Temp folders**: clear `%TEMP%` and `C:\Windows\Temp` completely in one click
- **Keep in Recycle Bin**: optionally move cleaned files to the Recycle Bin, so they can be restored
- Categories you untick stay unticked next time

Items marked **Admin** need Xaplix to run as administrator.

### Disk Space
- **Large files**: finds the biggest files on a drive or folder, and the folders that hold the most
- **Duplicate files**: finds identical copies (compared by contents, not just name) in your user folders, a drive or any folder, keeps the oldest copy and moves the rest to the Recycle Bin
- Files of installed programs are shown but can't be deleted from here

### RAM Booster
- Lists apps running in the background without a window, with the memory they use
- Closes the ones you tick (updaters, helpers and apps that start with Windows are ticked for you)
- **Compact memory** asks running apps to give back memory they aren't using

### Startup Apps
- Apps that start with Windows from the registry, the Startup folders and **Task Scheduler**
- Turn each one on or off, the same way Task Manager does, so every change can be undone
- **Delay** an app: Xaplix starts it a minute after you sign in, so the PC is ready sooner

### Installed Apps
- Every installed program **and Microsoft Store app**, with icon, publisher, version, install date and size
- Sort by size, name or date, and search
- Uninstall from Xaplix; afterwards it offers to remove the folders the program left behind

### Processes
- Lists running processes sorted by memory use, with search
- Ends a process after you confirm (critical Windows processes are protected)

### Security
A security score based on these checks, with a button to fix each problem:

- Antivirus status, Microsoft Defender real-time protection, virus definition age and last quick scan
- Windows Firewall (or a third-party firewall), User Account Control, Windows Update
- Remote Desktop, SMBv1, Secure Boot, hidden file extensions
- BitLocker drive encryption, Memory integrity (core isolation) and SmartScreen

### Runs quietly in the background
- **Notification-area icon** with quick actions: clean junk, free up RAM, open, exit
- **Scheduled maintenance**: clean junk and compact memory every day, 3, 7, 14 or 30 days, with a notification of what was freed
- **Start with Windows** (opens in the tray), and the close button can keep Xaplix running

### Settings, history and updates
- Dark and light theme, graphics quality (Auto picks what your PC draws smoothly)
- **History** of everything Xaplix cleaned, closed or removed, with totals for this month, this year and all time
- **Install on this PC**: Start Menu shortcut and an entry in Windows Settings > Apps, no administrator rights needed
- **Automatic updates** from this repository's GitHub releases

## Requirements

- Windows 10 or Windows 11 (64-bit)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build, or the .NET 10 Desktop Runtime to run the small build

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
| **SingleExeLite** | `dotnet publish src/Xaplix -p:PublishProfile=SingleExeLite` | `publish\lite\Xaplix.exe` | ~1.4 MB | [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |
| **SingleExe** | `dotnet publish src/Xaplix -p:PublishProfile=SingleExe` | `publish\Xaplix.exe` | ~70 MB | Nothing (.NET is built in) |

`SingleExe` downloads the .NET runtime from nuget.org the first time, so it needs access to `api.nuget.org`.
`SingleExeLite` builds fully offline.

### Publishing a release (for automatic updates)

Xaplix checks `github.com/salman-321-user/Xaplix/releases/latest`. To ship an update:

1. Raise `<Version>` in `src/Xaplix/Xaplix.csproj` (for example to `1.2.0`).
2. Build both exes.
3. Create a GitHub release with the tag `v1.2.0` and attach the two files with exactly these names:
   - `Xaplix.exe` (the full build)
   - `Xaplix-lite.exe` (the small build, renamed)

Each copy of Xaplix downloads the same kind of exe it already is.

### Code signing (optional)

Unsigned apps show a Windows SmartScreen warning when downloaded. With a code-signing certificate
installed and `signtool.exe` (from the Windows SDK) available, sign while publishing:

```powershell
dotnet publish src/Xaplix -p:PublishProfile=SingleExe -p:SignThumbprint=YOUR_CERTIFICATE_THUMBPRINT
```

## Project structure

```
src/Xaplix
├── Assets/        Logo, app icon and the 3D icons as .svg files
├── Controls/      RingGauge and Sparkline
├── Core/          MVVM base classes and commands
├── Helpers/       Windows API calls, converters, theme, Recycle Bin and shell helpers
├── Models/        Data shown in the UI
├── Services/      Cleaning, disk space, memory, startup, apps, security, schedule, tray, install and update logic
├── Themes/        Styles and the 3D icons
├── ViewModels/    One view model per page
└── Views/         One view per page
```

## Safety

- Nothing is deleted without a scan and a confirmation first; scheduled cleaning only cleans the junk kinds you tick.
- Temporary files changed in the last 24 hours are left alone by the normal scan.
- Large files, duplicates and leftover folders always go to the Recycle Bin, so they can be restored.
- Startup apps are disabled, never deleted.
- Xaplix never closes apps on its own; the RAM Booster only closes the apps you tick.
- Xaplix does not touch the registry for "cleaning" and does not change system settings without your click.
- The update check only contacts this repository on GitHub; nothing about you or your PC is sent.
