# Prove di ore_macchina.py su trascrizioni sintetiche, scritte in una cartella temporanea (mai trascrizioni vere), e con
# un piccolo servizio HTTP finto in locale per gli invii. Cartelle, nomi e titoli sono inventati.
# Le prove girano in italiano qualunque sia la lingua della macchina (setUpModule); quelle sulle lingue la cambiano.
# Lancio dalla radice del repository: python -I -m unittest discover -s strumenti/ore-macchina -p "test_*.py"
import io
import json
import os
import string
import tempfile
import threading
import time
import unittest
from contextlib import redirect_stdout
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from unittest import mock

import ore_macchina
from ore_macchina import CONTEXT, HUMAN, WORK

SESSION = "11111111-2222-3333-4444-555555555555"
OTHER = "99999999-8888-7777-6666-555555555555"
PAUSE = timedelta(minutes=30)

# La funzione vera, prima che setUpModule la sostituisca: serve alle prove sul riconoscimento della lingua del sistema.
REAL_SYSTEM_LANGUAGE = ore_macchina.system_language
_patchers = []


def setUpModule():
    """Lingua fissa per le prove: niente OROCLOCCO_LANGUAGE della macchina, lingua del sistema «it»."""
    environment = mock.patch.dict(os.environ)
    environment.start()
    os.environ.pop(ore_macchina.LANGUAGE_VARIABLE, None)
    system = mock.patch.object(ore_macchina, "system_language", return_value="it")
    system.start()
    _patchers.extend([environment, system])
    ore_macchina.use_language("it")


def tearDownModule():
    """Toglie le sostituzioni di setUpModule."""
    for patcher in reversed(_patchers):
        patcher.stop()


def at(clock):
    """Istante del 3 novembre 2026 in UTC, da «HH:MM» o «HH:MM:SS», nella forma delle trascrizioni."""
    parts = [int(part) for part in clock.split(":")] + [0]
    return datetime(2026, 11, 3, parts[0], parts[1], parts[2], 500000, tzinfo=timezone.utc).isoformat().replace("+00:00", "Z")


def human(clock, session=SESSION, cwd=r"d:\Progetti\Prova", branch="main"):
    """Messaggio dell'utente che apre un turno."""
    return {"type": "user", "timestamp": at(clock), "sessionId": session, "cwd": cwd, "gitBranch": branch,
            "origin": {"kind": "human"}, "message": {"role": "user", "content": "testo sintetico"}}


def work(clock, session=SESSION, kind="assistant", branch="main", cwd=r"d:\Progetti\Prova"):
    """Riga di lavoro della macchina: risposta del modello oppure, con kind «user», risultato di uno strumento."""
    row = {"type": kind, "timestamp": at(clock), "sessionId": session, "cwd": cwd, "gitBranch": branch}
    if kind == "user":
        row["toolUseResult"] = {}
    return row


def context(clock, kind="attachment", session=SESSION):
    """Riga di contesto: allegato, riga di sistema che non chiude il turno o promemoria."""
    if kind == "attachment":
        return {"type": "attachment", "timestamp": at(clock), "sessionId": session, "attachment": {"type": "total_tokens_reminder"}}
    if kind == "system":
        return {"type": "system", "subtype": "local_command", "timestamp": at(clock), "sessionId": session}
    return {"type": "user", "isMeta": True, "timestamp": at(clock), "sessionId": session, "message": {"content": "promemoria"}}


def stop(clock, session=SESSION):
    """Fine del turno con gli hook."""
    return {"type": "system", "subtype": "stop_hook_summary", "timestamp": at(clock), "sessionId": session}


class WorkIntervalsTests(unittest.TestCase):
    """Regola degli intervalli, senza file."""

    def instant(self, clock):
        return datetime.fromisoformat(at(clock).replace("Z", "+00:00"))

    def test_user_waiting_is_excluded_and_machine_work_is_kept(self):
        events = [(self.instant("09:00"), HUMAN), (self.instant("09:20"), WORK), (self.instant("09:40"), HUMAN), (self.instant("09:45"), WORK)]
        self.assertEqual(
            [(self.instant("09:00"), self.instant("09:20")), (self.instant("09:40"), self.instant("09:45"))],
            ore_macchina.work_intervals(events, PAUSE))

    def test_a_silence_over_the_pause_cuts_the_interval(self):
        events = [(self.instant("09:00"), HUMAN), (self.instant("09:10"), WORK), (self.instant("09:41"), WORK), (self.instant("09:50"), WORK)]
        self.assertEqual(
            [(self.instant("09:00"), self.instant("09:10")), (self.instant("09:41"), self.instant("09:50"))],
            ore_macchina.work_intervals(events, PAUSE))

    def test_context_counts_only_when_work_follows(self):
        events = [(self.instant("09:00"), HUMAN), (self.instant("09:02"), CONTEXT), (self.instant("09:10"), WORK),
                  (self.instant("09:15"), CONTEXT), (self.instant("09:19:59"), CONTEXT), (self.instant("09:20"), HUMAN),
                  (self.instant("09:25"), WORK), (self.instant("09:29"), CONTEXT)]
        self.assertEqual(
            [(self.instant("09:00"), self.instant("09:10")), (self.instant("09:20"), self.instant("09:25"))],
            ore_macchina.work_intervals(events, PAUSE))

    def test_single_events_give_no_interval(self):
        self.assertEqual([], ore_macchina.work_intervals([(self.instant("09:00"), HUMAN)], PAUSE))
        self.assertEqual([], ore_macchina.work_intervals([], PAUSE))


