# Ore macchina di Oroclocco: misura il tempo lavorato da Claude (le sessioni di Claude Code su questo PC) leggendo le
# trascrizioni in ~/.claude/projects/<cartella>/*.jsonl, subagenti compresi, e lo registra nel servizio Oroclocco.
# È l'unico pezzo che conosce il formato delle trascrizioni: al servizio arrivano blocchi neutri (codice della sessione,
# cartella di lavoro, ramo git, intervalli in UTC, versione dello script), mai il testo dei messaggi.
#
# Definizione (versione 3 della misura): l'ora macchina è
# l'unione degli intervalli in cui la macchina lavora davvero, modello principale e subagenti insieme. Restano fuori:
# l'attesa dell'utente (fino a un suo messaggio o a una sua risposta a una richiesta di permesso), l'attesa di un compito in
# background, di un risveglio programmato o del messaggio di un'altra sessione dopo la fine del turno, l'attesa di un
# subagente che viene ripreso, e ogni silenzio oltre 15 minuti.
#
# A ogni giro rilegge tutte le sessioni modificate negli ultimi giorni (30 di norma, quanto Claude Code conserva le
# trascrizioni) e le invia tutte: il servizio sostituisce gli intervalli di ogni sessione, quindi ripetere non crea doppioni
# e un giro recupera le sessioni mai inviate. Servizio irraggiungibile o non utilizzabile: lo dice ed esce con 0, il giro
# dopo recupera. Una sessione rifiutata dal servizio non ferma le altre; l'uscita è 1 se almeno una è stata rifiutata.
#
# Uso (Python 3.10 o successivo, solo libreria standard):
#   python -I strumenti/ore-macchina/ore_macchina.py [--url http://127.0.0.1:5198] [--days 30] [--dry-run]
#                                                    [--report-days 7] [--pause 15] [--transcripts <cartella>]
#                                                    [--folder <cartella del progetto> | --all]
# I nomi italiani di prima (--indirizzo, --giorni, --scoperti, --pausa, --trascrizioni, --cartella, --tutte) restano
# accettati e non compaiono nell'aiuto: li usano le chiamate scritte prima del passaggio all'inglese.
# Registra sempre tutte le sessioni; le segnalazioni (giorni scoperti, cartelle temporanee, sessioni da controllare)
# riguardano solo il progetto della cartella da cui parte, salvo --all.
#
# Lingua dei messaggi: i testi stanno in locales/<lingua>.json (una lingua nuova = un file copiato da en.json). La lingua
# è quella della variabile OROCLOCCO_LANGUAGE se c'è; altrimenti quella salvata nel servizio (GET /api/settings) quando lo
# script lo chiama; con --dry-run o con il servizio irraggiungibile quella del sistema. Una lingua senza file diventa
# l'inglese. I campi JSON inviati al servizio non dipendono dalla lingua.
# Guida: docs/ore-macchina.md.
import argparse
import http.client
import json
import locale
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from collections import Counter
from datetime import date, datetime, timedelta, timezone
from pathlib import Path

# Versione della misura, salvata su ogni sessione. 2: righe di contesto prima di un messaggio dell'utente escluse e messaggi
# dell'utente senza «origin» riconosciuti da «turnOrigin». 3: «turnOrigin» letto anche come testo,
# attese di compiti in background, risvegli, altre sessioni, permessi e subagenti ripresi escluse, soglia 15 minuti.
SCRIPT_VERSION = "3"
DEFAULT_ADDRESS = "http://127.0.0.1:5198"
DEFAULT_PAUSE_MINUTES = 15
SESSIONS_PER_REQUEST = 50
REQUEST_TIMEOUT_SECONDS = 60
# La lettura della lingua precede l'invio: con il servizio spento non deve aggiungere un minuto di attesa.
SETTINGS_TIMEOUT_SECONDS = 10

# Testi dei messaggi, un file JSON per lingua. Senza main (per esempio nelle prove) vale l'italiano, come prima.
LOCALES_FOLDER = Path(__file__).resolve().parent / "locales"
FALLBACK_LANGUAGE = "en"
LANGUAGE_VARIABLE = "OROCLOCCO_LANGUAGE"
_catalogs = {}
_language = "it"

# Controllo della misura: l'«attività fitta» conta solo i tratti fra eventi distanti al più 2 minuti, ed è un limite
# inferiore che non dipende dalle regole sui turni. Una sessione la cui misura lo supera di oltre 30 minuti e di oltre la
# metà ha probabilmente un'attesa che le regole non riconoscono, e si segnala da controllare.
DENSE_GAP = timedelta(minutes=2)
SUSPICIOUS_EXTRA_SECONDS = 1800
SUSPICIOUS_RATIO = 1.5

