<p align="center">
  <img src="docs/logo/oroclocco-app.svg" width="112" alt="Icona di Oroclocco: un orologio con le gambe che corre">
</p>

<h1 align="center">Oroclocco</h1>

<p align="center"><a href="README.md">English</a> · <b>Italiano</b></p>

<p align="center">
  <b>Un registro delle ore con cui si parla.</b><br>
  Si dice a Claude su cosa si è lavorato e per quanto; a fine mese lui dice cosa fatturare e prepara il file Excel per il
  cliente. C'è anche un calendario, per quando trascinare è più comodo che scrivere.
</p>

<p align="center">
  <img src="docs/immagini/en/mcp-conversation.png" width="820" alt="Una conversazione in Claude Code, in inglese: si chiede di segnare due ore e mezza sugli ordini delle torte, Claude usa lo strumento add_entry e conferma; poi si chiede quante ore restano da fatturare, Claude usa list_uninvoiced e risponde con una tabella per cliente e progetto">
</p>

<p align="center"><sub>Una sessione vera di Claude Code (<code>claude -p</code>), in inglese, sull'istanza di prova avviata con <code>node scripts/schermate.mjs --demo en</code>. In tutte le immagini clienti, progetti, ore e importi sono inventati.</sub></p>

Oroclocco è un piccolo programma per **una persona sola** che lavora per più clienti: un libero professionista, un
consulente, uno sviluppatore. Tiene il conto delle ore, conosce le tariffe, ricorda cosa è già stato fatturato e non lascia
cambiarlo per sbaglio. Gira sul proprio PC o su un piccolo server di casa, con tutti i dati in un file solo.

La sua particolarità è che è anche un **server [MCP](https://modelcontextprotocol.io)**: Claude (Claude Code, Claude Desktop
o un altro programma che parla MCP) può fare tutto ciò che si fa dalle pagine, con le stesse identiche regole. Si possono
tenere le ore senza aprire mai una pagina.

## Parlarci

Si scrive a parole, nella propria lingua; Claude sceglie gli strumenti giusti e dice cosa ha fatto. Qualche esempio, con gli
stessi dati inventati delle immagini:

| Si dice | Cosa succede |
|---|---|
| «Segna due ore e mezza stamattina dalle 9 sugli ordini delle torte» | Compare una voce nuova, anche nelle pagine del calendario già aperte |
| «Avvia il timer sui sensori della serra» … «fermalo» | Il tempo corre finché non si chiede di fermarlo |
| «Sposta la riunione di ieri al museo alle 14 e aggiungi una nota: portare le piante» | La voce cambia, la nota resta interna |
| «Quante ore ho da fatturare, e per chi?» | L'elenco per cliente e progetto, con date e importi |
| «Prepara l'Excel di novembre per la pasticceria» | Il file è pronto; nulla è ancora segnato come fatturato |
| «Va bene, quello è per la fattura, numero 36» | Le voci del file diventano fatturate e bloccate |
| «A che punto è la guida per i visitatori?» | Fase, ultima riga di stato, prossimo passo, ore delle ultime otto settimane |
| «Fammi vedere tutto il lavoro sul sito, mese per mese» | Il diario del progetto |
| «Questa settimana Claude ha lavorato a qualcosa che ho dimenticato di segnare?» | I giorni con ore macchina e nessuna ora tua |
| «Passa all'inglese e togli le festività» | Pagine, messaggi e file Excel cambiano lingua |

### Gli strumenti

