# Track a local task

AI Activity can monitor supported desktop processes without a wrapper. Use
AITrack for commands you want to label explicitly, including local tests, builds
and preview servers. AITrack runs in a terminal and exits when the program exits.
It does not schedule, limit, pause or terminate other tasks.

## Run a command

From PowerShell in the extracted release folder, with Node.js available on PATH, try

```powershell
.\AITrack.exe "Preview" -- node.exe -e "setTimeout(() => {}, 15000)"
```

Open **Apps** and look for **Preview** under **Local tasks**. Typical usage from
another folder after installation is

```powershell
$track = Join-Path $env:LOCALAPPDATA 'Programs\AI Activity\AITrack.exe'
& $track "Unit tests" -- node.exe --test
& $track "Preview server" -- python.exe -m http.server 8000 --bind 127.0.0.1
```

Supply a visible label of 1 to 60 UTF-16 code units. Use a short description
without secrets. The label is visible on the screen and temporarily on disk.
The tracker resolves a Windows executable by explicit path or absolute local
PATH entries. The extension .exe is optional. Scripts and shell aliases require
their interpreter. For example, use powershell.exe -File with a PowerShell script.
Use your shell's usual quoting for individual arguments.

The child inherits the working directory, environment and console streams.
The tracker returns its exit code. Usage errors return 2, an executable lookup
failure returns 127 and launch errors return 126. A reporting error prints a
warning and the command still runs. Commands that finish between samples may
never appear. Once the main command exits, a detached child can lose its link.

## Link tasks to chats

When an agent launches the wrapper, AITrack looks for CODEX_THREAD_ID or
CLAUDE_CODE_SESSION_ID in its inherited environment. Exactly one valid UUID
selects the provider. A manual launch usually has neither. With no clear
provider the task remains unassigned. The monitor may use a shortened ID if
the local session title is unavailable.

## Restricted environments

AITrack normally writes temporary records in %LOCALAPPDATA%\AI Activity\jobs.
If a sandbox gives your shell a private copy of that folder, choose an existing
local directory that both the agent and the monitor can access. Keep it outside
source control and restrict write access to your own account. Set AI_ACTIVITY_JOBS
to its full path in the shell that launches AITrack. To let the monitor read
the same folder, put just that absolute path on one line in
%LOCALAPPDATA%\AI Activity\jobs-path.txt in your desktop account. Restart the
monitor. Keep the environment override and this configuration in sync. Removing
the override and the text file restores the default.

Job markers are advisory local input. A user or program with write access to
that folder can provide misleading labels or associations. Monitoring uses
these records for display only.

## Report from another launcher

A compatible Node.js launcher can publish a UTF-8 JSON file named after its
own decimal process ID, such as 1234.json. This example uses illustrative values.

```json
{
  "pid": 1234,
  "started": 1800000000000,
  "since": 1800000000123,
  "label": "Unit tests",
  "state": "running",
  "provider": "",
  "session": ""
}
```

Both timestamps are Unix milliseconds. Use the launcher process creation time
for started. Update since whenever state changes between waiting and running.
Use codex or claude as provider and the matching session UUID, or leave both
empty. The monitor checks that the process is still alive. Keep records small,
publish updates atomically and remove your own marker on exit. On Windows,
readers should share read, write and delete access. AITrack uses a handle
that deletes its file on close, including after abnormal termination.
