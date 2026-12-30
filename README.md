# AI Activity

AI Activity is a local task manager for ChatGPT, OpenAI Codex and Claude Code on Windows.
See which apps and linked chats use the most RAM, CPU and GPU. Check disk activity
across your PC and see which local tasks are waiting.

[Download the Windows x64 release](https://github.com/Elmo33/ai-activity/releases/latest) ·
[Track a command](https://github.com/Elmo33/ai-activity/blob/main/docs/tracking.md) ·
[MIT license](LICENSE)

![Selecting a memory slice highlights the Codex Android build. Jump to peak shows it used 7.42 GiB of RAM.](docs/demo.gif)

*15-second demo. All chats and readings shown here are fictional. [View a still image](docs/live.png).*

## Start in under a minute

1. On Windows 10 or 11 x64 with .NET Framework 4.8 or newer, download
   `AI-Activity-windows-x64.zip` and extract the entire folder.
2. Open **AIActivity.exe**. No admin access, login, package manager or setup wizard is needed.
   The release is unsigned. If local policy restricts unsigned files, use an approved build.
3. **Live** opens on **Whole laptop**. Click any resource heading to collapse
   or reopen that row. The app remembers your choices across restarts.

To verify a download, compare the output of
`Get-FileHash .\AI-Activity-windows-x64.zip -Algorithm SHA256` with the release checksum.

## Live in version 1.3.0

- **Whole laptop** shows memory, CPU and GPU as stacked bars. AI usage grows
  from the left. Indigo stripes on the right show other PC activity, including
  Windows. The gray gap is free capacity. Each bar names its biggest AI
  contributor and underlines the combined AI share.
- **Apps and chats** lists shared ChatGPT usage first, followed by confirmed
  Codex chats and shared Codex usage. Shared Claude usage comes next, followed
  by confirmed Claude Code chats. Helpers and local tasks without a confirmed
  chat appear separately. All groups stay expanded.
- **Shared** covers only processes without a confirmed chat. Each process
  counts once. ChatGPT stays mint green, Codex violet and Claude terracotta.
  Linked chats use shades of their app's color. Names match their bar slices.
- **AI only** rescales those three bars to compare tracked usage. Disk activity
  and the one-minute trends still reflect the laptop.
- **Select a slice or row** to highlight the same owner across bars and see
  more precise readings and app I/O. Select it again to clear.
- **GPU** stays visible when expanded. After 10 seconds above 90% usage, a
  shortcut to **Apps** appears. A warning flags readings delayed by eight seconds.
- **Running and waiting** tasks appear together with time spent in each state.
  Their presence alone cannot tell you which job is blocking another.

![Live with GPU and disk collapsed](docs/collapsed.png)

## Explore a spike

- **Apps** groups the same processes by app, helper or tracked task. Select
  a metric for GPU, I/O, CPU or memory history. Choose **Whole PC** for system
  history, including physical disk throughput.
- **History** lets you drag the time cursor, use the arrow keys or **Jump to peak**.
  Compare memory then and now, including jobs that have since finished. The
  top strip stays live. Select **Now** to resume following the newest reading.
- **Local tasks** under Apps and History lists jobs reported by a compatible
  launcher. AI Activity cannot see a remote queue. It never schedules work,
  changes limits or ends processes.

![History showing the sample peak with the task that was running](docs/history.png)

Samples are taken roughly every two seconds. Pick a 1, 5 or 15 minute window.
Minimize to keep collecting. Closing the window clears the in-memory history.
Long gaps or a dash indicate missing data. Very short tasks can fall between samples.

## Which chats can it identify?

The monitor measures Windows processes. A single desktop renderer or app server
can serve several conversations. **An ordinary ChatGPT or Claude desktop chat
may have no individual RAM reading.** Linked RAM is the private working set of
identified local work. It does not measure a conversation's text, context
window, cloud resources or the memory you would recover by closing a chat.

| Source | How a task is identified |
| --- | --- |
| Codex | Tagged local jobs or a running `codex [exec] resume <uuid>` command. The latter reflects the launch ID, even if the CLI later changes chats. |
| Claude Code | Tagged jobs or a local session record matching the worker's process ID and start time. |
| Shared apps | Recognized app processes without a confirmed chat association, including shared desktop infrastructure. |
| Unassigned | Detected helpers or local tasks that have no unambiguous owner. |

To label a command, ask a local agent to run it through **AITrack.exe**.
For example, from the extracted folder in PowerShell with Node.js available,

```powershell
.\AITrack.exe "Example task" -- node.exe -e "setTimeout(() => {}, 15000)"
```

A manual terminal usually has no chat ID. The task will still appear under
**Local tasks**. The [tracking guide](docs/tracking.md) covers supported session
IDs, sandboxed terminals, queue integration and marker cleanup. In the ZIP,
open `tracking.md` alongside the executables.

## What the numbers mean

| Metric | Measurement |
| --- | --- |
| RAM | Private resident memory per process. Live uses decimal MB and GB. Apps and History use binary MiB and GiB. System RAM includes other applications and Windows. |
| CPU | Share of total logical processor capacity. A single fully occupied core can be well below 100%. |
| GPU | Live compares every slice on the laptop's single busiest GPU engine. Apps and History show each group's own busiest engine. Those readings can come from different engines and cannot be added. |
| Disk | Live shows the busiest physical drive's active time and read and write speeds in decimal MB/s. These are drive-wide measurements. |
| App I/O | Includes file, network and device transfers. It cannot establish an individual chat's share of physical disk activity. |

Windows samples system and process counters separately. If tracked usage
briefly exceeds the system reading, the bar fits the measured proportions
into the system's used portion. The hover values retain the raw readings.
Small percentages are rounded for display.

The app uses local Windows performance counters and matches known process names,
ancestry and task metadata in the current Windows session. Detached workers,
unrecognized executables, other Windows sessions, WSL internals and browser-only
chats may be missing. Unavailable counters can make totals partial.

## Privacy and installation

The monitor has no telemetry, updater or external service. It reads local
process information, optional task markers and session metadata, including
titles from the Codex session index and Claude Code session records. A local
WMI query checks Codex resume command lines for a literal session ID. It
keeps the ID and discards the command line. It does not open chat transcripts.
**Hide titles** masks chat names and task labels for this session. Keep secrets
out of task labels. Windows saves collapsed rows under `HKCU\Software\AI Activity`.
The optional tracker starts the command you supply. That command has its own
permissions and network behavior.

To install shortcuts for the current user, run `.\Install.ps1 -DesktopShortcut`
from an extracted ZIP if PowerShell scripts are allowed. Omit the switch for
Start menu only. **Start with Windows** is opt-in. It writes one per-user Run
entry and opens minimized at sign-in. Close the app before upgrading or
uninstalling. Run `.\Uninstall.ps1` for a managed install. For portable use,
disable startup first, then close and remove the extracted files.

## Build and test locally

From a source checkout on Windows x64 with .NET Framework 4.8 and PowerShell 5.1
or later, run

```powershell
.\build.ps1 -Test -Package
```

The build uses the Windows .NET Framework compiler and WPF. No NuGet restore or
network access is needed. The executables and sample screenshots go to `out`.
The release ZIP and SHA-256 checksum go to `dist`. See [Contributing](CONTRIBUTING.md)
for test coverage and release steps.

AI Activity is an independent project. OpenAI and Anthropic do not maintain it.
