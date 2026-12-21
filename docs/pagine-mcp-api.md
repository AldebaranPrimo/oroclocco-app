# Pagine, strumenti MCP e API

Il dettaglio di ciò che il [README](../README.md) racconta in breve. Pagine, MCP e API usano gli stessi servizi e quindi le stesse
regole; l'MCP ha almeno tutte le funzioni delle pagine.

## Strumenti MCP

Il servizio risponde su `/mcp`. Ogni strumento descrive da sé i propri parametri. Con Claude Code si collega con il comando del
README; altrove basta la configurazione:

```json
{ "mcpServers": { "oroclocco": { "type": "http", "url": "http://127.0.0.1:5198/mcp" } } }
```

Dopo un aggiornamento che aggiunge strumenti la sessione va ricollegata, altrimenti non li vede.

Nomi, descrizioni e valori dei parametri degli strumenti sono in inglese, qualunque sia la lingua scelta, perché li vede
chiunque usi l'MCP; i testi delle risposte (conferme, messaggi d'errore) seguono invece la lingua scelta. I valori accettati
sono quelli scritti nelle descrizioni: per esempio `billable`, `non_billable` o `all` per la fatturabilità, `uninvoiced`,
`invoiced` o `all` per lo stato di fatturazione, `client`, `project`, `tag` o `date` per il raggruppamento del riepilogo.

| Area | Strumenti |
|---|---|
| Voci e timer | `list_entries`, `add_entry`, `update_entry`, `delete_entry`, `start_timer`, `stop_timer`, `get_timer` |
| Clienti | `list_clients`, `add_client`, `update_client`, `archive_client`, `delete_client` |
| Progetti | `list_projects`, `add_project`, `update_project`, `derive_project`, `archive_project`, `delete_project` |
| Avanzamento | `get_project_overview`, `record_project_status`, `get_project_diary` |
| Attività | `list_tasks`, `add_task`, `update_task`, `archive_task`, `delete_task` |
| Etichette | `list_tags`, `add_tag`, `update_tag`, `archive_tag`, `delete_tag` |
| Rapporti | `get_hours_summary`, `get_hours_detail` |
| Fatturazione | `list_uninvoiced`, `mark_invoiced`, `clear_invoiced`, `list_invoices`, `set_invoice_reference`, `set_entries_invoice_reference` |
| Esportazione | `preview_export`, `export_hours` |
| Ore macchina | `record_machine_session`, `compare_machine_hours`, `list_machine_sessions`, `delete_machine_session`, `dismiss_uncovered_day`, `restore_uncovered_day` |
| Cartelle di lavoro | `list_folder_links`, `link_folder`, `unlink_folder_project`, `delete_folder_link`, `list_unlinked_folders`, `dismiss_temporary_folder`, `restore_temporary_folder` |
| Impostazioni e feste | `get_work_schedule`, `update_work_schedule`, `get_settings`, `update_settings` (lingua e Paese; `none` toglie il Paese), `list_holidays` (festività del Paese scelto) |

## Avanzamento dei progetti

Ogni progetto ha una fase (undici, da «Idea» a «Chiuso»; vuota = «Fase da assegnare») e l'ultima riga di stato con il prossimo
passo, scritte dalle sessioni di lavoro alla loro chiusura. Dall'MCP: `get_project_overview` (fase, classe di fatturazione,
cartelle, ultima attività, ore macchina e ore uomo delle ultime otto settimane, riga di stato; filtro `billingClass` HOURLY, FIXED o
NOT_BILLABLE), `record_project_status` (dalla cartella di lavoro o dal progetto), la fase in `add_project` e
`update_project`. Un progetto con voci fatturate non cambia cliente: `derive_project` ne crea una «versione 2» sotto il cliente
nuovo. La stessa panoramica esce da `GET /api/project-overview`, la derivazione da `POST /api/projects/{id}/derive`.

La pagina «Progetti» mostra gli stessi dati in tre viste, scelte nella riga dei filtri e ricordate nel browser: Settimane (mappa delle
otto settimane, con i progetti fermi da più tempo attenuati per gradi), Elenco (per ultima attività) e Fasi (una colonna per fase).
Per ogni progetto le ore sono quelle macchina se nelle otto settimane ce ne sono, altrimenti quelle uomo, con la fonte scritta; i
totali li dà il servizio. Nella stessa riga il filtro per fatturazione (tutti, a ore, a forfait, non fatturabili). Il clic su un
progetto apre la banda di dettaglio a destra, che resta aperta cambiando progetto e si chiude con Esc: riga di stato e prossimo passo
con la loro data, ore delle due serie, cartelle; fase e cliente si cambiano lì, salvati appena scelti, e se il servizio rifiuta il
cambio di cliente (voci fatturate) il pulsante «Deriva un progetto nuovo» crea la «versione 2».

## Diario

La pagina «Diario» mostra tutto ciò che è stato fatto su un progetto, scelti cliente e progetto (archiviati compresi), dalla voce più
recente, per mese solare, con lo stato di ogni voce e i totali in alto; si possono affiancare altri progetti dello stesso cliente.
Dall'MCP lo stesso contenuto con `get_project_diary` (uno o più progetti, filtro di stato `TO_INVOICE`, `INVOICED` o
`NOT_BILLABLE`); `list_entries` accetta anche più progetti
(`projectIds`). Dall'API: `GET /api/diary?projectIds=…`.

## Ore macchina

Il tempo lavorato dalle sessioni di Claude Code sul PC, per progetto e giorno, separato dalle ore uomo. Lo script
`strumenti/ore-macchina/ore_macchina.py` (Python 3.10 o successivo, solo libreria standard) lo misura dalle trascrizioni e lo
registra; ripeterlo non crea doppioni.

```powershell
python -I strumenti/ore-macchina/ore_macchina.py --dry-run
python -I strumenti/ore-macchina/ore_macchina.py --url http://127.0.0.1:5198
```

Il primo comando stampa le sessioni senza inviarle, il secondo le registra e mostra i giorni scoperti, con ore macchina e senza ore
uomo (mai per i progetti personali). Il confronto sta nella pagina «Ore macchina»; le cartelle di lavoro si abbinano a uno o più
progetti nella pagina «Cartelle di lavoro», o con `link_folder` (che aggiunge un progetto) e `unlink_folder_project`. Guida
completa: [`ore-macchina.md`](ore-macchina.md).

## API

Sta sotto `/api` ed è quella delle pagine: non ha versioni e può cambiare con loro. Gli avvisi dal vivo arrivano da `/api/events`, le ore
macchina stanno sotto `/api/machine-hours`, le festività in `GET /api/holidays?from=…&to=…`, lingua e Paese in `GET` e
`PATCH /api/settings`. L'elenco completo è in
`src/Oroclocco/Api/`.
