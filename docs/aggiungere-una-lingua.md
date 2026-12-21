# Aggiungere una lingua

Oroclocco esce in italiano (`it`) e in inglese (`en`). Una lingua nuova non chiede codice nuovo: solo file di testo e una
riga in due elenchi. La guida usa come esempio il francese (`fr`, cultura `fr-FR`); al suo posto va il codice della propria
lingua (ISO 639-1, due lettere minuscole). Versione inglese: [`adding-a-language.md`](adding-a-language.md).

L'inglese fa da riserva ovunque: un testo che manca nella lingua nuova compare in inglese, senza rompere la pagina. Conviene
partire dai file inglesi, così si traduce il testo di riferimento. Un'eccezione nelle pagine: partono in italiano e passano
alla lingua salvata appena leggono le impostazioni, quindi se all'avvio le impostazioni non si leggono (servizio che non
risponde) restano in italiano fino alla prossima lettura riuscita (`STARTUP_LANGUAGE` in `web/src/i18n.ts`).

## 1. Pagine

1. Copiare la cartella `web/src/locales/en/` in `web/src/locales/fr/` e tradurre i valori di ogni file, lasciando invariati
   chiavi e segnaposto fra graffe (`{n}`, `{amount}`, `{0}`). C'è un file per area (`calendar.json`, `export.json`,
   `settings.json`…); i file si caricano da soli, senza elenchi da aggiornare.
2. I testi dei componenti di OpenVue (tendine con filtro, finestre) stanno in `common.json`, alla voce `openvue`; il `{0}`
   che contengono lo riempie OpenVue.
3. Aggiungere la lingua a `LANGUAGES` in `web/src/i18n.ts`, con la cultura di `Intl` (date, numeri, ordinamenti) e la lingua
   di FullCalendar, importata in testa al file:

   ```ts
   import frCalendar from '@fullcalendar/vue3/locales/fr'

   const LANGUAGES: Record<string, { intl: string; calendar: CalendarLocale }> = {
     it: { intl: 'it-IT', calendar: itCalendar },
     en: { intl: 'en-GB', calendar: enGbCalendar },
     fr: { intl: 'fr-FR', calendar: frCalendar },
   }
   ```

   Le lingue di FullCalendar sono già nel pacchetto `@fullcalendar/vue3` (`node_modules/@fullcalendar/vue3/locales/`):
   nessuna dipendenza nuova. I numeri scritti nelle pagine si leggono da soli con i separatori delle migliaia e dei decimali
   della cultura di `Intl`.

