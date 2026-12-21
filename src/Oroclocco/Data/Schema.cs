// Struttura del database SQLite. I campi seguono il modello di Clockify (clienti, progetti, attività, etichette, voci) e clockify_id
// permette di ripetere l'importazione senza doppioni; clockify_raw conserva integralmente ciò che Clockify ha restituito,
// compresi i campi che il modello non usa. I trigger sono l'ultima difesa della regola sulle voci
// fatturate: valgono per qualunque percorso che scriva sul database, non solo per i servizi dell'applicazione.

namespace Oroclocco.Data;

/// <summary>Testo SQL della versione corrente dello schema.</summary>
public static class Schema
{
    public const int Version = 12;

    private const string InvoicedMessage = "voce fatturata: togliere prima il segno di fatturato";

    public const string CreateVersion1 = $"""
        CREATE TABLE clients (
            id INTEGER PRIMARY KEY,
            clockify_id TEXT UNIQUE,
            name TEXT NOT NULL,
            archived INTEGER NOT NULL DEFAULT 0,
            currency TEXT NOT NULL DEFAULT 'EUR',
            note TEXT NOT NULL DEFAULT '',
            email TEXT NOT NULL DEFAULT '',
            address TEXT NOT NULL DEFAULT ''
        );

        CREATE TABLE projects (
            id INTEGER PRIMARY KEY,
            clockify_id TEXT UNIQUE,
            name TEXT NOT NULL,
            client_id INTEGER REFERENCES clients(id) ON DELETE RESTRICT,
            color TEXT NOT NULL DEFAULT '',
            note TEXT NOT NULL DEFAULT '',
            archived INTEGER NOT NULL DEFAULT 0,
            billable INTEGER NOT NULL DEFAULT 1,
            hourly_rate_cents INTEGER,
            contact_person TEXT NOT NULL DEFAULT ''
        );

        CREATE TABLE tasks (
            id INTEGER PRIMARY KEY,
            clockify_id TEXT UNIQUE,
            name TEXT NOT NULL,
            project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,
            status TEXT NOT NULL DEFAULT 'ACTIVE' CHECK (status IN ('ACTIVE', 'DONE')),
            billable INTEGER NOT NULL DEFAULT 1
        );

        CREATE TABLE tags (
            id INTEGER PRIMARY KEY,
            clockify_id TEXT UNIQUE,
            name TEXT NOT NULL,
            archived INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE time_entries (
            id INTEGER PRIMARY KEY,
            clockify_id TEXT UNIQUE,
            description TEXT NOT NULL DEFAULT '',
            start_at TEXT NOT NULL,
            end_at TEXT,
            project_id INTEGER REFERENCES projects(id) ON DELETE RESTRICT,
            task_id INTEGER REFERENCES tasks(id) ON DELETE RESTRICT,
            billable INTEGER NOT NULL DEFAULT 0,
            type TEXT NOT NULL DEFAULT 'REGULAR' CHECK (type IN ('REGULAR', 'BREAK')),
            fatturato_il TEXT,
            invoice_reference TEXT,
            CHECK (end_at IS NULL OR end_at >= start_at),
            CHECK (fatturato_il IS NULL OR end_at IS NOT NULL),
            CHECK (invoice_reference IS NULL OR fatturato_il IS NOT NULL)
        );

        CREATE INDEX ix_time_entries_start ON time_entries(start_at);
        CREATE INDEX ix_time_entries_project ON time_entries(project_id);
        CREATE UNIQUE INDEX ux_time_entries_one_running ON time_entries((end_at IS NULL)) WHERE end_at IS NULL;

        CREATE TABLE time_entry_tags (
            time_entry_id INTEGER NOT NULL REFERENCES time_entries(id) ON DELETE CASCADE,
            tag_id INTEGER NOT NULL REFERENCES tags(id) ON DELETE RESTRICT,
            PRIMARY KEY (time_entry_id, tag_id)
        ) WITHOUT ROWID;

        CREATE TABLE clockify_raw (
            entity TEXT NOT NULL,
            clockify_id TEXT NOT NULL,
            json TEXT NOT NULL,
            imported_at TEXT NOT NULL,
            PRIMARY KEY (entity, clockify_id)
        ) WITHOUT ROWID;

        CREATE TRIGGER time_entries_invoiced_no_update BEFORE UPDATE ON time_entries
        WHEN OLD.fatturato_il IS NOT NULL AND (
            NEW.fatturato_il IS NOT NULL
            OR NEW.id IS NOT OLD.id
            OR NEW.clockify_id IS NOT OLD.clockify_id
            OR NEW.description IS NOT OLD.description
            OR NEW.start_at IS NOT OLD.start_at
            OR NEW.end_at IS NOT OLD.end_at
            OR NEW.project_id IS NOT OLD.project_id
            OR NEW.task_id IS NOT OLD.task_id
            OR NEW.billable IS NOT OLD.billable
            OR NEW.type IS NOT OLD.type)
        BEGIN SELECT RAISE(ABORT, '{InvoicedMessage}'); END;

        CREATE TRIGGER time_entries_invoiced_no_delete BEFORE DELETE ON time_entries
        WHEN OLD.fatturato_il IS NOT NULL
        BEGIN SELECT RAISE(ABORT, '{InvoicedMessage}'); END;

        CREATE TRIGGER time_entry_tags_invoiced_no_insert BEFORE INSERT ON time_entry_tags
        WHEN (SELECT fatturato_il FROM time_entries WHERE id = NEW.time_entry_id) IS NOT NULL
        BEGIN SELECT RAISE(ABORT, '{InvoicedMessage}'); END;

        CREATE TRIGGER time_entry_tags_invoiced_no_update BEFORE UPDATE ON time_entry_tags
        WHEN (SELECT fatturato_il FROM time_entries WHERE id = OLD.time_entry_id) IS NOT NULL
            OR (SELECT fatturato_il FROM time_entries WHERE id = NEW.time_entry_id) IS NOT NULL
        BEGIN SELECT RAISE(ABORT, '{InvoicedMessage}'); END;

        CREATE TRIGGER time_entry_tags_invoiced_no_delete BEFORE DELETE ON time_entry_tags
        WHEN (SELECT fatturato_il FROM time_entries WHERE id = OLD.time_entry_id) IS NOT NULL
        BEGIN SELECT RAISE(ABORT, '{InvoicedMessage}'); END;
        """;