Il servizio offre 59 strumenti. Nomi e descrizioni sono in inglese per tutti; le risposte (conferme, messaggi d'errore)
seguono la lingua scelta nelle impostazioni. L'elenco completo, con l'API delle pagine, è in
[Pagine, strumenti MCP e API](docs/pagine-mcp-api.md#strumenti-mcp).

| Gruppo | Strumenti |
|---|---|
| Voci e timer | `list_entries`, `add_entry`, `update_entry`, `delete_entry`, `start_timer`, `stop_timer`, `get_timer` |
| Clienti | `list_clients`, `add_client`, `update_client`, `archive_client`, `delete_client` |
| Progetti | `list_projects`, `add_project`, `update_project`, `derive_project`, `archive_project`, `delete_project` |
| Attività ed etichette | `list_tasks`, `add_task`, `update_task`, `archive_task`, `delete_task`, `list_tags`, `add_tag`, `update_tag`, `archive_tag`, `delete_tag` |
| Rapporti | `get_hours_summary`, `get_hours_detail` |
| Fatturazione ed esportazione Excel | `list_uninvoiced`, `preview_export`, `export_hours`, `mark_invoiced`, `clear_invoiced`, `list_invoices`, `set_invoice_reference`, `set_entries_invoice_reference` |
| Avanzamento e diario dei progetti | `get_project_overview`, `record_project_status`, `get_project_diary` |
| Ore macchina | `record_machine_session`, `compare_machine_hours`, `list_machine_sessions`, `delete_machine_session`, `dismiss_uncovered_day`, `restore_uncovered_day`, `list_folder_links`, `link_folder`, `unlink_folder_project`, `delete_folder_link`, `list_unlinked_folders`, `dismiss_temporary_folder`, `restore_temporary_folder` |
| Festività e impostazioni | `get_settings`, `update_settings`, `list_holidays`, `get_work_schedule`, `update_work_schedule` |

### Le stesse regole per pagine e Claude

Le regole stanno in un punto solo del servizio, e sia le pagine sia l'MCP passano di lì. Claude non può fare nulla che le
pagine rifiuterebbero:

- **Una voce fatturata è bloccata.** Non si modifica, non si sposta e non si cancella, né dal calendario né da Claude,
  finché non si toglie il segno di fatturato di proposito (`clear_invoiced`). Si può solo aggiungere il riferimento della
  fattura.
- **Provare non costa nulla.** Anteprime e download del file Excel non cambiano niente. Le voci diventano fatturate solo in
  due modi: con un'esportazione confermata «per fattura», che segna tutte e sole le voci del file, oppure con
  `mark_invoiced` e `confirm`, che segna le voci di un progetto in un periodo (senza `confirm` mostra solo cosa segnerebbe).
- **La nota interna resta interna**: la vedono Claude e le pagine, mai i file per il cliente.
- Un progetto con ore fatturate non cambia cliente: `derive_project` ne crea una «versione 2» sotto il cliente nuovo.

### Collegare Claude

**Claude Code**, con il servizio sullo stesso PC:

```powershell
claude mcp add --transport http --scope user oroclocco http://127.0.0.1:5198/mcp
```

Da un altro PC di casa si usa l'indirizzo del server al posto di `127.0.0.1` (vedi *Usarlo dagli altri dispositivi* più
sotto).

**Claude Desktop** lo raggiunge con il ponte `mcp-remote` (serve [Node.js](https://nodejs.org)). Si aggiunge questo al suo
file di configurazione, `claude_desktop_config.json`, con Claude Desktop **chiuso del tutto** (altrimenti chiudendosi può
riscrivere il file), poi lo si riapre:

```json
{
  "mcpServers": {
    "oroclocco": { "command": "npx", "args": ["-y", "mcp-remote", "http://127.0.0.1:5198/mcp"] }
  }
}
```

Il ponte accetta un indirizzo `http` semplice solo per `localhost`: per un server altrove in casa si aggiunge
`"--allow-http"` dopo l'indirizzo.

**Un altro client MCP**: il servizio parla MCP su HTTP (streamable HTTP) all'indirizzo `/mcp`, senza accesso da fare. Dopo
un aggiornamento che aggiunge strumenti la sessione va ricollegata, perché il client li veda.

## Le pagine

### Calendario

Si trascina sul calendario per creare una voce, la si sposta, la si allunga. Ogni voce ha un progetto, una descrizione e,
se serve, delle etichette e una nota interna. In alto ci sono sempre due totali: le ore fatturabili a ore e quelle di
tutte le voci.

<p align="center"><img src="docs/immagini/calendario.png" width="820" alt="Il calendario di una settimana: ogni blocco è un lavoro con il colore del cliente, le ore e il segno dell'euro se si fattura"></p>

- **Si capisce a colpo d'occhio**: il colore è quello del cliente, **€** vuol dire fatturabile a ore, il pacchetto un
  lavoro a forfait, il bordo tratteggiato ore che non si fatturano, la casetta un progetto personale.
- **Le feste nazionali** sono segnate da sole, e le ore fuori dal proprio orario di lavoro sono più scure.
- **Le pagine aperte si aggiornano da sole** quando qualcosa cambia da un'altra parte, per esempio quando Claude segna una
  voce.

<p align="center"><img src="docs/immagini/calendario-mese.png" width="820" alt="La vista del mese di dicembre, con due festività segnate"></p>

Funziona anche dal telefono, nel browser.

<p align="center"><img src="docs/immagini/telefono.png" width="260" alt="Il calendario di un giorno sul telefono"></p>

### Esportazione e fatture

La pagina «Esportazione» raccoglie le ore per cliente e progetto, con la tariffa e l'importo, e ne fa un file Excel per il
cliente. Si scarica quante volte si vuole: è una prova e non cambia nulla. Con **Esporta per fattura** le voci del file
diventano fatturate.

<p align="center"><img src="docs/immagini/esportazione.png" width="820" alt="La pagina Esportazione: i filtri in alto, poi ore, tariffa e importo per cliente e progetto, e i pulsanti per scaricare il file"></p>

Il grafico mostra una colonna per giorno e un blocco per ogni voce; quelle già fatturate sono a righe, con un lucchetto.

<p align="center"><img src="docs/immagini/grafico.png" width="820" alt="Il grafico di novembre: una colonna per giorno; le voci fatturate sono a righe con un lucchetto"></p>

Le tariffe stanno sul cliente e valgono per i suoi progetti, salvo quelli che ne hanno una propria. Un lavoro a forfait ha
un importo fisso: le ore si segnano lo stesso, per sapere quanto è costato davvero. La pagina «Ore fatturate» tiene ogni
conteggio usato per una fattura, pronto da riscaricare.

<p align="center"><img src="docs/immagini/fatture.png" width="820" alt="La pagina Ore fatturate: una riga per fattura, con data, riferimento, cliente, ore e importo"></p>

### A che punto sono i progetti

La pagina «Progetti» mostra le ultime otto settimane: dove si è lavorato, cosa è fermo e da quanto, e per ogni progetto la
fase, l'ultima riga di stato e il prossimo passo. Quella riga la può scrivere Claude alla fine di una sessione di lavoro
(`record_project_status`).

<p align="center"><img src="docs/immagini/progetti.png" width="820" alt="La pagina Progetti: una riga per progetto con le ore di ogni settimana, e a destra il dettaglio di quello scelto"></p>

Il «Diario» racconta tutto ciò che è stato fatto su un progetto, mese per mese, con ciò che resta da fatturare.

<p align="center"><img src="docs/immagini/diario.png" width="820" alt="Il diario del progetto degli ordini delle torte: i totali in alto, poi le voci di dicembre"></p>

### Ore macchina

Chi lavora con Claude Code può usare un piccolo script Python che legge le sue trascrizioni locali e registra quanto Claude
ha lavorato davvero su ogni progetto: le **ore macchina**. Restano separate dalle ore della persona e non finiscono mai in
un file per il cliente. Servono anche da promemoria: se un giorno Claude ha lavorato a un progetto e nessuno ha segnato
ore, Oroclocco lo fa notare. [Come si misurano](docs/ore-macchina.md).

<p align="center"><img src="docs/immagini/ore-macchina.png" width="820" alt="La pagina Ore macchina: ore macchina e ore uomo per progetto, con un giorno scoperto"></p>

### Lingue, Paesi e impostazioni

Oroclocco parla italiano e inglese: pagine, messaggi, risposte date a Claude e file Excel seguono la lingua scelta nella
pagina «Impostazioni», oppure chiedendolo a Claude (`update_settings`). Nella stessa pagina si sceglie il Paese delle
festività, oggi l'Italia, oppure nessuno, e il proprio orario di lavoro. Un registro nuovo parte in inglese e senza
festività.

<p align="center"><img src="docs/immagini/impostazioni.png" width="560" alt="La pagina Impostazioni: lingua, Paese delle festività e orario di lavoro"></p>

Un'altra lingua o un altro Paese si aggiungono copiando e traducendo pochi file, senza toccare il codice:
[Aggiungere una lingua](docs/aggiungere-una-lingua.md) e [Festività per Paese](docs/festivita-paesi.md).

## Cosa non fa, e i limiti

- **È per una persona sola.** Niente utenti, gruppi, permessi o approvazioni.
- **Non chiede una password: non va mai messo su internet.** Chi raggiunge l'indirizzo può leggere e cambiare tutto, MCP
  compreso. È pensato per il proprio PC o per la rete di casa.
- **Non emette fatture.** Dice quali ore fatturare e ricorda quali lo sono già; numeri, IVA e documenti restano al
  programma di fatturazione.
- **Gli importi già fatturati si ricalcolano** con la tariffa attuale: se la si cambia, cambiano anche nella pagina «Ore
  fatturate».
- **Il timer si avvia e si ferma solo da Claude**; dalle pagine le ore si scrivono sul calendario.
- **Non arrotonda le ore** e dalle pagine non corregge più voci in una volta.
- **Due lingue e una sola moneta**: italiano o inglese, sempre in euro. Le festività sono quelle nazionali dei Paesi che
  hanno il loro file, oggi solo l'Italia; niente feste regionali, né quelle legate alla Pasqua ortodossa.
- **Le copie di sicurezza stanno accanto ai dati**: una al giorno, le ultime 14. Se si rompe il disco si perdono entrambi,
  quindi ogni tanto la cartella va copiata altrove.
- **Alcune comodità vogliono un indirizzo `https`** (o il PC stesso su cui gira), perché il browser le concede solo lì:
  gli avvisi, il segno sull'icona e il pulsante «Copia riepilogo».
- **Le ore macchina** valgono solo per Claude Code e si leggono dalle sue trascrizioni, il cui formato non è documentato e
  potrebbe cambiare.

## Installarlo

Ci sono due strade: un contenitore, per tenerlo sempre acceso, oppure la compilazione, per provarlo o modificarlo. Prima si
prende il codice:

```powershell
git clone https://github.com/AldebaranPrimo/oroclocco-app.git oroclocco
cd oroclocco
```

### Con un contenitore

Serve solo Docker, o un programma compatibile. Finora è stato provato su Linux a 64 bit (amd64).

```powershell
docker build -t oroclocco --build-arg OROCLOCCO_VERSION=1 .
```

```powershell
docker run -d --name oroclocco --restart unless-stopped -p 127.0.0.1:5198:5198 -v oroclocco-data:/data oroclocco
```

Poi si apre <http://127.0.0.1:5198/>. Il numero passato in `OROCLOCCO_VERSION` compare in fondo al menu: aumentandolo a
ogni nuova immagine, le pagine rimaste aperte si accorgono dell'aggiornamento. I dati (`/data`) devono stare su un disco
della macchina, mai su una cartella di rete.

### Usarlo dagli altri dispositivi

Si toglie `127.0.0.1:` dalla porta e si dice con quale nome o indirizzo si raggiunge il servizio, aggiungendo
`-e "AllowedHosts=nome-del-server;localhost"`. Se davanti c'è un indirizzo `https`, serve anche
`-e "OROCLOCCO_ORIGINS=https://indirizzo-scelto"`, altrimenti le pagine si leggono ma non salvano. Claude si collega poi a
`http://nome-del-server:5198/mcp`.

### Compilando

Servono l'[SDK di .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) e [Node.js](https://nodejs.org) 24 o
successivo. L'SDK deve essere della fascia 10.0.4xx: `global.json` chiede la 10.0.402 con `rollForward: latestPatch`, quindi
va bene ogni correzione successiva della stessa fascia, ma non un SDK 10.0.1xx o 10.0.5xx
([come funziona `rollForward`](https://learn.microsoft.com/it-it/dotnet/core/tools/global-json#rollforward)).

```powershell
Push-Location web; npm ci; npm run build; Pop-Location; dotnet build
```

```powershell
$env:OROCLOCCO_DB = "$PWD/dati/oroclocco.db"
dotnet run --project src/Oroclocco
```

Il calendario è su <http://127.0.0.1:5198/>. Al primo avvio il registro è vuoto e in inglese: lingua e Paese delle
festività si scelgono in «Settings» («Impostazioni»), poi si aggiungono clienti («Clienti») e progetti («Anagrafica
progetti»), oppure lo si chiede semplicemente a Claude.

### Portare le ore da Clockify

Con una chiave API di Clockify, che viene solo letta:

```powershell
$env:OROCLOCCO_CLOCKIFY_KEY = "la-tua-chiave"
$env:OROCLOCCO_DB = "$PWD/dati/oroclocco.db"
dotnet run --project src/Oroclocco -- import-clockify
```

Si può ripetere senza creare doppioni. Attenzione: ogni volta le voci non ancora fatturate tornano come sono su Clockify,
quindi le correzioni fatte qui su quelle voci si perdono.

### Impostazioni

Variabili d'ambiente, tutte facoltative. Lingua e Paese invece non stanno qui: si scelgono in «Impostazioni» o con Claude.

| Variabile | Cosa decide | Se manca |
|---|---|---|
| `OROCLOCCO_DB` | il file dei dati, su un disco locale | `dati/oroclocco.db` |
| `OROCLOCCO_EXPORTS` | dove si salvano i file Excel preparati con Claude | `esportazioni` |
| `OROCLOCCO_BACKUPS` | dove vanno le copie di sicurezza | `copie`, accanto ai dati |
| `OROCLOCCO_TIMEZONE` | il fuso orario | `Europe/Rome` |
| `AllowedHosts` | nomi e indirizzi con cui lo si può raggiungere, separati da punto e virgola | solo il PC su cui gira |
| `OROCLOCCO_ORIGINS` | altri indirizzi da cui le pagine possono salvare, separati da virgola | nessuno |
| `OROCLOCCO_VERSION` | il numero di versione annunciato alle pagine | versione sviluppo |
| `OROCLOCCO_CLOCKIFY_KEY` | la chiave di Clockify | serve solo per importare |

## Com'è fatto

Un programma solo, con i dati in un unico file SQLite. Le regole stanno in un punto solo: pagine, Claude e lo script delle
ore macchina passano tutti di lì.

```mermaid
flowchart LR
  browser[Calendario e pagine] -->|API| regole{{Regole}}
  claude[Claude o un altro client MCP] -->|MCP| regole
  script[Script delle ore macchina] -->|API| regole
  regole --> dati[(File SQLite)]
  regole --> excel[Excel per il cliente]
  dati -->|ogni giorno| copie[(Copie)]
  regole -.->|avvisi dal vivo| browser
```

Servizio in .NET 10 con l'SDK ufficiale di MCP per C#, Dapper e ClosedXML; pagine in Vue 3 e TypeScript, con FullCalendar,
OpenVue e vue-i18n; script delle ore macchina in Python, solo libreria standard. I commenti del codice sono in italiano.

| Cartella | Cosa contiene |
|---|---|
| `src/Oroclocco/Domain` | le regole: voci, progetti, tariffe, esportazione, ore macchina |
| `src/Oroclocco/Mcp`, `src/Oroclocco/Api` | gli strumenti per Claude e l'API delle pagine, senza regole proprie |
| `src/Oroclocco/Data`, `src/Oroclocco/Import` | archivio, copie di sicurezza, importazione da Clockify |
| `src/Oroclocco/Resources`, `web/src/locales` | i testi del servizio e delle pagine, un file per lingua |
| `src/Oroclocco/Holidays` | le festività, un file per Paese |
| `web` | il calendario e le altre pagine |
| `strumenti/ore-macchina` | lo script Python che misura le ore macchina |
| `tests`, `web/tests` | prove del servizio e prove nel browser |
| `docs` | guide: pagine, MCP e API; ore macchina; lingue e Paesi |

### Sviluppo

Oltre a .NET e Node.js servono Python 3.10 o successivo e Playwright. Prove del servizio, delle pagine (dopo aver
compilato) e dello script:

```powershell
dotnet test --solution Oroclocco.slnx
```

```powershell
Push-Location web; npx playwright install chromium; npm test; Pop-Location
```

```powershell
python -I -m unittest discover -s strumenti/ore-macchina -p "test_*.py"
```

Le prove usano un archivio temporaneo, mai dati veri. Anche le immagini di questa pagina nascono così, con dati inventati, e
si rifanno con `node scripts/schermate.mjs` in `web` (dopo aver compilato); `node scripts/schermate.mjs --demo it` lascia
invece acceso un servizio di prova, per provare l'MCP con un client vero.

## Perché si chiama così

Oroclocco è un nome di fantasia, nato dalla fusione di «orologio» e «clock».

## Licenza

[MIT](LICENSE) © 2026 Marco Preti. Oroclocco è un progetto personale, non collegato a Clockify né ad Anthropic.
