# Contributing to AI Activity

Build on Windows x64 with .NET Framework 4.8. The bundled framework compiler
targets C# 5. Keep the desktop app and task wrapper usable offline.

## Local checks

Run `.\build.ps1 -Test` from the checkout. The tests cover PID reuse and
ownership, GPU aggregation, metadata validation, launcher argument handling,
exit codes, cleanup, history, title masking and both UI themes.
Use synthetic process or session data. Never commit a transcript, local
settings, real identifiers or a screenshot of a personal desktop.

When changing the UI, inspect `out/live.png`, `out/shared.png`, `out/ai-only.png`,
`out/compact.png`, `out/large.png`, `out/history.png` and `out/apps-small.png`.
Exercise the running window at laptop resolution
and with scaling. Check empty, shared-only and linked tasks. Refresh public
images only from the synthetic renderer.

## Releases

Run `.\build.ps1 -Package` in a clean checkout. The packaging step runs
the tests first. Verify the archive contents, extract to a fresh directory,
run the portable app and test a command with AITrack. Compare the SHA-256
digest to the archive and attach both files to the matching release tag.
Keep private integrations outside this repository.