# Solo le righe della conversazione segnano attività. Le altre righe con un istante (code dei messaggi, collegamenti alle
# pull request, istantanee dei file) si scrivono anche mentre la macchina aspetta l'utente e allungherebbero il lavoro.
ACTIVITY_TYPES = {"user", "assistant", "attachment", "system"}

# Tipi di evento della sessione: messaggio dell'utente che apre un turno, lavoro vero della macchina, riga di contesto.
HUMAN = "umano"
WORK = "lavoro"
CONTEXT = "contesto"

# Origini di un turno che vengono da fuori: l'utente, oppure un programma che invia il messaggio (claude -p, l'SDK).
EXTERNAL_TURN_ORIGINS = {"human", "sdk"}
# Origini di un turno riaperto dalla macchina: notifica di un compito in background, messaggio di un'altra sessione,
# risveglio programmato (/loop, compiti a orario), sistema. Dopo la fine del turno chiudono l'attesa come un messaggio.
MACHINE_TURN_ORIGINS = {"task-notification", "task_notification", "peer", "scheduled", "system"}
# Strumenti che per natura aspettano una risposta dell'utente: la loro durata non è mai lavoro.
ASKING_TOOLS = {"AskUserQuestion", "ExitPlanMode"}


def catalog_of(code):
    """Testi di una lingua, letti una volta sola da locales/<codice>.json."""
    if code not in _catalogs:
        with open(LOCALES_FOLDER / f"{code}.json", encoding="utf-8") as handle:
            _catalogs[code] = json.load(handle)
    return _catalogs[code]


def text(key, **values):
    """Messaggio «key» nella lingua in uso, con i segnaposto riempiti da «values» (str.format).

    Una chiave che manca nel file della lingua (traduzione incompleta) si prende dall'inglese.
    """
    template = catalog_of(_language).get(key)
    if not isinstance(template, str):
        template = catalog_of(FALLBACK_LANGUAGE)[key]
    return template.format(**values)


def use_language(code):
    """Sceglie la lingua dei messaggi successivi; «code» deve avere il suo file in locales/."""
    global _language
    _language = code


def language_code(value):
    """Codice di lingua da un valore come «it», «en-GB» o «en_GB»: le lettere prima del trattino, se in locales/ c'è il
    file di quella lingua; altrimenti None."""
    if not isinstance(value, str):
        return None
    code = value.strip().replace("-", "_").split("_")[0].lower()
    return code if code.isalpha() and (LOCALES_FOLDER / f"{code}.json").is_file() else None


def system_language():
    """Lingua del sistema dalle impostazioni locali, come codice di due o tre lettere («it»); "" se non si riconosce.

    Windows dà nomi come «Italian_Italy», che locale.normalize traduce solo dal nome della lingua («Italian» → it_IT);
    gli altri sistemi danno già «it_IT».
    """
    try:
        name = locale.getlocale()[0] or ""
    except ValueError:
        return ""
    for candidate in (name, name.split("_")[0]):
        code = locale.normalize(candidate).split(".")[0].split("_")[0]
        if 2 <= len(code) <= 3 and code.isalpha() and code.islower():
            return code
    return ""


def forced_language():
    """Valore della variabile OROCLOCCO_LANGUAGE, che vince su servizio e sistema; "" se non c'è."""
    return os.environ.get(LANGUAGE_VARIABLE, "").strip()


def choose_language(service_language=None):
    """Lingua dei messaggi: OROCLOCCO_LANGUAGE, poi quella del servizio se data, poi quella del sistema.

    La prima fonte presente decide; se la sua lingua non ha un file in locales/ si usa l'inglese.
    """
    for source in (forced_language(), service_language, system_language()):
        if source:
            return language_code(source) or FALLBACK_LANGUAGE
    return FALLBACK_LANGUAGE


def parse_time(value):
    """Legge un istante ISO delle trascrizioni (UTC con «Z»); None se manca o non è leggibile."""
    if not isinstance(value, str):
        return None
    try:
        instant = datetime.fromisoformat(value.replace("Z", "+00:00"))
    except ValueError:
        return None
    return instant if instant.tzinfo else instant.replace(tzinfo=timezone.utc)


def read_rows(path):
    """Legge un file .jsonl riga per riga, saltando le righe che non sono oggetti JSON leggibili."""
    with open(path, encoding="utf-8", errors="replace") as handle:
        for line in handle:
            try:
                row = json.loads(line)
            except json.JSONDecodeError:
                continue
            if isinstance(row, dict):
                yield row


