<h1 align="center">DISKY</h1>

<p align="center">
  <a href="https://github.com/thetrufflegouda/DISKY/releases/download/v1.0.1/DISKY-1.0.1-Windows-x64.zip"><img src="docs/downloads/windows.svg" alt="Download for Windows"></a>
</p>

Make sensor monitoring cool again! Apollo 8 made the first crewed lunar orbit in 1968, and Apollo 11 made the first crewed lunar landing in 1969. "DISKY" is a portable Windows hardware monitor with sensor reports, saved groups, and CSV logging - featuring design inspired by the Apollo command module's DSKY (Display and Keyboard). Astronauts used its keypad to talk to the guidance computer, its lamps to check status, and its display to read navigation data. 

<p align="center">
  <img src="media/screenshots/disky.png" alt="DISKY showing sample CPU, GPU, RAM, and VRAM readings">
</p>

## Run

Download the Windows x64 ZIP from the [latest release](https://github.com/thetrufflegouda/disky/releases/latest), extract it, and open `DISKY.exe`. Keep the package files together. Approve the Windows elevation prompt for additional sensor access, or cancel to use limited-access mode.

Drag the metal casing to move DISKY and grab an edge or corner to resize it. Press **Alt+F4** to close it.

## Controls

- **HOME** opens your home group. **DFLT GROUP** starts with CPU and GPU temperature and power, RAM usage, and VRAM.
- Click a **lamp** or press **REPORTS** to open a report. **ALL** lists every available reading. Use the arrow keys or scroll over the display to change pages.
- **CRNT**, **MIN**, and **MAX** switch between current readings and the extremes recorded since launch.
- **MENU → NEW GROUP** accepts a keyboard name, then lets you select sensors and save. Select a saved group in **MENU** to activate, edit, or delete it. The **DFLT GROUP** menu entry lets you choose your home group.
- **MENU → START LOG** asks where to save an all-sensor CSV. **STOP LOG** closes the file. The speaker icon toggles button sounds.

## Build

Build the portable package on Windows with the .NET 10 SDK.

```powershell
dotnet publish Disky.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -o dist/DISKY
```

Run `dist/DISKY/DISKY.exe`. Use `--study` for sample readings or `--limited` for limited-access live readings.

## License

The DISKY code uses the [MIT License](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.txt) for component and asset terms.
