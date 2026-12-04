# Task progress panes

Pixill can show the progress of long-running jobs. Each job gets its own pane under the weather: one line of
text (the step it is on, percent, time left) and a framed bar. The panes exist only while there is something
to show; a finished job stays for `keepDoneSeconds` and then leaves. Right-click a pane to dismiss it.

Any program can feed it. Write one JSON file per job into the tasks folder; Pixill is notified by Windows when
a file there changes (it does not poll).

- Folder: `%LOCALAPPDATA%\Pixill\tasks` unless `tasks.dir` in config.json names another.
- Write the file whole (to a temporary name, then rename over the old one). A file caught half-written is ignored.

## The file

```json
{
  "id": "nightly", "title": "nightly build", "state": "running", "note": "",
  "started": 1796371200.0, "updated": 1796371290.5, "ended": 0,
  "segments": [
    { "name": "compiling",  "est_s": 600, "ticks": 240, "done": 240, "state": "done",    "started": 1796371200.0, "ended": 1796371260.0 },
    { "name": "testing",    "est_s": 900, "ticks": 1800, "done": 310, "state": "running", "started": 1796371260.0, "ended": 0 },
    { "name": "packaging",  "est_s": 60,  "ticks": 1,   "done": 0,   "state": "pending", "started": 0, "ended": 0 }
  ]
}
```

Times are Unix seconds. `state` of the job: `running`, `done`, `failed`. `state` of a segment: `pending`,
`running`, `done`. `updated` must move whenever the file is written: a running job that has not been written
to for `staleHours` is taken to be abandoned.

## How the bar is worked out

A job is a list of segments, and each segment has a guessed duration (`est_s`) and a number of ticks.

- Each segment's share of the bar is its time: the real time once it has finished, elapsed ÷ fraction while it
  runs and has reported at least 5 % of its ticks, and the guess otherwise. So the guesses only need to be
  right relative to each other, and they matter less as the job goes on.
- A segment with one tick cannot report progress. It fills by elapsed time against its guess and stops at 95 %
  until it ends.
- Percent = done share ÷ whole; time left = whole − done share. Notches under the frame mark where the
  segments meet.

## Settings (config.json)

```json
"tasks": { "enabled": true, "dir": "", "keepDoneSeconds": 300, "staleHours": 24, "maxShown": 4 }
```