def kind_of(value):
    """Campo «kind» di un oggetto come origin o turnOrigin; None se manca."""
    return value.get("kind") if isinstance(value, dict) else None


def turn_origin(row):
    """Origine della riga se è un messaggio che apre (o riapre) un turno: «human», «sdk», un'origine della macchina, o None.

    Forme riconosciute: riga «user» senza
    risultato di uno strumento, con origin.kind «human» (o «plugin» con asUser, un testo scritto dall'utente in una mod) o
    un'origine della macchina. Senza origin vale turnOrigin, che le versioni recenti scrivono come testo («human») e le
    precedenti come oggetto ({"kind": "human"}); «sdk» è un messaggio inviato da un programma come claude -p. Vale anche un
    comando con barra (<command-name>). Le righe isMeta sono contesto, salvo i messaggi di altre sessioni (origin «peer») e
    i risvegli programmati (turnOrigin «scheduled»), che arrivano proprio così. Un messaggio scritto a turno in corso arriva
    invece come allegato «queued_command» e non apre un turno.
    """
    if row.get("type") != "user" or "toolUseResult" in row:
        return None
    origin = row.get("origin")
    if isinstance(origin, dict):
        kind = origin.get("kind")
        if kind == "peer":
            return "peer"
        if row.get("isMeta"):
            return None
        if kind == "plugin" and origin.get("asUser") is True:
            return "human"
        return kind if kind in EXTERNAL_TURN_ORIGINS | MACHINE_TURN_ORIGINS else None
    turn = row.get("turnOrigin")
    kind = kind_of(turn) if isinstance(turn, dict) else turn
    if row.get("isMeta"):
        return kind if kind in MACHINE_TURN_ORIGINS else None
    if kind in EXTERNAL_TURN_ORIGINS | MACHINE_TURN_ORIGINS:
        return kind
    message = row.get("message")
    content = message.get("content") if isinstance(message, dict) else None
    return "human" if isinstance(content, str) and "<command-name>" in content else None


def event_kind(row):
    """Tipo di una riga del file principale che non apre un turno: lavoro vero o contesto.

    Lavoro vero: le risposte del modello, i risultati degli strumenti, la fine del turno con gli hook (stop_hook_summary).
    Contesto: allegati, altre righe di sistema, promemoria, uscite dei comandi locali. Il contesto si scrive anche subito
    prima di un messaggio dell'utente (uscita dell'hook che stampa l'orario, file aperto nell'editor, promemoria dei token),
    quindi conta solo se dopo arriva lavoro vero.
    """
    kind = row.get("type")
    if kind == "assistant" or (kind == "user" and "toolUseResult" in row):
        return WORK
    if kind == "system" and row.get("subtype") == "stop_hook_summary":
        return WORK
    return CONTEXT


def content_items(row):
    """Elementi del contenuto del messaggio di una riga (chiamate e risultati degli strumenti), solo quelli in forma di oggetto."""
    message = row.get("message")
    content = message.get("content") if isinstance(message, dict) else None
    return [item for item in content if isinstance(item, dict)] if isinstance(content, list) else []


def track_waits(row, instant, pending, spans):
    """Segue le chiamate degli strumenti e aggiunge a «spans» le attese dell'utente dentro una chiamata, come (inizio, fine).

    È attesa dell'utente il tempo fra la chiamata e il risultato quando il permesso l'ha dato o negato lui a una richiesta
    (permissionDecision.source «user_temporary», «user_reject» e simili; non «user_permanent», che è una regola salvata e
    non chiede nulla) o quando lo strumento stesso aspetta una sua risposta (ASKING_TOOLS). «pending» tiene le chiamate
    senza risultato: identificativo → (istante, nome dello strumento).
    """
    if row.get("type") == "assistant":
        for item in content_items(row):
            if item.get("type") == "tool_use":
                pending[item.get("id")] = (instant, item.get("name"))
    elif row.get("type") == "user" and "toolUseResult" in row:
        decision = row.get("permissionDecision")
        source = str(decision.get("source", "")) if isinstance(decision, dict) else ""
        asked = source.startswith("user_") and source != "user_permanent"
        for item in content_items(row):
            if item.get("tool_use_id") in pending:
                start, name = pending.pop(item["tool_use_id"])
                if asked or name in ASKING_TOOLS:
                    spans.append((start, instant))