    /// <summary>
    /// Versione 2: denominazione completa del progetto, e riferimento della fattura modificabile su una voce già fatturata,
    /// perché spesso il numero si conosce dopo. Tutto il resto della voce, data di fatturazione compresa, resta bloccato.
    /// </summary>
    public const string MigrateToVersion2 = $"""
        ALTER TABLE projects ADD COLUMN full_name TEXT NOT NULL DEFAULT '';

        DROP TRIGGER time_entries_invoiced_no_update;

        CREATE TRIGGER time_entries_invoiced_no_update BEFORE UPDATE ON time_entries
        WHEN OLD.fatturato_il IS NOT NULL AND (
            (NEW.fatturato_il IS NOT NULL AND NEW.fatturato_il IS NOT OLD.fatturato_il)
            OR NEW.id IS NOT OLD.id
            OR NEW.clockify_id IS NOT OLD.clockify_id
            OR NEW.description IS NOT OLD.description
            OR NEW.start_at IS NOT OLD.start_at
            OR NEW.end_at IS NOT OLD.end_at
            OR NEW.project_id IS NOT OLD.project_id
            OR NEW.task_id IS NOT OLD.task_id
            OR NEW.billable IS NOT OLD.billable
            OR NEW.type IS NOT OLD.type)
        BEGIN SELECT RAISE(ABORT, '{InvoicedMessage}'); END;
        """;

    /// <summary>
    /// Versione 3: denominazione completa del cliente, come quella del progetto. La indica l'utente e nel file per il cliente
    /// prende il posto della sigla; Clockify non la conosce, quindi l'importazione non la tocca.
    /// </summary>
    public const string MigrateToVersion3 = """
        ALTER TABLE clients ADD COLUMN full_name TEXT NOT NULL DEFAULT '';
        """;

