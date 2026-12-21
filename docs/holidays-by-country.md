# Holidays by country

Oroclocco shows on the calendar the national holidays of the country chosen in the «Settings» page (or from the MCP), with
their names in the chosen language; with «no country» it shows none. The rules of each country are in a JSON file in
`src/Oroclocco/Holidays/`, built into the program: adding a country takes one file and a new build. Italian version:
[`festivita-paesi.md`](festivita-paesi.md).

## The file

Name: the ISO 3166-1 code of the country, two capital letters, plus `.json` (`IT.json`, `GB.json`). A shortened example:

```json
{
  "country": "GB",
  "language": "en",
  "name": { "en": "United Kingdom", "it": "Regno Unito" },
  "sources": ["Banking and Financial Dealings Act 1971, consulted on 2026-12-21."],
  "holidays": [
    { "type": "fixed", "month": 12, "day": 25, "moveToMonday": true, "name": { "en": "Christmas Day", "it": "Natale" } },
    { "type": "easter", "offset": -2, "name": { "en": "Good Friday", "it": "Venerdì santo" } },
    { "type": "weekday", "month": 5, "weekday": 1, "n": -1, "name": { "en": "Spring bank holiday" } }
  ]
}
```

Country fields:

| Field | Required | Meaning |
|---|---|---|
| `country` | yes | the same code as the file name |
| `language` | yes | code of the country's language (`it`, `en`, `de`): names in this language are required and act as the fallback |
| `name` | yes | name of the country by language; at least the one in the country's language must be there |
| `sources` | no | the sources consulted, with the date: laws, official gazettes, government websites |
| `holidays` | yes | the list of holidays, at least one |

Holiday fields:

| Field | Rule type | Meaning |
|---|---|---|
| `type` | all | `fixed` (fixed day), `easter` (days from Easter), `weekday` (nth day of the week of a month) |
| `name` | all | short name by language, the one written on the day; required in the country's language |
| `month` | `fixed`, `weekday` | month, from 1 to 12 |
| `day` | `fixed` | day of the month; 29 February is allowed, and in non-leap years the holiday is skipped |
| `offset` | `easter` | days from Gregorian Easter Sunday: 0 Easter, 1 the Monday after, -2 the Friday before |
| `weekday` | `weekday` | day of the week, from 1 (Monday) to 7 (Sunday) |
| `n` | `weekday` | which one in the month: from 1 to 5, or -1 for the last; a fifth one that the month does not have is skipped |
| `fromYear` | all, optional | first year in which the holiday applies |
| `untilYear` | all, optional | last year in which the holiday applies (abolished holidays) |
| `years` | all, optional | list of the years in which the holiday applies (one-off holidays); not combined with `fromYear` and `untilYear` |
| `moveToMonday` | all, optional | `true` if, falling on a Saturday or a Sunday, the holiday is observed on the following Monday; if that Monday is already a holiday, on the first free working day (United Kingdom 2027: Christmas Day on a Saturday and Boxing Day on a Sunday become 27 and 28 December). The holiday appears only on the observed day |

Several holidays can fall on the same day (in Italy in 2011 Easter Monday and Liberation Day, 25 April): they all appear, in
the order of the file. A field that the rule type does not use, or a field with a wrong name, is an error.

## Check at start-up

The service reads and checks every file at start-up. A wrong file stops the service with a message naming the file and the
rule, in the chosen language, for example:

```text
Invalid holiday file «GB.json»: holiday no. 3: «n» must be from 1 to 5, or -1 for the last one of the month.
```

## Adding a country

1. Copy `src/Oroclocco/Holidays/IT.json` under the name of the new country and rewrite its holidays, with the names at least
   in the country's language and, if possible, in every language of Oroclocco (today `it` and `en`); in `sources` the
   sources with the date.
2. Run the tests (`dotnet test --solution Oroclocco.slnx`): the test `Ships_valid_files_including_italy` loads every file
   and fails with the same message as the start-up. It is worth adding to `HolidayCalendarTests.cs` a test with the dates of
   a known year, taken from an official source.
3. Build the service or the image again: the country appears by itself in the list of the «Settings» page and of the MCP,
   with its name in the chosen language.

## Stated limits

- **Orthodox Easter** (Greece, Romania, Serbia…): there is no rule type for it; the holidays that depend on it cannot be
  written.
- **Regional or local holidays** (German Länder, Spanish autonomous communities, a city's patron saint): a file applies to
  the whole country, so they stay out.
- **Shifts other than to the following Monday**: in the United States, for example, a holiday on a Saturday is observed
  on the Friday before; `moveToMonday` only moves forward, and the weekend is always Saturday and Sunday.
- **Holidays that depend on other calendars** (Islamic lunar, Hebrew, Chinese) or on yearly government decisions: only with
  a `fixed` rule for each year, each with its own `years`, updating the file.
- Dates are computed for the years from 2 to 9998.