def main_stream(rows):
    """Eventi e attese dell'utente del file principale di una sessione: ((istante, tipo) ..., (inizio, fine) ...).

    Un turno aperto da fuori (l'utente o un programma) chiude sempre l'intervallo precedente. Un turno riaperto dalla macchina
    (compito in background, altra sessione, risveglio, sistema) lo chiude solo se il turno precedente era finito: l'attesa
    fra la fine e la riapertura non è lavoro; a turno in corso invece è lavoro. Turno finito: risposta del modello con
    stop_reason «end_turn» o riga stop_hook_summary.
    """
    events, spans, pending = [], [], {}
    finished = True
    for row in rows:
        instant = parse_time(row.get("timestamp"))
        if instant is None:
            continue
        track_waits(row, instant, pending, spans)
        if row.get("type") not in ACTIVITY_TYPES:
            continue
        origin = turn_origin(row)
        if origin in EXTERNAL_TURN_ORIGINS or (origin in MACHINE_TURN_ORIGINS and finished):
            events.append((instant, HUMAN))
            finished = False
            continue
        events.append((instant, WORK if origin else event_kind(row)))
        message = row.get("message")
        if row.get("type") == "assistant":
            finished = isinstance(message, dict) and message.get("stop_reason") == "end_turn"
        elif row.get("type") == "system" and row.get("subtype") == "stop_hook_summary":
            finished = True
    return events, spans


def subagent_stream(rows):
    """Eventi e attese dell'utente del file di un subagente: tutto lavoro, salvo il messaggio che lo riprende dopo che aveva
    finito (SendMessage), che chiude l'intervallo come un messaggio dell'utente: l'attesa fra la fine e la ripresa non è lavoro.
    """
    events, spans, pending = [], [], {}
    finished = False
    for row in rows:
        instant = parse_time(row.get("timestamp"))
        if instant is None:
            continue
        track_waits(row, instant, pending, spans)
        if row.get("type") not in ACTIVITY_TYPES:
            continue
        resumes = finished and row.get("type") == "user" and "toolUseResult" not in row
        events.append((instant, HUMAN if resumes else WORK))
        message = row.get("message")
        if row.get("type") == "assistant":
            finished = isinstance(message, dict) and message.get("stop_reason") == "end_turn"
        elif resumes:
            finished = False
    return events, spans


def work_intervals(events, pause):
    """Intervalli di lavoro da una lista di eventi (istante, tipo), anche non ordinata.

    Prima si tolgono le righe di contesto non seguite da lavoro vero prima del prossimo messaggio dell'utente (o della fine):
    sono scritte mentre la macchina aspetta. Poi fra due eventi consecutivi c'è lavoro, salvo due casi che chiudono
    l'intervallo: l'evento successivo è un messaggio dell'utente (la sua attesa resta fuori) oppure il silenzio supera «pause».
    Restituisce coppie (inizio, fine) con durata maggiore di zero, in ordine.
    """
    ordered = sorted(events, key=lambda event: event[0])
    kept = []
    trailing = True
    for instant, kind in reversed(ordered):
        if kind == HUMAN:
            trailing = True
        elif kind == WORK:
            trailing = False
        elif trailing:
            continue
        kept.append((instant, kind))
    kept.reverse()

    result = []
    current = None
    previous = None
    for instant, kind in kept:
        if current is None:
            current = [instant, instant]
        elif kind == HUMAN or instant - previous > pause:
            result.append(current)
            current = [instant, instant]
        else:
            current[1] = instant
        previous = instant
    if current is not None:
        result.append(current)
    return [(start, end) for start, end in result if end > start]


def subtract_spans(intervals, spans):
    """Toglie dagli intervalli i tratti indicati in «spans» (coppie inizio, fine); restituisce i pezzi che restano."""
    result = []
    for start, end in intervals:
        pieces = [(start, end)]
        for cut_start, cut_end in spans:
            remaining = []
            for low, high in pieces:
                if cut_end <= low or cut_start >= high:
                    remaining.append((low, high))
                    continue
                if low < cut_start:
                    remaining.append((low, cut_start))
                if cut_end < high:
                    remaining.append((cut_end, high))
            pieces = remaining
        result.extend(pieces)
    return [(start, end) for start, end in result if end > start]


def merge_intervals(intervals):
    """Unione di intervalli anche sovrapposti: il lavoro in parallelo di principale e subagenti conta una volta sola."""
    merged = []
    for start, end in sorted(intervals):
        if merged and start <= merged[-1][1]:
            merged[-1] = (merged[-1][0], max(merged[-1][1], end))
        else:
            merged.append((start, end))
    return merged