    /// <summary>
    /// Versione 4: tariffa oraria sul cliente, ereditata dai progetti che non ne hanno una propria, e progetto forfettario
    /// (importo fisso per una quantità di giornate o di ore). I dati esistenti passano al cliente solo quando non c'è dubbio:
    /// se i progetti di un cliente che hanno una tariffa hanno tutti la stessa, quella diventa la tariffa del cliente e i
    /// progetti la ereditano; altrimenti cliente e progetti restano come sono. I progetti senza cliente non cambiano.
    /// Nasce anche il segno di cliente personale (i progetti personali dell'utente), che il passaggio non mette su nessun cliente.
    /// </summary>
    public const string MigrateToVersion4 = """
        ALTER TABLE clients ADD COLUMN hourly_rate_cents INTEGER;
        ALTER TABLE clients ADD COLUMN personal INTEGER NOT NULL DEFAULT 0;

        ALTER TABLE projects ADD COLUMN billing_type TEXT NOT NULL DEFAULT 'HOURLY' CHECK (billing_type IN ('HOURLY', 'FIXED'));
        ALTER TABLE projects ADD COLUMN fixed_amount_cents INTEGER;
        ALTER TABLE projects ADD COLUMN fixed_quantity REAL;
        ALTER TABLE projects ADD COLUMN fixed_unit TEXT NOT NULL DEFAULT 'DAYS' CHECK (fixed_unit IN ('DAYS', 'HOURS'));
        ALTER TABLE projects ADD COLUMN fixed_description TEXT NOT NULL DEFAULT '';

        UPDATE clients SET hourly_rate_cents = (
            SELECT MIN(p.hourly_rate_cents) FROM projects p WHERE p.client_id = clients.id AND p.hourly_rate_cents IS NOT NULL)
        WHERE (SELECT COUNT(DISTINCT p.hourly_rate_cents) FROM projects p WHERE p.client_id = clients.id AND p.hourly_rate_cents IS NOT NULL) = 1;

        UPDATE projects SET hourly_rate_cents = NULL
        WHERE client_id IS NOT NULL
            AND hourly_rate_cents = (SELECT c.hourly_rate_cents FROM clients c WHERE c.id = projects.client_id);
        """;

    /// <summary>
    /// Versione 5: colore del cliente, vuoto finché l'utente non lo sceglie (vale quello automatico). I colori dei progetti si
    /// azzerano, così tutti partono dalla sfumatura calcolata dal colore del cliente; i precedenti restano nella copia di riserva.
    /// </summary>
    public const string MigrateToVersion5 = """
        ALTER TABLE clients ADD COLUMN color TEXT NOT NULL DEFAULT '';

        UPDATE projects SET color = '';
        """;

    /// <summary>
    /// Versione 6: ore macchina, il tempo lavorato da Claude misurato dalle trascrizioni delle sessioni di Claude Code
    /// (lo script strumenti/ore-macchina, guida in docs/ore-macchina.md). Solo tabelle e indici nuovi: nessuna tabella, colonna o riga esistente
    /// cambia. Le ore macchina stanno lontane dalle voci, quindi nessuna lettura delle ore uomo, esportazione e fatturazione
    /// comprese, può contarle. Una sessione è identificata dal suo codice in Claude Code e ogni nuova registrazione ne
    /// sostituisce gli intervalli. L'abbinamento cartella-progetto sparisce con il progetto, e le sue sessioni tornano da abbinare.
    /// folder_key è la cartella in forma di confronto (minuscole, barre «/», senza barra finale).
    /// </summary>
    public const string MigrateToVersion6 = """
        CREATE TABLE machine_sessions (
            session_id TEXT PRIMARY KEY,
            folder TEXT NOT NULL,
            git_branch TEXT NOT NULL DEFAULT '',
            script_version TEXT NOT NULL,
            recorded_at TEXT NOT NULL
        );

        CREATE TABLE machine_intervals (
            id INTEGER PRIMARY KEY,
            session_id TEXT NOT NULL REFERENCES machine_sessions(session_id) ON DELETE CASCADE,
            start_at TEXT NOT NULL,
            end_at TEXT NOT NULL,
            CHECK (end_at > start_at)
        );

        CREATE INDEX ix_machine_intervals_start ON machine_intervals(start_at);
        CREATE INDEX ix_machine_intervals_session ON machine_intervals(session_id);

        CREATE TABLE machine_folders (
            id INTEGER PRIMARY KEY,
            folder TEXT NOT NULL,
            folder_key TEXT NOT NULL UNIQUE,
            project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE
        );

        CREATE INDEX ix_machine_folders_project ON machine_folders(project_id);
        """;

