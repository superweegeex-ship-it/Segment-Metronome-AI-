# Segment Metronome for LiveSplit

A classic LiveSplit layout component that starts a steady synthesized tone at a chosen elapsed time in one chosen segment. For example, choose `BitFS`, set `Start at` to `23.3` seconds, choose a duration, and select the timing method used by your run.

## Build

This component targets .NET Framework 4.8, like current classic LiveSplit. Install Visual Studio Build Tools with the .NET desktop build tools and .NET Framework 4.8 targeting pack. Build from a Developer PowerShell, pointing `LiveSplitDir` at the folder containing `LiveSplit.exe`, `LiveSplit.Core.dll`, and `UpdateManager.dll`:

```powershell
msbuild .\SegmentMetronome.csproj /p:LiveSplitDir="C:\Path\To\LiveSplit" /p:Configuration=Release
```

Build both the plugin and its 32-bit Creative mixer helper:

```powershell
msbuild .\AudioHelper\AudioHelper.csproj /p:Configuration=Release
```
## Installation

Copy `bin\Release\net48\SegmentMetronome.dll` and `AudioHelper\bin\Release\net48\SegmentMetronome.AudioHelper.exe` into LiveSplit's `Components` folder, restart LiveSplit, then add **Segment Metronome** under Layout Settings → Add Component → Control.

## Settings and behavior

- Segment is selected by its position in the currently loaded run. Reopen the settings if you reorder or replace the run's segments.
- Start time accepts tenths of a second. Playback begins as soon as LiveSplit's update reaches that time. In metronome mode, the BPM setting is 20–999.
- Duration accepts tenths of a second (minimum 0.1). Beeping stops when that duration has elapsed from the configured start time, even if the segment continues.
- Playback can be set to **Metronome** or **Audio file**. Choose a WAV or MP3 file; it starts at the trigger and stops at the duration limit. Enable **Loop audio file** to repeat it until the duration ends.
- When enabled, the plugin mutes the selected audio device for the metronome duration and restores its previous mute state afterwards. On supported Sound Blaster devices, the helper mutes only the Line In monitoring control. Whole-output muting is a separate opt-in fallback, since it can also silence the metronome.
- Choose the output device in the component settings. The active Windows default output is selected when no saved device is available.
- Game Time uses LiveSplit's game-time clock and Real Time uses its real-time clock. If the selected clock has no split time for the preceding segment, the metronome waits until a usable split time is available.
- The metronome runs while the selected segment is active and the timer is running. It stops when the timer is paused, reset, or moves to another segment; it can start again if the selected segment becomes active again.
- The sound is a short, synthesized 1200 Hz tone with a brief edge fade; it does not use the Windows system beep sound or sound theme.