def seconds_of(intervals):
    """Durata complessiva in secondi di una lista di intervalli già uniti."""
    return sum((end - start).total_seconds() for start, end in intervals)


def collect_session(main_path, pause):
    """Legge una sessione: il file principale e quelli dei suoi subagenti, nella cartella <codice>/subagents.

    Contano solo le righe con il sessionId della sessione: una sessione ripresa o divisa ricopia nel suo file le righe di
    quella da cui nasce, con il codice originale, e senza questo filtro le ore si conterebbero due volte. Principale e
    subagenti danno intervalli propri, ciascuno senza le attese dell'utente, poi uniti. La cartella di lavoro è il cwd della
    prima riga della sessione; il ramo è quello più frequente fra le sue righe; il titolo è l'ultimo nome dato alla
    sessione (riga «custom-title», il nome che si vede in Claude Desktop o con /rename), non il testo dei messaggi.
    Restituisce un dizionario con sessionId, folder, gitBranch, title (None se manca), intervals (coppie di datetime) e
    denseSeconds (l'attività fitta, per il controllo della misura), oppure None se nella sessione non c'è nessun intervallo
    o manca la cartella. Un file che non si riesce a leggere solleva OSError: chi chiama salta la sessione intera, perché un
    invio parziale sostituirebbe quello completo.
    """
    session_id = main_path.stem
    found = {"folder": None, "title": None}
    branches = Counter()

    def own_rows(path, main):
        for row in read_rows(path):
            if row.get("sessionId") != session_id:
                continue
            if main:
                if found["folder"] is None and isinstance(row.get("cwd"), str) and row["cwd"]:
                    found["folder"] = row["cwd"]
                if isinstance(row.get("gitBranch"), str) and row["gitBranch"]:
                    branches[row["gitBranch"]] += 1
                if row.get("type") == "custom-title" and isinstance(row.get("customTitle"), str) and row["customTitle"].strip():
                    found["title"] = row["customTitle"].strip()
            yield row

    streams = [main_stream(own_rows(main_path, True))]
    for side_path in sorted((main_path.parent / session_id / "subagents").glob("*.jsonl")):
        streams.append(subagent_stream(own_rows(side_path, False)))
    measured, dense = [], []
    for events, spans in streams:
        measured += subtract_spans(work_intervals(events, pause), spans)
        dense += subtract_spans(work_intervals(events, DENSE_GAP), spans)
    intervals = merge_intervals(measured)
    if not intervals or found["folder"] is None:
        return None
    return {
        "sessionId": session_id,
        "folder": found["folder"],
        "gitBranch": branches.most_common(1)[0][0] if branches else "",
        "title": found["title"],
        "intervals": intervals,
        "denseSeconds": seconds_of(merge_intervals(dense)),
    }


def folder_key(folder):
    """Cartella in forma di confronto, come FolderKey del servizio: barre in avanti, senza barra finale, minuscole."""
    return folder.strip().replace("\\", "/").rstrip("/").lower()


def same_place(folder, other):
    """Vero se le due cartelle sono la stessa o una contiene l'altra: è il «progetto» di una sessione lanciata in «other»."""
    first, second = folder_key(folder), folder_key(other)
    return first == second or first.startswith(second + "/") or second.startswith(first + "/")


def is_suspicious(session):
    """Vero se la misura della sessione supera l'attività fitta di oltre 30 minuti e di oltre la metà (vedi DENSE_GAP)."""
    measured = seconds_of(session["intervals"])
    dense = session["denseSeconds"]
    return measured - dense > SUSPICIOUS_EXTRA_SECONDS and measured > SUSPICIOUS_RATIO * dense


def utc_text(instant):
    """Istante in UTC al secondo, nella forma che il servizio accetta: 2026-11-19T08:30:00Z."""
    return instant.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def to_payload(session):
    """Sessione nella forma dell'API: orari al secondo, scartando gli intervalli che al secondo durano zero. Il titolo
    va solo se c'è: un servizio delle versioni precedenti ignora il campo."""
    intervals = []
    for start, end in session["intervals"]:
        start_text, end_text = utc_text(start), utc_text(end)
        if end_text > start_text:
            intervals.append({"start": start_text, "end": end_text})
    payload = {
        "sessionId": session["sessionId"],
        "folder": session["folder"],
        "gitBranch": session["gitBranch"],
        "intervals": intervals,
        "scriptVersion": SCRIPT_VERSION,
    }
    if session.get("title"):
        payload["title"] = session["title"]
    return payload