    /// <summary>
    /// Versione 7: una cartella di lavoro abbinata a uno o più progetti alla pari, per esempio un progetto e il suo forfait;
    /// le sue ore vanno al gruppo. Solo oggetti nuovi: machine_folder_projects tiene tutti gli
    /// abbinamenti, anche quelli già esistenti, che il passaggio vi copia da machine_folders.project_id; nessuna colonna o riga
    /// esistente cambia. Da qui le letture ignorano machine_folders.project_id: la colonna resta, perché toglierla vorrebbe dire
    /// ricostruire la tabella, e il servizio la tiene su uno dei progetti della cartella, perché il suo ON DELETE CASCADE non
    /// cancelli la cartella con il primo progetto. Per lo stesso motivo il trigger, prima di cancellare un progetto, sposta la
    /// colonna su un altro progetto della cartella, se c'è: la cartella resta con gli altri progetti e sparisce con l'ultimo.
    /// </summary>
    public const string MigrateToVersion7 = """
        CREATE TABLE machine_folder_projects (
            folder_id INTEGER NOT NULL REFERENCES machine_folders(id) ON DELETE CASCADE,
            project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            PRIMARY KEY (folder_id, project_id)
        ) WITHOUT ROWID;

        CREATE INDEX ix_machine_folder_projects_project ON machine_folder_projects(project_id);

        INSERT INTO machine_folder_projects (folder_id, project_id) SELECT id, project_id FROM machine_folders;

        CREATE TRIGGER machine_folders_keep_on_project_delete BEFORE DELETE ON projects
        BEGIN
            UPDATE machine_folders SET project_id = (
                SELECT MIN(fp.project_id) FROM machine_folder_projects fp WHERE fp.folder_id = machine_folders.id AND fp.project_id <> OLD.id)
            WHERE project_id = OLD.id
                AND EXISTS (SELECT 1 FROM machine_folder_projects fp WHERE fp.folder_id = machine_folders.id AND fp.project_id <> OLD.id);
        END;
        """;

    /// <summary>
    /// Versione 8: segnalazioni delle ore macchina che l'utente ha chiesto di non vedere più, e titolo delle sessioni. Solo
    /// aggiunte: la colonna title di machine_sessions nasce vuota (il titolo della sessione letto dallo script, mai il testo
    /// dei messaggi) e nessuna riga esistente cambia. machine_dismissed_days tiene i giorni scoperti ignorati, per giorno
    /// (AAAA-MM-GG, nel fuso dell'utente) e progetto: sparisce con il progetto, quindi non blocca mai la sua cancellazione.
    /// machine_dismissed_folders tiene le cartelle temporanee ignorate, per forma di confronto della cartella (folder_key).
    /// </summary>
    public const string MigrateToVersion8 = """
        ALTER TABLE machine_sessions ADD COLUMN title TEXT;

        CREATE TABLE machine_dismissed_days (
            day TEXT NOT NULL,
            project_id INTEGER NOT NULL REFERENCES projects(id) ON DELETE CASCADE,
            created_at TEXT NOT NULL,
            PRIMARY KEY (day, project_id)
        ) WITHOUT ROWID;

        CREATE INDEX ix_machine_dismissed_days_project ON machine_dismissed_days(project_id);

        CREATE TABLE machine_dismissed_folders (
            folder_key TEXT PRIMARY KEY,
            folder TEXT NOT NULL,
            created_at TEXT NOT NULL
        );
        """;

    /// <summary>
    /// Versione 9: nota interna della voce, per l'utente soltanto. Si vede nell'interfaccia e dall'MCP ma non esce mai in un
    /// file per il cliente: l'esportazione legge le colonne una per una e questa non c'è. Nasce vuota su tutte le voci. Su una
    /// voce fatturata resta bloccata come il resto, quindi il trigger si ricrea con la colonna nuova; il riferimento della
    /// fattura resta l'unico dato modificabile.
    /// </summary>
    public const string MigrateToVersion9 = $"""
        ALTER TABLE time_entries ADD COLUMN internal_note TEXT NOT NULL DEFAULT '';

        DROP TRIGGER time_entries_invoiced_no_update;

        CREATE TRIGGER time_entries_invoiced_no_update BEFORE UPDATE ON time_entries
        WHEN OLD.fatturato_il IS NOT NULL AND (
            (NEW.fatturato_il IS NOT NULL AND NEW.fatturato_il IS NOT OLD.fatturato_il)
            OR NEW.id IS NOT OLD.id
            OR NEW.clockify_id IS NOT OLD.clockify_id
            OR NEW.description IS NOT OLD.description
            OR NEW.internal_note IS NOT OLD.internal_note
            OR NEW.start_at IS NOT OLD.start_at
            OR NEW.end_at IS NOT OLD.end_at
            OR NEW.project_id IS NOT OLD.project_id
            OR NEW.task_id IS NOT OLD.task_id
            OR NEW.billable IS NOT OLD.billable
            OR NEW.type IS NOT OLD.type)
        BEGIN SELECT RAISE(ABORT, '{InvoicedMessage}'); END;
        """;

