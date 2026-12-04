#!/usr/bin/env python3
"""progress.py - report a long-running job to Pixill's task panes (see docs/tasks.md).

One JSON file per task in Pixill's tasks folder; Pixill notices the change and draws a pane with a bar.
A task is a list of SEGMENTS; each has a guessed duration and a number of TICKS.

  progress.py start ID "Title" NAME:EST[:TICKS] ...   EST = seconds, or 90s / 30m / 2h. The first segment starts running.
  progress.py tick  ID [N]        add N ticks (default 1) to the running segment     progress.py tick ID --to K
  progress.py next  ID [NAME]     finish the running segment, start the next one (or the one called NAME)
  progress.py done  ID            progress.py fail ID [note]         progress.py rm ID         progress.py list

From Python: import progress; progress.start(id, title, [(name, est_s, ticks), ...]); progress.tick(id); progress.next(id); progress.done(id)
(tick() writes at most twice a second). Runs on Windows and inside WSL. The folder is %LOCALAPPDATA%/Pixill/tasks unless
the PIXILL_TASKS environment variable names another (set it if tasks.dir in Pixill's config.json was changed)."""
import sys, os, json, time, re, tempfile, subprocess
try: import fcntl
except ImportError: fcntl = None                     # Windows: no lock; keep to one writer per task
def _dir():
    d = os.environ.get('PIXILL_TASKS') or os.environ.get('PROGRESS_DIR')
    if d: return d
    if os.name == 'nt': return os.path.join(os.environ['LOCALAPPDATA'], 'Pixill', 'tasks')
    try:                                             # WSL: ask Windows where its LOCALAPPDATA is
        w = subprocess.run(['cmd.exe', '/c', 'echo %LOCALAPPDATA%'], capture_output=True, text=True, cwd='/mnt/c').stdout.strip()
        return os.path.join(subprocess.run(['wslpath', '-u', w], capture_output=True, text=True).stdout.strip(), 'Pixill', 'tasks')
    except Exception: raise SystemExit('set PIXILL_TASKS to the tasks folder')
DIR = _dir()
LOCKS = os.path.join(tempfile.gettempdir(), 'pixill-progress')
def _name(i): return re.sub(r'[^A-Za-z0-9._-]', '_', i)
def _path(i): return os.path.join(DIR, _name(i) + '.json')
def _secs(s):
    m = re.fullmatch(r'([0-9.]+)([smh]?)', s); return float(m.group(1)) * {'': 1, 's': 1, 'm': 60, 'h': 3600}[m.group(2)]
def _write(p, d):
    d['updated'] = time.time(); tmp = p + '.tmp'
    with open(tmp, 'w') as f: json.dump(d, f)
    for k in range(6):
        try: os.replace(tmp, p); return
        except PermissionError: time.sleep(0.05)           # the widget is reading it this instant
    with open(p, 'w') as f: json.dump(d, f)
def _update(i, fn):
    os.makedirs(LOCKS, exist_ok=True); os.makedirs(DIR, exist_ok=True)
    with open(os.path.join(LOCKS, _name(i) + '.lock'), 'w') as lk:
        if fcntl: fcntl.flock(lk, fcntl.LOCK_EX)
        p = _path(i); d = None
        if os.path.exists(p):
            with open(p) as f: d = json.load(f)
        d = fn(d)
        if d is not None: _write(p, d)
def _cur(d):
    for s in d['segments']:
        if s['state'] == 'running': return s
    return None
def _close(s, now):
    if s['state'] == 'pending': s['started'] = now
    s.update(state='done', ended=now, done=max(s['ticks'], s['done']) if s['ticks'] > 1 else 1)
def start(i, title, segs):
    """segs: [(name, est_s, ticks)]"""
    now = time.time()
    S = [dict(name=n, est_s=float(e), ticks=int(t), done=0, state='pending', started=0, ended=0) for n, e, t in segs]
    S[0].update(state='running', started=now)
    _update(i, lambda d: dict(v=1, id=i, title=title, state='running', note='', started=now, ended=0, segments=S))
_last = {}
def tick(i, n=1, to=None, throttle=0.5):
    """Count progress in the running segment. Writes at most every 'throttle' seconds per process (the count is kept)."""
    acc = _last.setdefault(i, [0, 0.0]); acc[0] += n
    if to is None and time.time() - acc[1] < throttle: return
    add, acc[0], acc[1] = acc[0], 0, time.time()
    def fn(d):
        if not d: return None
        s = _cur(d)
        if not s: return None
        s['done'] = int(to) if to is not None else s['done'] + add; s['ticks'] = max(s['ticks'], s['done']); return d
    _update(i, fn)
def flush(i):
    if _last.get(i, [0])[0]: _last[i][1] = 0.0; tick(i, 0)
def next(i, name=None):
    flush(i)
    def fn(d):
        if not d: return None
        now = time.time(); S = d['segments']; c = _cur(d)
        if c: _close(c, now)
        k = None
        for j, s in enumerate(S):
            if (name is None and s['state'] == 'pending') or (name is not None and s['name'] == name): k = j; break
        if k is None:
            if name is not None: raise SystemExit(f'no segment {name!r}')
            d.update(state='done', ended=now); return d
        for s in S[:k]:
            if s['state'] != 'done': _close(s, now)
        S[k].update(state='running', started=now, ended=0); return d
    _update(i, fn)
def done(i):
    flush(i)
    def fn(d):
        if not d: return None
        now = time.time()
        for s in d['segments']:
            if s['state'] != 'done': _close(s, now)
        d.update(state='done', ended=now); return d
    _update(i, fn)
def fail(i, note=''):
    flush(i)
    def fn(d):
        if not d: return None
        d.update(state='failed', ended=time.time(), note=note); return d
    _update(i, fn)
def rm(i):
    try: os.remove(_path(i))
    except FileNotFoundError: pass
def main(a):
    if len(a) < 1 or a[0] in ('-h', '--help'): print(__doc__); return
    c = a[0]
    if c == 'list':
        for f in sorted(os.listdir(DIR)) if os.path.isdir(DIR) else []:
            if f.endswith('.json'):
                d = json.load(open(os.path.join(DIR, f))); print(d['id'], d['state'], '·', d['title'], '·', ' | '.join(f"{s['name']} {s['state']} {s['done']}/{s['ticks']}" for s in d['segments']))
    elif c == 'start': start(a[1], a[2], [((p := x.split(':'))[0], _secs(p[1]) if len(p) > 1 else 1, int(p[2]) if len(p) > 2 else 1) for x in a[3:]])
    elif c == 'tick':
        if len(a) > 3 and a[2] == '--to': tick(a[1], 0, to=int(a[3]))
        else: tick(a[1], int(a[2]) if len(a) > 2 else 1, throttle=0)
    elif c == 'next': next(a[1], a[2] if len(a) > 2 else None)
    elif c == 'done': done(a[1])
    elif c == 'fail': fail(a[1], ' '.join(a[2:]))
    elif c == 'rm': rm(a[1])
    else: raise SystemExit(__doc__)
if __name__ == '__main__': main(sys.argv[1:])
