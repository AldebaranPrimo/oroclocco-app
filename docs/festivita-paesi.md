# Festività per Paese

Oroclocco mostra sul calendario le festività nazionali del Paese scelto nella pagina «Impostazioni» (o dall'MCP), con i
nomi nella lingua scelta; con «nessun Paese» non ne mostra. Le regole di ogni Paese stanno in un file JSON in
`src/Oroclocco/Holidays/`, compreso nel programma: per aggiungere un Paese basta un file e una nuova compilazione.

## Il file

Nome: il codice ISO 3166-1 del Paese, due lettere maiuscole, più `.json` (`IT.json`, `GB.json`). Esempio ridotto:

```json
{
  "country": "GB",
  "language": "en",
  "name": { "en": "United Kingdom", "it": "Regno Unito" },
  "sources": ["Banking and Financial Dealings Act 1971, consultato il 2026-12-21."],
  "holidays": [
    { "type": "fixed", "month": 12, "day": 25, "moveToMonday": true, "name": { "en": "Christmas Day", "it": "Natale" } },
    { "type": "easter", "offset": -2, "name": { "en": "Good Friday", "it": "Venerdì santo" } },
    { "type": "weekday", "month": 5, "weekday": 1, "n": -1, "name": { "en": "Spring bank holiday" } }
  ]
}
```

Campi del Paese:

| Campo | Obbligatorio | Significato |
|---|---|---|
| `country` | sì | lo stesso codice del nome del file |
| `language` | sì | codice della lingua del Paese (`it`, `en`, `de`): i nomi in questa lingua sono obbligatori e fanno da riserva |
| `name` | sì | nome del Paese per lingua; deve esserci almeno quello nella lingua del Paese |
| `sources` | no | le fonti consultate, con la data: leggi, gazzette ufficiali, siti dei governi |
| `holidays` | sì | l'elenco delle feste, almeno una |

Campi di una festa:

| Campo | Tipo di regola | Significato |
|---|---|---|
| `type` | tutti | `fixed` (giorno fisso), `easter` (giorni dalla Pasqua), `weekday` (n-esimo giorno della settimana di un mese) |
| `name` | tutti | nome breve per lingua, quello scritto sul giorno; obbligatorio nella lingua del Paese |
| `month` | `fixed`, `weekday` | mese, da 1 a 12 |
| `day` | `fixed` | giorno del mese; il 29 febbraio è ammesso e negli anni non bisestili la festa si salta |
| `offset` | `easter` | giorni dalla domenica di Pasqua gregoriana: 0 Pasqua, 1 il lunedì dopo, -2 il venerdì prima |
| `weekday` | `weekday` | giorno della settimana, da 1 (lunedì) a 7 (domenica) |
| `n` | `weekday` | quale nel mese: da 1 a 5, oppure -1 per l'ultimo; un quinto che quel mese non c'è si salta |
| `fromYear` | tutti, facoltativo | primo anno in cui la festa vale |
| `untilYear` | tutti, facoltativo | ultimo anno in cui la festa vale (feste soppresse) |
| `years` | tutti, facoltativo | elenco degli anni in cui la festa vale (feste di un anno solo); non si combina con `fromYear` e `untilYear` |
| `moveToMonday` | tutti, facoltativo | `true` se, cadendo di sabato o di domenica, la festa si osserva il lunedì dopo; se il lunedì è già festivo, il primo giorno feriale libero (Regno Unito 2027: Natale di sabato e Santo Stefano di domenica diventano il 27 e il 28 dicembre). La festa compare solo nel giorno osservato |

Più feste possono cadere nello stesso giorno (in Italia nel 2011 Pasquetta e Liberazione, il 25 aprile): compaiono tutte,
nell'ordine del file. Un campo che il tipo di regola non usa, o un campo con un nome sbagliato, è un errore.

## Controllo all'avvio

Il servizio legge e controlla tutti i file all'avvio. Un file sbagliato ferma il servizio con un messaggio che nomina il
file e la regola, nella lingua scelta, per esempio:

```text
File delle festività «GB.json» non valido: festività n. 3: «n» deve essere da 1 a 5, oppure -1 per l'ultimo del mese.
```

## Aggiungere un Paese

1. Copiare `src/Oroclocco/Holidays/IT.json` con il nome del Paese nuovo e riscriverne le feste, con i nomi almeno nella
   lingua del Paese e, se possibile, in tutte le lingue di Oroclocco (oggi `it` e `en`); in `sources` le fonti con la data.
2. Lanciare le prove (`dotnet test --solution Oroclocco.slnx`): la prova `Ships_valid_files_including_italy` carica tutti
   i file e fallisce con lo stesso messaggio dell'avvio. Conviene aggiungere a `HolidayCalendarTests.cs` una prova con le
   date di un anno noto, prese da una fonte ufficiale.
3. Compilare di nuovo il servizio o l'immagine: il Paese compare da sé nell'elenco della pagina «Impostazioni» e
   dell'MCP, con il nome nella lingua scelta.

## Limiti dichiarati

- **Pasqua ortodossa** (Grecia, Romania, Serbia…): non c'è un tipo di regola; le feste che ne dipendono non si possono
  scrivere.
- **Feste regionali o locali** (Länder tedeschi, comunità autonome spagnole, santo patrono di una città): un file vale
  per tutto il Paese, quindi restano fuori.
- **Spostamenti diversi dal lunedì dopo**: per esempio negli Stati Uniti una festa di sabato si osserva il venerdì prima;
  `moveToMonday` sposta solo in avanti, e il fine settimana è sempre sabato e domenica.
- **Feste che dipendono da altri calendari** (lunare islamico, ebraico, cinese) o da decisioni annuali del governo: solo
  con una regola `fixed` per ogni anno, ciascuna con il suo `years`, aggiornando il file.
- Le date si calcolano per gli anni dal 2 al 9998.
