# AI Activity

A local Windows monitor for ChatGPT, Codex, Claude and the tasks they start.
Find out which process is holding memory, what was running during a spike and
how long a local check has been waiting. Keep using your existing desktop apps.

[Download the Windows x64 release](https://github.com/Elmo33/ai-activity/releases/latest) ·
[Track a command](https://github.com/Elmo33/ai-activity/blob/main/docs/tracking.md) ·
[MIT license](LICENSE)

![AI Activity showing a sample chat, its local processes and a task queue](docs/live.png)

*The screenshots use fictional tasks and measurements rendered by the test suite.*

## Start in under a minute

1. On Windows 10 or 11 x64 with .NET Framework 4.8 or newer, download
   `AI-Activity-windows-x64.zip` and extract the entire folder.
2. Open **AIActivity.exe**. No admin access, login, package manager or setup wizard is needed.
   The release is unsigned. If local policy restricts unsigned files, use an approved build.
3. Select **Apps** to see detected processes immediately. Select **Live breakdown**
   to inspect an identified chat or see what is shared or unassigned.

To verify a download, compare the output of
`Get-FileHash .\AI-Activity-windows-x64.zip -Algorithm SHA256` with the release checksum.

## Read the window

- **Live breakdown** ranks identified chats by private RAM. Select a row to see
  its recent peak, executable names, process IDs and memory. Click a metric
  at the top to change the detail graph. Use **Hide titles** to mask chat names
  and task labels for this session. Process names and IDs stay visible.
- **Apps** groups the same processes by app, helper or tracked task. Choose
  **Whole PC** for system history. Switching views does not count tasks twice.
- **History** lets you drag the time cursor, use the arrow keys or **Jump to peak**.
  Compare memory then and now, including jobs that have since finished. The
  top strip stays live. Select **Now** to resume following the newest reading.
- **Local tasks** shows running or queued work reported by a compatible launcher.
  The timer measures time in the current state. AI Activity cannot see a remote
  queue. It never schedules work, changes limits or ends processes.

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
| RAM | Private resident memory per process in MiB or GiB. System RAM includes other applications and Windows. |
| CPU | Share of total logical processor capacity. A single fully occupied core can be well below 100%. |
| GPU | Busiest engine across adapters for each group. Different rows may peak on different engines, so percentages do not add up. |
| App I/O | Read and write throughput including file, network and device transfers. PC disk shows physical drive throughput. |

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
**Hide titles** affects display only. Do not put secrets in task labels.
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
