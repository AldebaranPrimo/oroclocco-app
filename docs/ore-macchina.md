# Ore macchina — lo script delle ore di Claude Code

Le **ore macchina** sono il tempo in cui Claude Code ha lavorato davvero sul proprio PC, per progetto e giorno. Stanno
accanto alle ore uomo e separate da esse: non entrano mai nell'esportazione, nei riepiloghi né nella fatturazione. Servono
a sapere quanto è costato un lavoro e, soprattutto, da promemoria: se un giorno Claude ha lavorato a un progetto e nessuno
ha segnato ore, Oroclocco lo fa notare.

## Come funziona

1. Lo script [`strumenti/ore-macchina/ore_macchina.py`](../strumenti/ore-macchina/ore_macchina.py) (Python 3.10 o
   successivo, solo libreria standard) legge le trascrizioni di Claude Code in `~/.claude/projects/` cambiate negli ultimi
   30 giorni, sessioni principali e subagenti.
2. Per ogni sessione calcola gli intervalli in cui la macchina lavora davvero (versione 3 della misura). Conta il tempo fra
   un evento e il successivo, ma non conta:
   - l'attesa dell'utente prima di un suo messaggio (o di un messaggio inviato da un programma, come `claude -p`);
   - l'attesa, dopo la fine del turno, di un compito in background, di un risveglio programmato o del messaggio di
     un'altra sessione, che riaprono il turno da soli; a turno in corso le stesse attese sono lavoro;
   - il tempo in cui un comando aspetta che l'utente dia o neghi un permesso, o risponda a una domanda;
   - l'attesa di un subagente finito e poi ripreso;
   - ogni silenzio oltre 15 minuti, che non conta per niente (non 15 minuti: zero).

   L'attesa parte dall'ultimo lavoro vero (risposta del modello, risultato di uno strumento, fine del turno): le righe di
   contesto scritte subito prima del messaggio (uscita degli hook, file aperto nell'editor, promemoria) non la riducono.
   Principale e subagenti fanno intervalli propri, uniti: il lavoro in parallelo conta una volta. Le sessioni parallele si
   uniscono allo stesso modo in lettura.
3. Invia al servizio, in `POST /api/machine-hours/sessions`, per ogni sessione: codice, cartella di apertura, ramo git,
   intervalli in UTC e versione della misura. **Mai il testo dei messaggi.** Ogni invio sostituisce gli intervalli della
   stessa sessione: ripeterlo non crea doppioni e recupera le sessioni mai inviate.
4. Il servizio assegna ogni intervallo al giorno in cui inizia e ricava i progetti dalla cartella con gli abbinamenti
   (strumenti MCP `link_folder`, che aggiunge un progetto, e `unlink_folder_project`; oppure la pagina «Cartelle di
   lavoro»): vince la cartella abbinata più lunga, maiuscole e barre non contano. Una cartella può avere più progetti alla
   pari, per esempio un progetto e il suo forfait: le sue ore vanno al gruppo, una riga «A + B» confrontata con le ore uomo
   di tutti. Le cartelle senza abbinamento si vedono con `list_unlinked_folders`. Le **cartelle temporanee** non si abbinano
   mai, ma le loro ore restano: sono le cartelle di appoggio delle sessioni, sotto `AppData\Local\Temp`, e le aree di prova
   di Claude Desktop, sotto `scratch-workspaces`. Se una è usata in più giorni, lo script la segnala come anomalia: il
   lavoro va spostato in una cartella vera.
5. Dopo l'invio lo script mostra i **giorni scoperti** degli ultimi 7 giorni: gruppi di progetti con almeno 15 minuti di
   ore macchina e nessuna ora uomo su nessun progetto, nemmeno non fatturabile. I progetti personali non sono mai scoperti.
   Tutte le segnalazioni (questa e le due seguenti) riguardano solo il progetto della cartella da cui parte lo script, salvo
   `--all`, e quelle che si è chiesto di ignorare (`dismiss_uncovered_day`, `dismiss_temporary_folder`) non tornano. Le
   cartelle temporanee compaiono con il titolo delle sessioni che ci hanno lavorato.
6. **Sessioni da controllare**: lo script confronta la misura con l'«attività fitta», che conta solo i tratti fra eventi
   distanti al più 2 minuti ed è un limite inferiore indipendente dalle regole. Una sessione degli ultimi 7 giorni che la
   supera di oltre 30 minuti e di oltre la metà ha probabilmente un'attesa che le regole non riconoscono: lo script la
   elenca («Sessioni da controllare …»), senza cambiarne le ore. Il controllo è solo locale, al servizio non arriva.

Prove: `python -I -m unittest discover -s strumenti/ore-macchina -p "test_*.py"` dalla radice del repository, su trascrizioni
sintetiche.

## Comandi

Dalla cartella del repository, prova senza inviare nulla:

```powershell
python -I strumenti/ore-macchina/ore_macchina.py --dry-run
```

Registrazione sul servizio (lo stesso indirizzo dell'MCP, senza `/mcp`):

```powershell
python -I strumenti/ore-macchina/ore_macchina.py --url http://indirizzo-del-servizio:5198
```

Senza `--url` lo script scrive sul servizio locale `http://127.0.0.1:5198`. Altre opzioni: `--days N` (sessioni
cambiate negli ultimi N giorni, 30), `--report-days N` (giorni scoperti e sessioni da controllare da mostrare, 7; 0 per non
mostrarli), `--pause N` (minuti di silenzio che chiudono un intervallo, 15), `--transcripts <cartella>`,
`--folder <cartella>` (segnalazioni del progetto di quella cartella; di norma quella da cui parte lo script), `--all`
(segnalazioni di tutti i progetti). Le sessioni si registrano comunque tutte. Con `--dry-run` le sessioni da controllare
portano anche il segno «da controllare» nell'elenco.

Ricalcolo completo dopo un cambio di versione della misura: lo stesso comando con `--days 3650`, che rinvia tutte le
sessioni ancora sul disco; quelle già sparite restano con la versione precedente.

Uscite: `Recorded N sessions (M intervals) …` (o il testo nella lingua scelta) e poi i giorni scoperti. Codice 0 anche con
il servizio irraggiungibile o non utilizzabile, per esempio una risposta interrotta o non JSON: le sessioni le recupera il
giro successivo. Se il servizio rifiuta un gruppo di sessioni, lo script le reinvia una per una, elenca quelle rifiutate
con il messaggio del servizio e prosegue con le altre; alla fine esce con codice 1. Una trascrizione sparita o illeggibile
si salta con un avviso.

La lingua dei messaggi è quella scelta nel servizio (pagina «Impostazioni»), oppure quella della variabile
`OROCLOCCO_LANGUAGE`; i testi stanno in `strumenti/ore-macchina/locales/`, un file per lingua.

## Quando lanciarlo

Il modo più comodo è lanciarlo alla fine di ogni sessione di lavoro con Claude Code, dalla cartella del progetto: per
esempio scrivendo nelle istruzioni personali di Claude Code di eseguire il comando di registrazione
quando la sessione si chiude e di riportare i giorni scoperti, senza caricare ore da solo. Va bene anche a mano, una volta
al giorno: ogni giro rilegge gli ultimi 30 giorni, quindi non si perde nulla finché le trascrizioni restano sul disco.

Alla fine di una sessione Claude può anche scrivere la riga di stato del progetto e il prossimo passo, che compaiono nella
pagina «Progetti», con lo strumento MCP `record_project_status` (`folder` = cartella di lavoro della sessione).

## Limiti

Il lavoro senza trascrizione locale (altre macchine, sessioni nel cloud) non conta. Un comando in primo piano che dura più
di 15 minuti senza altre righe conta zero, come un PC in sospensione: in pratica succede di rado, perché gli strumenti di
shell si fermano al più a 10 minuti. Un messaggio che arriva da un programma (`claude -p`, l'SDK) apre un turno come quelli
dell'utente: l'attesa prima non conta. Il formato delle trascrizioni non è documentato: è stato verificato sulle versioni
2.1.266-2.1.329 di Claude Code; se cambia, si corregge lo script e si alza `SCRIPT_VERSION` (oggi `3`). Le trascrizioni
restano sul PC per 30 giorni (predefinito di `cleanupPeriodDays`): ciò che non è stato inviato entro allora è perso.
