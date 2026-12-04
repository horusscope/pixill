**New: task progress panes.** Any program, script or AI agent on your machine can show a progress bar on the widget by writing a small JSON file. Each job gets its own pane under the weather: what it is doing now, percent, time left, and a bar that sizes each step by its real time as the job goes on. Panes exist only while there is a job to show. The format, and a ready-made helper (`tools/progress.py`), are in the [README](https://github.com/horusscope/pixill#showing-a-jobs-progress) and [docs/tasks.md](https://github.com/horusscope/pixill/blob/main/docs/tasks.md).

**Fixed: the widget blinked out for a moment when leaving Show desktop (Win+D).** It now settles directly above the desktop while your windows come back, instead of dropping underneath it first.

Your settings carry over; the new `tasks` settings appear in `config.json` with their defaults.

**Check a download** (needs the [GitHub CLI](https://cli.github.com/)):

```
gh attestation verify Pixill.exe -R horusscope/pixill
```

or compare its SHA-256 with `SHA256SUMS.txt` (`certutil -hashfile Pixill.exe SHA256`). The files are built by GitHub Actions from the tagged commit and carry a signed build attestation; they do not carry a Windows (Authenticode) signature, so SmartScreen may warn on first run. See [docs/signing.md](https://github.com/horusscope/pixill/blob/main/docs/signing.md).

| File | Use |
|---|---|
| `Pixill.exe` | The whole program in one file. Run it from anywhere. |
| `Pixill-1.1.0.msi` | Installer: Program Files, Start menu entry, starts with Windows. Upgrades earlier versions in place. |
