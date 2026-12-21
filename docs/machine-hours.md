# Machine hours — the script for Claude Code hours

**Machine hours** are the time in which Claude Code really worked on your own PC, by project and day. They sit next to the
human hours and apart from them: they never go into the export, the summaries or the invoicing. They tell you how much a
job really cost and, above all, they work as a reminder: if on some day Claude worked on a project and nobody logged any
hours, Oroclocco points it out. Italian version: [`ore-macchina.md`](ore-macchina.md).

## How it works

1. The script [`strumenti/ore-macchina/ore_macchina.py`](../strumenti/ore-macchina/ore_macchina.py) (Python 3.10 or later,
   standard library only) reads the Claude Code transcripts in `~/.claude/projects/` changed in the last 30 days, main
   sessions and subagents.
2. For each session it computes the intervals in which the machine really works (version 3 of the measure). It counts the
   time between one event and the next, but it does not count:
   - the wait for the user before one of their messages (or before a message sent by a program, such as `claude -p`);
   - the wait, after the end of the turn, for a background task, a scheduled wake-up or a message from another session,
     which reopen the turn by themselves; while a turn is running the same waits are work;
   - the time in which a command waits for the user to grant or deny a permission, or to answer a question;
   - the wait for a subagent that finished and is then resumed;
   - any silence longer than 15 minutes, which counts for nothing (not 15 minutes: zero).

   The wait starts from the last real work (model reply, tool result, end of the turn): the context lines written just
   before the message (hook output, file open in the editor, reminders) do not shorten it. The main session and its
   subagents produce their own intervals, merged: work done in parallel counts once. Parallel sessions are merged the same
   way when read.
3. It sends to the service, with `POST /api/machine-hours/sessions`, for each session: id, folder it was opened in, git
   branch, intervals in UTC and version of the measure. **Never the text of the messages.** Each send replaces the intervals
   of the same session: repeating it creates no duplicates and recovers the sessions never sent.
4. The service assigns each interval to the day it starts on and finds the projects from the folder through the links (MCP
   tools `link_folder`, which adds a project, and `unlink_folder_project`; or the «Work folders» page): the longest linked
   folder wins, case and slashes do not matter. A folder can have several projects on an equal footing, for example a
   project and its fixed-price follow-up: its hours go to the group, one «A + B» line compared with the human hours of all of
   them. Folders with no link are listed by `list_unlinked_folders`. **Temporary folders** are never linked, but their
   hours stay: they are the scratch folders of the sessions, under `AppData\Local\Temp`, and the Claude Desktop scratch
   workspaces, under `scratch-workspaces`. If one is used on several days, the script reports it as an anomaly: the work
   should move to a real folder.
5. After sending, the script shows the **uncovered days** of the last 7 days: groups of projects with at least 15 minutes of
   machine hours and no human hours on any project, not even non-billable ones. Personal projects are never uncovered. All
   the reports (this one and the next two) concern only the project of the folder the script starts from, unless `--all`
   is given, and those you asked to ignore (`dismiss_uncovered_day`, `dismiss_temporary_folder`) do not come back.
   Temporary folders appear with the titles of the sessions that worked in them.
6. **Sessions to check**: the script compares the measure with the «dense activity», which counts only the stretches
   between events at most 2 minutes apart and is a lower bound independent of the rules. A session of the last 7 days that
   exceeds it by more than 30 minutes and by more than half probably has a wait the rules do not recognise: the script
   lists it («Sessions to check …») without changing its hours. The check is local only; nothing of it reaches the service.

Tests: `python -I -m unittest discover -s strumenti/ore-macchina -p "test_*.py"` from the root of the repository, on
synthetic transcripts.

## Commands

From the repository folder, a trial that sends nothing:

```powershell
python -I strumenti/ore-macchina/ore_macchina.py --dry-run
```

Recording on the service (the same address as the MCP, without `/mcp`):

```powershell
python -I strumenti/ore-macchina/ore_macchina.py --url http://service-address:5198
```

Without `--url` the script writes to the local service `http://127.0.0.1:5198`. Other options: `--days N` (sessions changed
in the last N days, 30), `--report-days N` (uncovered days and sessions to check to show, 7; 0 to hide them), `--pause N`
(minutes of silence that close an interval, 15), `--transcripts <folder>`, `--folder <folder>` (reports of the project of
that folder; normally the one the script starts from), `--all` (reports of every project). All sessions are recorded
anyway. With `--dry-run` the sessions to check also carry the «to check» mark in the list.

Full recalculation after a change of version of the measure: the same command with `--days 3650`, which sends again all the
sessions still on disk; those already gone keep the previous version.

Output: `Recorded N sessions (M intervals) …` (or the text in the chosen language) and then the uncovered days. Exit code 0
even with the service unreachable or unusable, for example an interrupted or non-JSON reply: the next run recovers the
sessions. If the service refuses a batch of sessions, the script sends them again one by one, lists the refused ones with
the service's message and goes on with the others; at the end it exits with code 1. A transcript that disappeared or cannot
be read is skipped with a warning.

The language of the messages is the one chosen in the service («Settings» page), or the one of the `OROCLOCCO_LANGUAGE`
variable; the texts are in `strumenti/ore-macchina/locales/`, one file per language.

## When to run it

The handiest way is to run it at the end of every work session with Claude Code, from the project folder: for example by
writing in your personal Claude Code instructions to run the recording command when the session closes and to report the
uncovered days, without logging hours by itself. Running it by hand once a day works too: each run reads the last 30 days
again, so nothing is lost as long as the transcripts stay on disk.

At the end of a session Claude can also write the project's status line and next step, which appear on the «Projects»
page, with the MCP tool `record_project_status` (`folder` = the work folder of the session).

## Limits

Work with no local transcript (other machines, cloud sessions) does not count. A foreground command that lasts more than 15
minutes with no other lines counts zero, like a PC in standby: in practice this is rare, because shell tools stop after 10
minutes at most. A message coming from a program (`claude -p`, the SDK) opens a turn like the user's: the wait before it
does not count. The transcript format is not documented: it was checked on versions 2.1.266-2.1.329 of Claude Code; if it
changes, the script is fixed and `SCRIPT_VERSION` is raised (today `3`). Transcripts stay on the PC for 30 days (the
`cleanupPeriodDays` default): whatever has not been sent by then is lost.