def find_session_files(root, days, now):
    """File principali delle sessioni (uno per sessione, <cartella>/<codice>.jsonl) modificati negli ultimi «days» giorni.

    Un file sparito fra l'elenco e la lettura della data si salta.
    """
    limit = now - days * 86400
    found = []
    for path in root.glob("*/*.jsonl"):
        try:
            if path.stat().st_mtime >= limit:
                found.append(path)
        except OSError:
            continue
    return sorted(found)


def duration_text(seconds):
    """Scrive una durata in secondi come «2 h 05 min»."""
    minutes = int(round(seconds / 60))
    return text("duration", hours=minutes // 60, minutes=minutes % 60)


class ServiceUnavailable(Exception):
    """Il servizio non si può usare: rete, indirizzo sbagliato, servizio fermo o risposta incomprensibile."""


class ServiceRefused(Exception):
    """Il servizio ha risposto con un errore: il messaggio è quello del servizio."""


def call_service(address, path, payload=None, timeout=REQUEST_TIMEOUT_SECONDS):
    """Chiama l'API del servizio senza proxy (sta nella rete di casa) e restituisce la risposta JSON.

    La richiesta non porta l'intestazione Origin: il servizio la tratta come un client che non è un browser, come l'MCP.
    Un errore HTTP diventa ServiceRefused; rete, risposta interrotta o non JSON diventano ServiceUnavailable. «timeout»
    in secondi.
    """
    url = address.rstrip("/") + path
    data = None if payload is None else json.dumps(payload).encode("utf-8")
    request = urllib.request.Request(url, data=data, method="GET" if payload is None else "POST",
                                     headers={"Content-Type": "application/json", "Accept": "application/json"})
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        with opener.open(request, timeout=timeout) as response:
            body = response.read()
    except urllib.error.HTTPError as error:
        try:
            answer = error.read().decode("utf-8", errors="replace")
        except (OSError, http.client.HTTPException):
            answer = ""
        finally:
            error.close()
        try:
            message = json.loads(answer).get("message") or answer
        except (ValueError, AttributeError):
            message = answer
        raise ServiceRefused(f"{error.code} {message}".strip()) from error
    except (urllib.error.URLError, OSError, http.client.HTTPException) as error:
        raise ServiceUnavailable(str(getattr(error, "reason", error)) or type(error).__name__) from error
    try:
        return json.loads(body.decode("utf-8"))
    except ValueError as error:
        raise ServiceUnavailable(text("error_not_json")) from error


def service_language(address):
    """Lingua salvata nel servizio (GET /api/settings, campo «language»); None se il servizio non risponde, rifiuta o
    non la dà (per esempio una versione precedente senza impostazioni): allora decide la lingua del sistema."""
    try:
        result = call_service(address, "/api/settings", timeout=SETTINGS_TIMEOUT_SECONDS)
    except (ServiceUnavailable, ServiceRefused):
        return None
    language = result.get("language") if isinstance(result, dict) else None
    return language if isinstance(language, str) and language.strip() else None


def counts_of(result):
    """Legge sessioni e intervalli registrati dalla risposta del servizio; una risposta di forma diversa non è utilizzabile."""
    try:
        return int(result["sessions"]), int(result["intervals"])
    except (KeyError, TypeError, ValueError) as error:
        raise ServiceUnavailable(text("error_no_counts")) from error


def send_sessions(address, payloads):
    """Invia le sessioni a gruppi. Se il servizio rifiuta un gruppo, ne reinvia le sessioni una per una e prosegue.

    Restituisce (sessioni registrate, intervalli registrati, rifiutate), dove rifiutate è un elenco di coppie
    (codice della sessione, messaggio del servizio). ServiceUnavailable ferma l'invio: il giro dopo recupera.
    """
    sessions = intervals = 0
    refused = []
    for index in range(0, len(payloads), SESSIONS_PER_REQUEST):
        group = payloads[index:index + SESSIONS_PER_REQUEST]
        try:
            done = counts_of(call_service(address, "/api/machine-hours/sessions", {"sessions": group}))
        except ServiceRefused as error:
            if len(group) == 1:
                refused.append((group[0]["sessionId"], str(error)))
                continue
            done = (0, 0)
            for payload in group:
                try:
                    one = counts_of(call_service(address, "/api/machine-hours/sessions", {"sessions": [payload]}))
                except ServiceRefused as error:
                    refused.append((payload["sessionId"], str(error)))
                    continue
                done = (done[0] + one[0], done[1] + one[1])
        sessions += done[0]
        intervals += done[1]
    return sessions, intervals, refused


def scope_query(folder):
    """Parametri che limitano le segnalazioni del servizio a una cartella; nessuno se «folder» è None (tutte)."""
    return {} if folder is None else {"folder": folder}


def print_uncovered(address, days, today, folder=None):
    """Stampa i giorni scoperti (ore macchina sopra la soglia del servizio e nessuna ora uomo) degli ultimi «days» giorni.

    Con «folder» solo quelli dei progetti abbinati a quella cartella. I giorni che l'utente ha chiesto di non vedere più
    (dismiss_uncovered_day) il servizio non li dà come scoperti. Se non ce ne sono, non stampa nulla.
    """
    first = today - timedelta(days=days - 1)
    query = urllib.parse.urlencode({"from": first.isoformat(), "to": today.isoformat(), "onlyUncovered": "true", **scope_query(folder)})
    result = call_service(address, f"/api/machine-hours/comparison?{query}")
    try:
        lines = [(line["date"], line["projectName"], line["machineSeconds"]) for line in result["lines"]]
    except (KeyError, TypeError) as error:
        raise ServiceUnavailable(text("error_no_lines")) from error
    if not lines:
        return
    print(text("uncovered_title", first=first.isoformat(), last=today.isoformat()))
    for day, project, seconds in lines:
        print(text("uncovered_line", day=day, project=project, duration=duration_text(seconds)))


def print_anomalies(address, folder=None):
    """Stampa le cartelle temporanee usate in più giorni (anomalia del servizio), con il titolo delle sessioni che ci hanno
    lavorato; con «folder» solo quella cartella. Le anomalie ignorate (dismiss_temporary_folder) il servizio non le dà.
    Se non ce ne sono, non stampa nulla."""
    query = urllib.parse.urlencode(scope_query(folder))
    result = call_service(address, "/api/machine-hours/unmatched-folders" + (f"?{query}" if query else ""))
    try:
        # Un servizio di una versione precedente non ha i campi «anomaly» e «titles»: nessuna anomalia, nessun titolo.
        folders = [(item["folder"], item["firstDate"], item["lastDate"], item["seconds"], item.get("titles") or [])
                   for item in result if item.get("anomaly")]
    except (KeyError, TypeError, AttributeError) as error:
        raise ServiceUnavailable(text("error_no_folders")) from error
    if not folders:
        return
    print(text("anomalies_title"))
    for path, first, last, seconds, titles in folders:
        sessions = ", ".join(text("anomalies_session_title", title=title) for title in titles) or text("untitled")
        print(text("anomalies_line", first=first, last=last, duration=duration_text(seconds), sessions=sessions, folder=path))


def print_suspicious(sessions, days, now, folder=None):
    """Stampa le sessioni da controllare (is_suspicious) con lavoro negli ultimi «days» giorni; con «folder» solo quelle
    di quella cartella. Se non ce ne sono, nulla.

    Il controllo è solo locale: al servizio non arriva. La finestra breve evita di ripetere a ogni giro le stesse sessioni.
    """
    limit = now - timedelta(days=days)
    flagged = [session for session in sessions if is_suspicious(session) and session["intervals"][-1][1] >= limit
               and (folder is None or same_place(session["folder"], folder))]
    if not flagged:
        return
    print(text("suspicious_title", days=days))
    for session in sorted(flagged, key=lambda item: item["intervals"][0][0]):
        first = session["intervals"][0][0].astimezone().strftime("%Y-%m-%d %H:%M")
        title = text("suspicious_session_title", title=session["title"]) if session.get("title") else ""
        print(text("suspicious_line", first=first, duration=duration_text(seconds_of(session["intervals"])),
                   dense=duration_text(session["denseSeconds"]), title=title, session=session["sessionId"][:8],
                   folder=session["folder"]))


# Opzioni della riga di comando: nome inglese (mostrato nell'aiuto), nome italiano di prima (accettato, nascosto).
ITALIAN_ALIASES = {"--url": "--indirizzo", "--days": "--giorni", "--report-days": "--scoperti", "--pause": "--pausa",
                   "--transcripts": "--trascrizioni", "--folder": "--cartella", "--all": "--tutte"}


def parse_arguments(argv):
    """Legge gli argomenti della riga di comando, con l'aiuto nella lingua in uso.

    Ogni opzione ha il nome inglese e, nascosto nell'aiuto, il nome italiano di prima (ITALIAN_ALIASES), che scrive nello
    stesso campo: le chiamate scritte prima usano ancora --indirizzo. Restituisce i campi url, days, dry_run, report_days,
    pause, transcripts, folder, all.
    """
    parser = argparse.ArgumentParser(description=text("description"))

    def option(name, **settings):
        action = parser.add_argument(name, **settings)
        # L'alias non ha valore predefinito (SUPPRESS): così non copre quello dell'opzione inglese.
        same_kind = {key: settings[key] for key in ("type", "action") if key in settings}
        parser.add_argument(ITALIAN_ALIASES[name], dest=action.dest, default=argparse.SUPPRESS, help=argparse.SUPPRESS,
                            **same_kind)

    option("--url", default=DEFAULT_ADDRESS, help=text("help_url", default=DEFAULT_ADDRESS))
    option("--days", type=float, default=30, help=text("help_days"))
    parser.add_argument("--dry-run", action="store_true", help=text("help_dry_run"))
    option("--report-days", type=int, default=7, help=text("help_report_days"))
    option("--pause", type=float, default=DEFAULT_PAUSE_MINUTES, help=text("help_pause", default=DEFAULT_PAUSE_MINUTES))
    option("--transcripts", default=str(Path.home() / ".claude" / "projects"), help=text("help_transcripts"))
    option("--folder", default=None, help=text("help_folder"))
    option("--all", action="store_true", help=text("help_all"))
    arguments = parser.parse_args(argv)
    if arguments.days <= 0 or arguments.pause <= 0 or arguments.report_days < 0:
        parser.error(text("error_arguments"))
    return arguments


def read_sessions(files, pause):
    """Legge le sessioni dei file indicati; una trascrizione che non si riesce a leggere si salta con un avviso."""
    sessions = []
    for path in files:
        try:
            session = collect_session(path, pause)
        except OSError as error:
            print(text("unreadable_transcript", session=path.stem, error=error.strerror or error))
            continue
        if session:
            sessions.append(session)
    return sessions


def main(argv=None):
    """Legge le sessioni recenti e le registra; con --dry-run le stampa soltanto. Restituisce il codice di uscita.

    La lingua dell'aiuto è quella di OROCLOCCO_LANGUAGE o del sistema; quella dei messaggi, se lo script parla con il
    servizio e la variabile manca, è quella salvata nel servizio (choose_language).
    """
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except (AttributeError, ValueError):
        pass
    use_language(choose_language())
    arguments = parse_arguments(argv)
    if not arguments.dry_run and not forced_language():
        use_language(choose_language(service_language(arguments.url)))
    root = Path(arguments.transcripts)
    if not root.is_dir():
        print(text("transcripts_missing", folder=root))
        return 0

    pause = timedelta(minutes=arguments.pause)
    files = find_session_files(root, arguments.days, time.time())
    sessions = read_sessions(files, pause)
    payloads = [payload for payload in map(to_payload, sessions) if payload["intervals"]]
    total = sum((end - start).total_seconds() for session in sessions for start, end in session["intervals"])
    print(text("summary", files=len(files), sessions=len(payloads), total=duration_text(total)))
    # Si registrano sempre tutte le sessioni, ma le segnalazioni riguardano solo il progetto da cui parte lo script
    # (così a fine sessione si vede solo ciò che riguarda quel lavoro): quelle degli altri progetti si chiedono a parte, con --all o con l'MCP.
    scope = None if arguments.all else (arguments.folder or os.getcwd())
    if arguments.report_days:
        print_suspicious(sessions, arguments.report_days, datetime.now(timezone.utc), scope)

    if arguments.dry_run:
        for session in sorted(sessions, key=lambda item: item["intervals"][0][0]):
            first = session["intervals"][0][0].astimezone().strftime("%Y-%m-%d %H:%M")
            flag = text("dry_run_flag") if is_suspicious(session) else ""
            print(text("dry_run_line", first=first, duration=duration_text(seconds_of(session["intervals"])),
                       intervals=len(session["intervals"]), session=session["sessionId"][:8], folder=session["folder"],
                       branch=session["gitBranch"], flag=flag))
        print(text("dry_run_done"))
        return 0

    try:
        recorded, intervals, refused = send_sessions(arguments.url, payloads)
        print(text("recorded", sessions=recorded, intervals=intervals, url=arguments.url))
        for session_id, message in refused:
            print(text("refused", session=session_id, message=message))
        if arguments.report_days:
            print_uncovered(arguments.url, arguments.report_days, date.today(), scope)
            print_anomalies(arguments.url, scope)
    except ServiceUnavailable as error:
        print(text("unreachable", url=arguments.url, error=error))
        return 0
    except ServiceRefused as error:
        print(text("notices_refused", error=error))
        return 1
    return 1 if refused else 0


if __name__ == "__main__":
    sys.exit(main())