    /// <summary>
    /// Versione 10: orario di lavoro, impostato dall'utente nella pagina «Impostazioni» o dall'MCP. Una sola riga (id 1), che
    /// nasce con l'orario usato finora: dalle 07:00 alle 19:00, dal lunedì al venerdì, senza pausa. Orari HH:MM nel fuso
    /// dell'utente; la pausa ha inizio e fine entrambi o nessuno; i giorni sono i numeri ISO separati da virgola (1 lunedì,
    /// 7 domenica). Solo un oggetto nuovo: nessuna tabella esistente cambia.
    /// </summary>
    public const string MigrateToVersion10 = """
        CREATE TABLE work_schedule (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            start_time TEXT NOT NULL,
            end_time TEXT NOT NULL,
            break_start TEXT,
            break_end TEXT,
            days TEXT NOT NULL,
            CHECK ((break_start IS NULL) = (break_end IS NULL))
        );

        INSERT INTO work_schedule (id, start_time, end_time, days) VALUES (1, '07:00', '19:00', '1,2,3,4,5');
        """;

    /// <summary>
    /// Versione 11: avanzamento del progetto, per la pagina «Progetti». Solo
    /// quattro colonne aggiunte a projects, nessuna riga esistente cambia: la fase (vuota = «Fase da assegnare», codici in
    /// inglese come billing_type), l'ultima riga di stato e il prossimo passo (vuoti) e l'istante in UTC in cui li ha scritti
    /// il servizio (vuoto). Riga di stato e prossimo passo sono solo gli ultimi, sovrascritti; il dettaglio resta nei
    /// documenti di stato di ogni repository.
    /// </summary>
    public const string MigrateToVersion11 = """
        ALTER TABLE projects ADD COLUMN phase TEXT CHECK (phase IS NULL OR phase IN ('IDEA', 'ANALYSIS', 'QUOTE', 'DESIGN',
            'DEVELOPMENT', 'BETA', 'RELEASED', 'EVOLUTION', 'WAITING_CLIENT', 'PAUSED', 'CLOSED'));
        ALTER TABLE projects ADD COLUMN status_text TEXT NOT NULL DEFAULT '';
        ALTER TABLE projects ADD COLUMN next_step TEXT NOT NULL DEFAULT '';
        ALTER TABLE projects ADD COLUMN status_updated_at TEXT;
        """;

    /// <summary>
    /// Versione 12: lingua e Paese dell'installazione (guida in docs/adding-a-language.md), nella riga unica
    /// di work_schedule. Solo due colonne aggiunte: language è il codice della lingua dei testi («it», «en»), country il
    /// codice ISO 3166-1 a due lettere maiuscole del Paese di cui si mostrano le festività («IT»), null per nessuna. Un
    /// database che esiste già è quello di chi usava Oroclocco in italiano con le festività italiane, quindi riceve «it» e
    /// «IT»; un database nuovo parte invece da <see cref="NewDatabaseSettings"/>. I codici ammessi li controlla il servizio,
    /// perché lingue e Paesi crescono con i file, non con lo schema.
    /// </summary>
    public const string MigrateToVersion12 = """
        ALTER TABLE work_schedule ADD COLUMN language TEXT NOT NULL DEFAULT 'it';
        ALTER TABLE work_schedule ADD COLUMN country TEXT;

        UPDATE work_schedule SET country = 'IT';
        """;

    /// <summary>
    /// Impostazioni di un database nato ora (versione di partenza 0): inglese, la lingua di riserva, e nessun Paese, finché
    /// l'utente non li sceglie nella pagina «Impostazioni» o dall'MCP. Si applica dopo tutti i passi, nella stessa transazione.
    /// </summary>
    public const string NewDatabaseSettings = """
        UPDATE work_schedule SET language = 'en', country = NULL WHERE id = 1;
        """;
}
