# Contributing to AI Activity

Build on Windows x64 with .NET Framework 4.8. The bundled framework compiler
targets C# 5. Keep the desktop app and task wrapper usable offline.

## Local checks

Run `.\build.ps1 -Test` from the checkout. The tests cover PID reuse and
ownership, GPU aggregation, metadata validation, launcher argument handling,
exit codes, cleanup, history, title masking and both UI themes.
Use synthetic process or session data. Never commit a transcript, local
settings, real identifiers or a screenshot of a personal desktop.

When changing the UI, inspect `out/live.png`, `out/live-light.png`,
`out/collapsed.png`, `out/shared.png`, `out/ai-only.png`, `out/selected.png`,
`out/compact.png`, `out/large.png`, `out/history.png` and `out/apps-small.png`.
Exercise the window at laptop resolution and with scaling. Check empty,
shared-only and linked tasks. Collapse each resource independently, restart
and check that the same rows stay closed. Select a slice in both scales.
Check that Codex chats appear under ChatGPT and Claude Code chats under
Claude. A chat must stay visible even when its shared app row is absent.
Confirm each label matches its slice when usage changes. In Whole laptop,
check that AI starts on the left and other PC activity ends at the right
edge, with free capacity between them. Check both full and idle readings.
Confirm the GPU stack uses one engine and the disk row stays drive-wide.
Use synthetic samples to check delayed readings and sustained GPU load.
Refresh public images only from the synthetic renderer.

## Releases

Run `.\build.ps1 -Package` in a clean checkout. The packaging step runs
the tests first. Verify the archive contents, extract to a fresh directory,
run the portable app and test a command with AITrack. Compare the SHA-256
digest to the archive and attach both files to the matching release tag.
Keep private integrations outside this repository.