Plurali: sintassi a barre di vue-i18n, `"{n} voce | {n} voci"` (singolare | plurale) oppure `"nessuna voce | una voce | {n}
voci"` (zero | uno | più). Una lingua con altre regole dei plurali (polacco, russo…) chiede una funzione nell'opzione
`pluralRules` di `createI18n` in `web/src/i18n.ts`
([guida di vue-i18n](https://vue-i18n.intlify.dev/guide/essentials/pluralization.html)).

## 2. Servizio

1. In `src/Oroclocco/Resources/` copiare ogni file inglese in un file con il codice della lingua prima di `.resx`, e
   tradurne i valori:

   | File inglese (riserva) | File nuovo | Cosa contiene |
   |---|---|---|
   | `Texts.resx` | `Texts.fr.resx` | impostazioni, festività, orario di lavoro, manifest dell'app, riga di comando |
   | `ExportTexts.resx` | `ExportTexts.fr.resx` | il file Excel per il cliente, i nomi dei file, i messaggi di esportazione e fatturazione |
   | `DomainTexts.resx` | `DomainTexts.fr.resx` | i messaggi delle regole: voci, timer, clienti, progetti, ore macchina |
   | `McpTexts.resx` | `McpTexts.fr.resx` | i testi che restituiscono gli strumenti MCP (conferme) |

   Il `name` di ogni elemento `data` e i segnaposto `{0}`, `{1}` restano invariati. Vanno letti gli elementi `comment`:
   alcuni valori sono formati, non frasi (per esempio `Format_Date`, un formato di data di .NET, e `Format_ExcelDate`, un
   formato numerico di Excel, da tenere allineati; il nome del foglio ha al più 31 caratteri). Il progetto prende da sé i
   file `.resx` nuovi.
2. Aggiungere la lingua a `All` in `src/Oroclocco/Localization/Languages.cs`: il codice salvato nelle impostazioni, la
   cultura .NET dei testi e il nome della lingua scritto nella lingua stessa, come lo elenca la pagina «Impostazioni»:

   ```csharp
   new("fr", "fr-FR", "Français"),
   ```

   È solo questo elenco a decidere quali lingue si possono scegliere, dalla pagina «Impostazioni» e dallo strumento MCP
   `update_settings`. La cultura decide i testi e i separatori dei numeri dei messaggi e del file Excel; date e numeri
   salvati, nell'API e nell'MCP restano in cultura invariante.
3. Nomi, descrizioni e valori dei parametri degli strumenti MCP restano in inglese per ogni lingua: non si traducono.

Plurali: il servizio ha coppie di chiavi, una per la quantità 1 e una per ogni altro numero (`FixedFee_Day` e
`FixedFee_Days`, `FixedFee_Hour` e `FixedFee_Hours`, `Project_NotFound` e `Projects_NotFound`,
`Project_ClientChangeOne` e `Project_ClientChangeMany`). La scelta la fa il codice. Basta per italiano e inglese; una
lingua con più forme di plurale, o con il singolare anche per 0 e 1,5 (il francese), non si esprime con la sola traduzione:
serve una regola dei plurali per lingua nel codice (commento in `src/Oroclocco/Domain/FixedFee.cs`).

## 3. Nomi delle festività

Ogni file di Paese in `src/Oroclocco/Holidays/` (oggi `IT.json`) ha il nome del Paese e di ogni festa per lingua. La lingua
nuova si aggiunge a ogni `name`: `"name": { "it": "Natale", "en": "Christmas Day", "fr": "Noël" }`. Se manca, compare il
nome nella lingua del Paese.

## 4. Script delle ore macchina

Copiare `strumenti/ore-macchina/locales/en.json` in `strumenti/ore-macchina/locales/fr.json` e tradurne i valori, lasciando
invariati chiavi e segnaposto fra graffe (`{sessions}`, `{duration:>12}`: la parte dopo i due punti è un formato di Python,
da lasciare com'è). La chiave `_about` è una nota per chi traduce. Lo script non ha forme plurali: le frasi vanno scritte
in modo che si leggano bene con qualunque numero. La lingua la sceglie dalla variabile `OROCLOCCO_LANGUAGE`, altrimenti da
quella salvata nel servizio, altrimenti da quella del sistema; una lingua senza file ricade sull'inglese.

## 5. Controlli e nuova compilazione

```powershell
dotnet test --solution Oroclocco.slnx
```

```powershell
python -I -m unittest discover -s strumenti/ore-macchina -p "test_*.py"
```

```powershell
Push-Location web; npm run typecheck; npm run build; Pop-Location; dotnet build
```

- Le prove del servizio (`LocalizationTests`) controllano che ogni file `.resx` abbia la traduzione per ogni lingua di
  `Languages.cs`, con le stesse chiavi e gli stessi segnaposto del file inglese, e che ciascuna si trovi.
- La prova dello script controlla che ogni file di `locales/` abbia le chiavi e i segnaposto di quello italiano.
- I file delle pagine non hanno un controllo automatico: vanno confrontati con quelli inglesi. Una chiave mancante mostra
  il testo inglese.

Poi si sceglie la lingua nella pagina «Impostazioni» (o con `update_settings`, `language` = `fr`) e si passano le pagine:
il calendario, l'esportazione con il suo file Excel, un messaggio d'errore (per esempio lo spostamento di una voce
fatturata). Con il contenitore si ricostruisce l'immagine: traduzioni e file delle festività ci entrano senza passi in più.

## Aggiungere un Paese

Le festività per Paese sono un file a parte in `src/Oroclocco/Holidays/`, con regole e controlli propri: si veda
[`festivita-paesi.md`](festivita-paesi.md).