class TranscriptTests(unittest.TestCase):
    """Lettura di sessioni sintetiche: file principale, subagenti, righe copiate."""

    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.root = Path(self.folder.name)
        self.project = self.root / "d--Progetti-Prova"
        self.project.mkdir()

    def tearDown(self):
        self.folder.cleanup()

    def write(self, path, rows):
        path.parent.mkdir(parents=True, exist_ok=True)
        with open(path, "w", encoding="utf-8") as handle:
            for row in rows:
                handle.write((row if isinstance(row, str) else json.dumps(row)) + "\n")
        return path

    def session_file(self, rows, session=SESSION):
        return self.write(self.project / f"{session}.jsonl", rows)

    def intervals(self, main):
        return ore_macchina.to_payload(ore_macchina.collect_session(main, PAUSE))["intervals"]

    def test_turns_subagents_and_background_notifications(self):
        main = self.session_file([
            {"type": "custom-title", "sessionId": SESSION},
            {"type": "queue-operation", "timestamp": at("08:59"), "sessionId": SESSION},
            human("09:00"),
            work("09:01"),
            work("09:05", kind="user"),
            stop("09:10"),
            # L'utente risponde dopo 20 minuti: l'attesa resta fuori. Righe di coda e di pull request non contano.
            {"type": "queue-operation", "timestamp": at("09:29"), "sessionId": SESSION},
            {"type": "pr-link", "timestamp": at("09:20"), "sessionId": SESSION},
            human("09:30", branch="feat/prova"),
            work("09:35", branch="feat/prova"),
            # Un compito in background riapre il turno senza l'utente: l'attesa della macchina resta dentro.
            {"type": "user", "timestamp": at("09:50"), "sessionId": SESSION, "origin": {"kind": "task-notification"},
             "message": {"content": "notifica"}},
            work("09:52", branch="feat/prova"),
            # Un messaggio scritto a turno in corso non apre un turno.
            {"type": "attachment", "timestamp": at("09:55"), "sessionId": SESSION,
             "attachment": {"type": "queued_command", "origin": {"kind": "human"}}},
            work("09:58", branch="feat/prova"),
            "riga non leggibile",
        ])
        # Il subagente lavora mentre il principale aspetta il compito: copre 09:36-09:40, già dentro l'intervallo.
        self.write(self.project / SESSION / "subagents" / "agent-a1.jsonl", [work("09:36", kind="user"), work("09:40")])

        session = ore_macchina.collect_session(main, PAUSE)

        self.assertEqual(r"d:\Progetti\Prova", session["folder"])
        self.assertEqual("feat/prova", session["gitBranch"])
        payload = ore_macchina.to_payload(session)
        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:10:00Z"}, {"start": "2026-11-03T09:30:00Z", "end": "2026-11-03T09:58:00Z"}],
            payload["intervals"])
        self.assertEqual({"sessionId", "folder", "gitBranch", "intervals", "scriptVersion"}, set(payload))
        self.assertEqual("3", payload["scriptVersion"])
        self.assertNotIn("testo sintetico", json.dumps(payload))

    def test_context_written_just_before_user_message_does_not_absorb_the_waiting(self):
        # Fine del turno alle 09:10; alle 09:39:59 l'hook del messaggio, il promemoria e un allegato precedono la riga dell'utente.
        main = self.session_file([human("09:00"), work("09:05"), stop("09:10"), context("09:12", kind="attachment"),
                                  context("09:39:59", kind="meta"), context("09:39:59", kind="system"), context("09:39:59"),
                                  human("09:40"), context("09:40"), work("09:45")])

        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:10:00Z"}, {"start": "2026-11-03T09:40:00Z", "end": "2026-11-03T09:45:00Z"}],
            self.intervals(main))

    def test_messages_without_origin_are_recognised_from_turn_origin_as_object_or_text(self):
        def message(clock, turn_origin):
            return {"type": "user", "timestamp": at(clock), "sessionId": SESSION, "cwd": r"d:\Progetti\Prova",
                    "turnOrigin": turn_origin, "promptSource": "sdk", "message": {"content": "testo sintetico"}}

        # Versioni precedenti: oggetto {"kind": ...}; versioni recenti: testo. Nessuno dei due assorbe l'attesa dell'utente.
        main = self.session_file([message("09:00", {"kind": "human"}), work("09:05"), work("09:06"), message("09:20", "human"),
                                  work("09:25"), message("09:40", {"kind": "sdk"}), work("09:41"), message("09:50", "sdk"), work("09:52")])

        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:06:00Z"}, {"start": "2026-11-03T09:20:00Z", "end": "2026-11-03T09:25:00Z"},
             {"start": "2026-11-03T09:40:00Z", "end": "2026-11-03T09:41:00Z"}, {"start": "2026-11-03T09:50:00Z", "end": "2026-11-03T09:52:00Z"}],
            self.intervals(main))

    def test_machine_reopenings_cut_only_after_the_end_of_the_turn(self):
        # Regola 1: compito in background, altra sessione (riga meta) e risveglio programmato (riga meta con turnOrigin testo).
        # Dopo la fine del turno l'attesa resta fuori; a turno in corso (09:45, nessuna fine) è lavoro.
        def end(clock):
            return {"type": "assistant", "timestamp": at(clock), "sessionId": SESSION, "message": {"stop_reason": "end_turn"}}

        notification = {"type": "user", "timestamp": at("09:20"), "sessionId": SESSION, "origin": {"kind": "task-notification"}}
        peer = {"type": "user", "isMeta": True, "timestamp": at("09:40"), "sessionId": SESSION, "origin": {"kind": "peer"}}
        mid_turn = {"type": "user", "timestamp": at("09:55"), "sessionId": SESSION, "origin": {"kind": "task-notification"}}
        wakeup = {"type": "user", "isMeta": True, "timestamp": at("10:20"), "sessionId": SESSION, "turnOrigin": "scheduled"}
        main = self.session_file([human("09:00"), work("09:04"), end("09:05"), stop("09:06"), notification, work("09:22"), end("09:23"),
                                  peer, work("09:41"), work("09:45"), mid_turn, work("09:58"), end("10:00"), wakeup, work("10:21")])

        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:06:00Z"}, {"start": "2026-11-03T09:20:00Z", "end": "2026-11-03T09:23:00Z"},
             {"start": "2026-11-03T09:40:00Z", "end": "2026-11-03T10:00:00Z"}, {"start": "2026-11-03T10:20:00Z", "end": "2026-11-03T10:21:00Z"}],
            self.intervals(main))

    def test_waits_for_the_user_inside_a_tool_call_are_subtracted(self):
        # Regola 2: permesso chiesto all'utente (user_temporary) e domanda all'utente (AskUserQuestion) tolti; una regola salvata
        # (user_permanent) non chiede nulla e il comando è lavoro. Vale anche dentro un subagente.
        def call(clock, tool_id, name):
            return {"type": "assistant", "timestamp": at(clock), "sessionId": SESSION,
                    "message": {"content": [{"type": "tool_use", "id": tool_id, "name": name}]}}

        def result(clock, tool_id, source=None):
            row = {"type": "user", "timestamp": at(clock), "sessionId": SESSION, "toolUseResult": {},
                   "message": {"content": [{"type": "tool_result", "tool_use_id": tool_id}]}}
            if source:
                row["permissionDecision"] = {"source": source}
            return row

        main = self.session_file([human("09:00"), call("09:01", "t1", "Bash"), result("09:11", "t1", "user_temporary"),
                                  call("09:12", "t2", "AskUserQuestion"), result("09:20", "t2"),
                                  call("09:21", "t3", "Bash"), result("09:29", "t3", "user_permanent"), work("09:30")])
        self.write(self.project / SESSION / "subagents" / "agent-e5.jsonl",
                   [call("10:00", "s1", "Bash"), result("10:05", "s1", "user_reject"), work("10:06")])

        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:01:00Z"}, {"start": "2026-11-03T09:11:00Z", "end": "2026-11-03T09:12:00Z"},
             {"start": "2026-11-03T09:20:00Z", "end": "2026-11-03T09:30:00Z"}, {"start": "2026-11-03T10:05:00Z", "end": "2026-11-03T10:06:00Z"}],
            self.intervals(main))

    def test_a_subagent_resumed_after_it_finished_does_not_count_the_wait(self):
        # Regola 3: il subagente finisce alle 09:10 e viene ripreso alle 09:25; l'attesa fra le due non è lavoro.
        main = self.session_file([human("09:00"), work("09:02")])
        finished ={"type": "assistant", "timestamp": at("09:10"), "sessionId": SESSION, "message": {"stop_reason": "end_turn"}}
        resumed = {"type": "user", "timestamp": at("09:25"), "sessionId": SESSION, "message": {"content": "riprendi"}}
        self.write(self.project / SESSION / "subagents" / "agent-f6.jsonl", [work("09:02", kind="user"), finished, resumed, work("09:28")])

        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:10:00Z"}, {"start": "2026-11-03T09:25:00Z", "end": "2026-11-03T09:28:00Z"}],
            self.intervals(main))

    def test_the_default_silence_threshold_is_fifteen_minutes(self):
        # Regola 4: con la soglia predefinita un silenzio di 16 minuti dentro un turno chiude l'intervallo.
        self.assertEqual(15, ore_macchina.parse_arguments([]).pause)
        main = self.session_file([human("09:00"), work("09:05"), work("09:21"), work("09:25")])
        session = ore_macchina.collect_session(main, timedelta(minutes=ore_macchina.parse_arguments([]).pause))
        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:05:00Z"}, {"start": "2026-11-03T09:21:00Z", "end": "2026-11-03T09:25:00Z"}],
            ore_macchina.to_payload(session)["intervals"])

    def test_sessions_far_above_the_dense_activity_are_flagged(self):
        # Regola 6: eventi ogni 10 minuti per un'ora contano 60 minuti, ma l'attività fitta (salti fino a 2 minuti) è zero.
        sparse = self.session_file([human("09:00")] + [work(f"09:{minute:02d}") for minute in range(10, 60, 10)] + [work("10:00")])
        dense = self.session_file([human("09:00", session=OTHER)] + [work(f"09:{minute:02d}", session=OTHER) for minute in range(1, 60)],
                                  session=OTHER)
        flagged = ore_macchina.collect_session(sparse, PAUSE)
        normal = ore_macchina.collect_session(dense, PAUSE)

        self.assertTrue(ore_macchina.is_suspicious(flagged))
        self.assertFalse(ore_macchina.is_suspicious(normal))
        output = io.StringIO()
        with redirect_stdout(output):
            ore_macchina.print_suspicious([flagged, normal], 7, datetime(2026, 11, 5, tzinfo=timezone.utc))
        self.assertIn("Sessioni da controllare", output.getvalue())
        self.assertIn(SESSION[:8], output.getvalue())
        self.assertNotIn(OTHER[:8], output.getvalue())
        with redirect_stdout(io.StringIO()) as later:
            ore_macchina.print_suspicious([flagged], 7, datetime(2026, 11, 20, tzinfo=timezone.utc))
        self.assertEqual("", later.getvalue())

    def test_a_subagent_working_while_the_user_is_away_is_counted(self):
        main = self.session_file([human("09:00"), work("09:05"), human("10:00"), work("10:01")])
        self.write(self.project / SESSION / "subagents" / "agent-b2.jsonl", [work("09:20", kind="user"), work("09:25")])

        # Principale e subagente fanno intervalli propri: il buco 09:05-09:20, in cui nessuno lavora, non conta.
        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:05:00Z"}, {"start": "2026-11-03T09:20:00Z", "end": "2026-11-03T09:25:00Z"},
             {"start": "2026-11-03T10:00:00Z", "end": "2026-11-03T10:01:00Z"}],
            self.intervals(main))

    def test_the_session_title_is_the_last_name_given_and_is_sent_only_when_present(self):
        def title(text, session=SESSION):
            return {"type": "custom-title", "sessionId": session, "customTitle": text}

        main = self.session_file([title("scratch-0001"), human("09:00"), work("09:10"), title(" sito-prova.example "),
                                  title("Altra sessione", session=OTHER)])
        self.assertEqual("sito-prova.example", ore_macchina.to_payload(ore_macchina.collect_session(main, PAUSE))["title"])

        untitled = self.session_file([human("09:00", session=OTHER), work("09:10", session=OTHER)], session=OTHER)
        self.assertNotIn("title", ore_macchina.to_payload(ore_macchina.collect_session(untitled, PAUSE)))

    def test_suspicious_sessions_are_limited_to_the_project_folder(self):
        sparse = self.session_file([human("09:00")] + [work(f"09:{minute:02d}") for minute in range(10, 60, 10)] + [work("10:00")])
        session = ore_macchina.collect_session(sparse, PAUSE)
        now = datetime(2026, 11, 5, tzinfo=timezone.utc)
        for folder, shown in [("D:\\Progetti\\Prova\\", True), (r"d:\progetti\prova\src", True), (r"d:\Progetti\ProvaAltra", False), (None, True)]:
            with self.subTest(folder=folder), redirect_stdout(io.StringIO()) as output:
                ore_macchina.print_suspicious([session], 7, now, folder)
                self.assertEqual(shown, SESSION[:8] in output.getvalue())

    def test_rows_copied_from_another_session_are_ignored(self):
        # Una sessione ripresa ricopia le righe di quella da cui nasce, con il codice originale.
        main = self.session_file([human("08:00", session=OTHER), work("08:30", session=OTHER), human("09:00"), work("09:10")])
        self.write(self.project / SESSION / "subagents" / "agent-c3.jsonl", [work("08:10", session=OTHER), work("08:20", session=OTHER)])

        self.assertEqual([{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:10:00Z"}], self.intervals(main))

    def test_slash_commands_open_a_turn_and_subsecond_intervals_are_dropped(self):
        command = {"type": "user", "timestamp": at("09:30"), "sessionId": SESSION, "cwd": r"d:\Progetti\Prova",
                   "message": {"content": "<command-name>/model</command-name>"}}
        # Il turno delle 10 dura quattro decimi di secondo: al secondo diventa vuoto e non si invia.
        short = dict(work("10:00:00"), timestamp="2026-11-03T10:00:00.900Z")
        main = self.session_file([human("09:00"), work("09:10"), command, work("09:31"), human("10:00:00"), short])

        self.assertEqual(
            [{"start": "2026-11-03T09:00:00Z", "end": "2026-11-03T09:10:00Z"}, {"start": "2026-11-03T09:30:00Z", "end": "2026-11-03T09:31:00Z"}],
            self.intervals(main))

    def test_a_session_without_work_or_folder_is_skipped(self):
        self.assertIsNone(ore_macchina.collect_session(self.session_file([human("09:00")]), PAUSE))
        no_folder = [{"type": "user", "timestamp": at("09:00"), "sessionId": OTHER, "origin": {"kind": "human"}},
                     {"type": "assistant", "timestamp": at("09:05"), "sessionId": OTHER}]
        self.assertIsNone(ore_macchina.collect_session(self.session_file(no_folder, session=OTHER), PAUSE))

    def test_only_recent_session_files_are_read(self):
        recent = self.session_file([human("09:00"), work("09:10")])
        old = self.session_file([human("09:00", session=OTHER), work("09:10", session=OTHER)], session=OTHER)
        self.write(self.project / SESSION / "subagents" / "agent-d4.jsonl", [work("09:05")])
        now = time.time()
        os.utime(old, (now - 40 * 86400, now - 40 * 86400))

        self.assertEqual([recent], ore_macchina.find_session_files(self.root, 30, now))

    def test_a_file_that_disappears_is_skipped_with_a_warning(self):
        present = self.session_file([human("09:00"), work("09:10")])
        missing = self.project / f"{OTHER}.jsonl"
        output = io.StringIO()
        with mock.patch.object(ore_macchina, "find_session_files", return_value=[missing, present]), redirect_stdout(output):
            code = ore_macchina.main(["--transcripts", str(self.root), "--dry-run"])

        self.assertEqual(0, code)
        self.assertIn(f"sessione {OTHER} saltata", output.getvalue())
        self.assertIn("con ore macchina: 1", output.getvalue())


class FakeService(BaseHTTPRequestHandler):
    """Servizio finto: il comportamento lo sceglie il campo «mode» del server, le richieste ricevute finiscono in «calls»."""

    def log_message(self, *arguments):
        pass

    def answer(self, status, body, declared_length=None):
        data = body.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(declared_length if declared_length is not None else len(data)))
        self.end_headers()
        self.wfile.write(data)
        self.close_connection = True

    def do_POST(self):
        payload = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        ids = [session["sessionId"] for session in payload["sessions"]]
        self.server.calls.append(ids)
        mode = self.server.mode
        if mode == "non-json":
            self.answer(200, "<html>proxy</html>")
        elif mode == "senza-chiavi":
            self.answer(200, json.dumps({"ok": True}))
        elif mode == "interrotta":
            self.answer(200, '{"sessions": 1', declared_length=500)
        elif "b" in ids:
            self.answer(400, json.dumps({"message": "intervallo rovesciato"}))
        else:
            self.answer(200, json.dumps({"sessions": len(ids), "intervals": len(ids)}))

    def do_GET(self):
        # La lingua si chiede a parte: «gets» tiene solo le richieste delle segnalazioni.
        if self.path == "/api/settings":
            self.server.settings_calls += 1
            self.answer(200, json.dumps({"language": self.server.language, "country": "IT"}))
            return
        self.server.gets.append(self.path)
        if self.path.startswith("/api/machine-hours/unmatched-folders"):
            self.answer(200, json.dumps(self.server.folders))
        else:
            self.answer(200, json.dumps({"lines": []}))


class SendingTests(unittest.TestCase):
    """Invio a un servizio finto: gruppi rifiutati, risposte inutilizzabili, servizio irraggiungibile, prova senza invio."""

    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.root = Path(self.folder.name)
        project = self.root / "d--Progetti-Prova"
        project.mkdir()
        # Il servizio finto rifiuta ogni richiesta che contiene la sessione «b».
        for name in ["a", "b", "c", "d", "e"]:
            rows = [human("09:00", session=name), work("09:10", session=name)]
            (project / f"{name}.jsonl").write_text("\n".join(json.dumps(row) for row in rows), encoding="utf-8")
        self.server = ThreadingHTTPServer(("127.0.0.1", 0), FakeService)
        self.server.mode = "normale"
        self.server.calls = []
        self.server.gets = []
        self.server.folders = []
        self.server.language = "it"
        self.server.settings_calls = 0
        self.thread = threading.Thread(target=self.server.serve_forever, daemon=True)
        self.thread.start()
        self.address = f"http://127.0.0.1:{self.server.server_address[1]}"

    def tearDown(self):
        self.server.shutdown()
        self.server.server_close()
        self.thread.join()
        self.folder.cleanup()

    def run_main(self, *extra):
        output = io.StringIO()
        with redirect_stdout(output):
            code = ore_macchina.main(["--transcripts", str(self.root), "--days", "36500", *extra])
        return code, output.getvalue()

    def test_a_refused_group_is_resent_one_by_one_and_the_next_groups_still_go(self):
        with mock.patch.object(ore_macchina, "SESSIONS_PER_REQUEST", 2):
            code, output = self.run_main("--indirizzo", self.address)

        self.assertEqual(1, code)
        self.assertIn("Registrate 4 sessioni", output)
        self.assertIn("Sessione b rifiutata dal servizio: 400 intervallo rovesciato", output)
        self.assertNotIn("Giorni scoperti", output)
        self.assertEqual([["a", "b"], ["a"], ["b"], ["c", "d"], ["e"]], self.server.calls)

    def test_notices_are_limited_to_the_project_folder_unless_all_are_asked(self):
        # Si registrano tutte le sessioni, ma le segnalazioni chieste al servizio portano la cartella del progetto.
        # Qui le opzioni italiane di prima, accettate come alias; più sotto quelle inglesi.
        self.run_main("--indirizzo", self.address, "--cartella", r"d:\Progetti\Prova")
        self.assertEqual({"a", "b", "c", "d", "e"}, {session for ids in self.server.calls for session in ids})
        self.assertTrue(self.server.gets)
        self.assertTrue(all("folder=d%3A%5CProgetti%5CProva" in path for path in self.server.gets))

        self.server.gets = []
        with mock.patch.object(ore_macchina.os, "getcwd", return_value=r"d:\Altro"):
            self.run_main("--url", self.address)
        self.assertTrue(all("folder=d%3A%5CAltro" in path for path in self.server.gets))

        self.server.gets = []
        self.run_main("--url", self.address, "--tutte")
        self.assertTrue(self.server.gets)
        self.assertFalse(any("folder=" in path for path in self.server.gets))

        self.server.gets = []
        self.run_main("--url", self.address, "--all")
        self.assertTrue(self.server.gets)
        self.assertFalse(any("folder=" in path for path in self.server.gets))

    def test_temporary_folders_used_on_several_days_are_reported_with_their_sessions(self):
        self.server.folders = [
            {"folder": "C:\\scratch-workspaces\\a", "firstDate": "2026-11-17", "lastDate": "2026-11-19", "seconds": 5400, "temporary": True,
             "anomaly": True, "titles": ["sito-prova.example"]},
            {"folder": "C:\\Temp\\b", "firstDate": "2026-11-20", "lastDate": "2026-11-20", "seconds": 60, "temporary": True, "anomaly": False},
            {"folder": "D:\\vecchio-servizio", "firstDate": "2026-11-01", "lastDate": "2026-11-02", "seconds": 60},
        ]
        code, output = self.run_main("--url", self.address)

        self.assertIn("Cartelle temporanee usate in più giorni", output)
        self.assertIn("2026-11-17 – 2026-11-19", output)
        self.assertIn("sessione «sito-prova.example»", output)
        self.assertNotIn("Temp\\b", output)
        self.assertNotIn("vecchio-servizio", output)

        self.server.folders = []
        code, output = self.run_main("--url", self.address)
        self.assertNotIn("Cartelle temporanee", output)

    def test_unusable_answers_are_reported_as_an_unusable_service(self):
        for mode in ["non-json", "senza-chiavi", "interrotta"]:
            with self.subTest(mode=mode):
                self.server.mode = mode
                code, output = self.run_main("--url", self.address)
                self.assertEqual(0, code)
                self.assertIn("non raggiungibile o non utilizzabile", output)
                self.assertNotIn("Traceback", output)

    def test_dry_run_prints_and_an_unreachable_service_is_not_an_error(self):
        code, output = self.run_main("--dry-run", "--url", "http://127.0.0.1:9")
        self.assertEqual(0, code)
        self.assertIn("con ore macchina: 5", output)
        self.assertIn("nulla è stato inviato", output)
        self.assertEqual([], self.server.calls)

        code, output = self.run_main("--url", "http://127.0.0.1:9")
        self.assertEqual(0, code)
        self.assertIn("Servizio Oroclocco non raggiungibile", output)

    def test_the_language_comes_from_the_service_unless_the_variable_forces_it(self):
        self.addCleanup(ore_macchina.use_language, "it")
        self.server.language = "en"
        code, output = self.run_main("--url", self.address)
        self.assertEqual(1, code)
        self.assertIn("Recorded 4 sessions (4 intervals)", output)
        self.assertIn("Session b refused by the service: 400 intervallo rovesciato", output)
        self.assertEqual(1, self.server.settings_calls)

        # La variabile vince sul servizio, che allora non si interroga.
        with mock.patch.dict(os.environ, {ore_macchina.LANGUAGE_VARIABLE: "it"}):
            code, output = self.run_main("--url", self.address)
        self.assertIn("Registrate 4 sessioni (4 intervalli)", output)
        self.assertEqual(1, self.server.settings_calls)

        # Una lingua del servizio senza file nello script diventa l'inglese.
        self.server.language = "xx"
        code, output = self.run_main("--url", self.address)
        self.assertIn("Recorded 4 sessions", output)

    def test_english_is_chosen_with_the_variable_also_in_a_dry_run(self):
        self.addCleanup(ore_macchina.use_language, "it")
        with mock.patch.dict(os.environ, {ore_macchina.LANGUAGE_VARIABLE: "en-GB"}):
            code, output = self.run_main("--dry-run")
        self.assertEqual(0, code)
        self.assertIn("Sessions read: 5; with machine hours: 5; total time: 0 h 50 min.", output)
        self.assertIn("Dry run: nothing was sent.", output)
        self.assertEqual(0, self.server.settings_calls)

    def test_an_unreachable_service_leaves_the_system_language(self):
        self.addCleanup(ore_macchina.use_language, "it")
        with mock.patch.object(ore_macchina, "system_language", return_value="de"):
            code, output = self.run_main("--url", "http://127.0.0.1:9")
        self.assertEqual(0, code)
        self.assertIn("Oroclocco service unreachable or unusable at http://127.0.0.1:9", output)


class LanguageTests(unittest.TestCase):
    """Testi nelle lingue: italiano identico a prima, file delle lingue allineati, opzioni e lingua del sistema."""

    def tearDown(self):
        ore_macchina.use_language("it")

    def test_italian_messages_are_the_same_as_before(self):
        # A destra i testi come li scriveva lo script prima delle lingue: chi legge l'uscita dello script cerca «Registrate …» e
        # «Servizio Oroclocco non raggiungibile …», e nessuna riga italiana deve cambiare.
        ore_macchina.use_language("it")
        text = ore_macchina.text
        url, error, first, duration, dense = "http://127.0.0.1:5198", "timed out", "2026-11-03 10:00", "2 h 05 min", "0 h 10 min"
        # Fuori dalle graffe: prima di Python 3.12 un'espressione di una f-string non può contenere la barra rovescia.
        folder, temporary = r"d:\P", r"C:\a"
        cases = [
            (text("recorded", sessions=4, intervals=9, url=url), f"Registrate {4} sessioni ({9} intervalli) su {url}."),
            (text("unreachable", url=url, error=error),
             f"Servizio Oroclocco non raggiungibile o non utilizzabile su {url} ({error}): "
             "ore macchina non registrate, le recupera il prossimo giro."),
            (text("refused", session="b", message="400 x"), f"Sessione {'b'} rifiutata dal servizio: {'400 x'}"),
            (text("notices_refused", error=error),
             f"Il servizio Oroclocco ha rifiutato la richiesta dei giorni scoperti o delle cartelle: {error}"),
            (text("transcripts_missing", folder=Path("x")), f"Cartella delle trascrizioni non trovata: {Path('x')}"),
            (text("unreadable_transcript", session="abc", error="No such file"),
             f"Avviso: trascrizione non leggibile, sessione {'abc'} saltata ({'No such file'})."),
            (text("summary", files=7, sessions=5, total=duration),
             f"Sessioni lette: {7}; con ore macchina: {5}; tempo in tutto: {duration}."),
            (text("dry_run_line", first=first, duration=duration, intervals=3, session="abcd1234", folder=folder, branch="main",
                  flag=text("dry_run_flag")),
             f"  {first}  {duration:>12}  {3:>3} intervalli  {'abcd1234'}  {folder}  [{'main'}]{'  da controllare'}"),
            (text("dry_run_done"), "Prova: nulla è stato inviato."),
            (text("uncovered_title", first="2026-11-01", last="2026-11-07"),
             f"Giorni scoperti dal {'2026-11-01'} al {'2026-11-07'} (ore macchina, nessuna ora uomo):"),
            (text("uncovered_line", day="2026-11-03", project="Prova", duration=duration), f"  {'2026-11-03'}  {'Prova'}  {duration}"),
            (text("anomalies_title"),
             "Cartelle temporanee usate in più giorni (stanno diventando progetti: spostare il lavoro in una cartella vera):"),
            (text("anomalies_line", first="2026-11-17", last="2026-11-19", duration=duration,
                  sessions=text("anomalies_session_title", title="t"), folder=temporary),
             f"  {'2026-11-17'} – {'2026-11-19'}  {duration}  sessione {'«t»'}  {temporary}"),
            (text("untitled"), "senza titolo"),
            (text("suspicious_title", days=7),
             f"Sessioni da controllare degli ultimi {7} giorni (misura molto sopra l'attività fitta: forse un'attesa non riconosciuta):"),
            (text("suspicious_line", first=first, duration=duration, dense=dense, title=text("suspicious_session_title", title="t"),
                  session="abcd1234", folder=folder),
             f"  {first}  {duration} (attività fitta {dense})  {'«t»  '}{'abcd1234'}  {folder}"),
            (ore_macchina.duration_text(7500), f"{125 // 60} h {125 % 60:02d} min"),
            (text("error_not_json"), "risposta non in formato JSON"),
            (text("error_no_counts"), "risposta senza i conteggi attesi"),
            (text("error_no_lines"), "confronto senza le righe attese"),
            (text("error_no_folders"), "cartelle senza i campi attesi"),
        ]
        for actual, expected in cases:
            with self.subTest(expected=expected):
                self.assertEqual(expected, actual)

    def test_every_language_file_has_the_keys_and_placeholders_of_the_italian_one(self):
        def placeholders(template):
            return sorted(name for _, name, _, _ in string.Formatter().parse(template) if name is not None)

        italian = ore_macchina.catalog_of("it")
        files = sorted(ore_macchina.LOCALES_FOLDER.glob("*.json"))
        self.assertIn("en", [path.stem for path in files])
        for path in files:
            with self.subTest(language=path.stem):
                catalog = json.loads(path.read_text(encoding="utf-8"))
                self.assertEqual(set(italian), set(catalog))
                for key, template in italian.items():
                    self.assertEqual(placeholders(template), placeholders(catalog[key]), key)

    def test_english_and_italian_option_names_fill_the_same_fields(self):
        english = ore_macchina.parse_arguments(["--url", "http://a", "--days", "5", "--report-days", "3", "--pause", "4",
                                                "--transcripts", "t", "--folder", "c", "--all"])
        italian = ore_macchina.parse_arguments(["--indirizzo", "http://a", "--giorni", "5", "--scoperti", "3", "--pausa", "4",
                                                "--trascrizioni", "t", "--cartella", "c", "--tutte"])
        self.assertEqual(vars(english), vars(italian))
        self.assertEqual(("http://a", 5.0, 3, 4.0, "t", "c", True, False),
                         (italian.url, italian.days, italian.report_days, italian.pause, italian.transcripts, italian.folder,
                          italian.all, italian.dry_run))
        defaults = ore_macchina.parse_arguments([])
        self.assertEqual((ore_macchina.DEFAULT_ADDRESS, 30, 7, None, False), (defaults.url, defaults.days, defaults.report_days,
                                                                             defaults.folder, defaults.all))

    def test_the_help_shows_only_the_english_option_names_in_both_languages(self):
        for language, description in [("it", "Registra in Oroclocco"), ("en", "Records in Oroclocco")]:
            with self.subTest(language=language), redirect_stdout(io.StringIO()) as output:
                ore_macchina.use_language(language)
                with self.assertRaises(SystemExit):
                    ore_macchina.parse_arguments(["--help"])
                self.assertIn(description, output.getvalue())
                for name, alias in ore_macchina.ITALIAN_ALIASES.items():
                    self.assertIn(name, output.getvalue())
                    self.assertNotIn(alias, output.getvalue())

    def test_the_system_language_is_read_from_windows_and_posix_names(self):
        cases = [(("Italian_Italy", "1252"), "it"), (("it_IT", "UTF-8"), "it"), (("English_United States", "1252"), "en"),
                 (("en_GB", "UTF-8"), "en"), (("French_France", "1252"), "fr"), ((None, None), ""), (("C", "UTF-8"), "")]
        for value, expected in cases:
            with self.subTest(value=value), mock.patch.object(ore_macchina.locale, "getlocale", return_value=value):
                self.assertEqual(expected, REAL_SYSTEM_LANGUAGE())
        # Lingua del sistema senza file nello script: inglese.
        with mock.patch.object(ore_macchina, "system_language", return_value="fr"):
            self.assertEqual("en", ore_macchina.choose_language())


if __name__ == "__main__":
    unittest.main()
