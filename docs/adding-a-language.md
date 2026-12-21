# Adding a language

Oroclocco ships in Italian (`it`) and English (`en`). A new language needs no new code: only text files and one line in
two lists. This guide uses French (`fr`, culture `fr-FR`) as the example; replace it with your language code (ISO 639-1, two
lowercase letters). Italian version: [`aggiungere-una-lingua.md`](aggiungere-una-lingua.md).

English is the fallback everywhere: a text missing in your language shows up in English instead of breaking the page. Start
from the English files, so you translate the reference wording. One exception on the pages: they start in Italian and switch
to the saved language as soon as they read the settings, so if the settings cannot be read at start-up (service not
answering) they stay in Italian until the next successful reading (`STARTUP_LANGUAGE` in `web/src/i18n.ts`).

## 1. Pages

1. Copy the folder `web/src/locales/en/` to `web/src/locales/fr/` and translate the values of every file, keeping keys and
   placeholders in braces (`{n}`, `{amount}`, `{0}`) unchanged. There is one file per area (`calendar.json`, `export.json`,
   `settings.json`…); the files are picked up by themselves, no list to update.
2. The texts of the OpenVue components (drop-downs with a filter, dialogs) are in `common.json`, under `openvue`; the `{0}` in
   them is filled in by OpenVue.
3. Add the language to `LANGUAGES` in `web/src/i18n.ts`, with the `Intl` culture (dates, numbers, sorting) and the
   FullCalendar locale, imported at the top of the file:

   ```ts
   import frCalendar from '@fullcalendar/vue3/locales/fr'

   const LANGUAGES: Record<string, { intl: string; calendar: CalendarLocale }> = {
     it: { intl: 'it-IT', calendar: itCalendar },
     en: { intl: 'en-GB', calendar: enGbCalendar },
     fr: { intl: 'fr-FR', calendar: frCalendar },
   }
   ```

   The FullCalendar locales are already in the `@fullcalendar/vue3` package (`node_modules/@fullcalendar/vue3/locales/`): no
   new dependency. Number input on the pages reads the thousands and decimal separators of the `Intl` culture by itself.

Plural forms use the vue-i18n pipe syntax: `"{n} entry | {n} entries"` (singular | plural) or `"no entries | one entry | {n}
entries"` (zero | one | more). A language with other plural rules (Polish, Russian…) needs a rule function in the
`pluralRules` option of `createI18n` in `web/src/i18n.ts`
([vue-i18n guide](https://vue-i18n.intlify.dev/guide/essentials/pluralization.html)).

## 2. Service

1. In `src/Oroclocco/Resources/`, copy each English file to a file with the language code before `.resx`, and translate the
   values:

   | English file (fallback) | New file | What it holds |
   |---|---|---|
   | `Texts.resx` | `Texts.fr.resx` | settings, holidays, working hours, app manifest, command line |
   | `ExportTexts.resx` | `ExportTexts.fr.resx` | the Excel file for the client, file names, export and invoicing messages |
   | `DomainTexts.resx` | `DomainTexts.fr.resx` | the messages of the rules: entries, timer, clients, projects, machine hours |
   | `McpTexts.resx` | `McpTexts.fr.resx` | the texts the MCP tools return (confirmations) |

   Keep the `name` of every `data` element and the placeholders `{0}`, `{1}` unchanged. Read the `comment` elements: some
   values are formats, not sentences (for example `Format_Date`, a .NET date format, and `Format_ExcelDate`, an Excel number
   format, to keep in step; the sheet name has at most 31 characters). The project picks up new `.resx` files by itself.
2. Add the language to `All` in `src/Oroclocco/Localization/Languages.cs`: the code saved in the settings, the .NET culture
   of the texts and the language name written in the language itself, as the «Settings» page lists it:

   ```csharp
   new("fr", "fr-FR", "Français"),
   ```

   Only this list decides which languages can be chosen, from the «Settings» page and from the MCP tool `update_settings`.
   The culture sets the texts and the number separators of the messages and of the Excel file; dates and numbers stored, in
   the API and in the MCP stay in the invariant culture.
3. MCP tool names, descriptions and parameter values stay in English for every language: they are not translated.

Plural forms: the service has pairs of keys, one for exactly 1 and one for any other number (`FixedFee_Day` and
`FixedFee_Days`, `FixedFee_Hour` and `FixedFee_Hours`, `Project_NotFound` and `Projects_NotFound`,
`Project_ClientChangeOne` and `Project_ClientChangeMany`). The choice is made in the code. That is enough for Italian and
English; a language with more plural forms, or with the singular also for 0 and 1.5 (French), cannot be expressed by
translation alone: it needs a plural rule per language in the code (see the comment in `src/Oroclocco/Domain/FixedFee.cs`).

## 3. Holiday names

Each country file in `src/Oroclocco/Holidays/` (today `IT.json`) has the name of the country and of every holiday by
language. Add your language to each `name`: `"name": { "it": "Natale", "en": "Christmas Day", "fr": "Noël" }`. Without it,
the name in the country's own language is shown.

## 4. Machine hours script

Copy `strumenti/ore-macchina/locales/en.json` to `strumenti/ore-macchina/locales/fr.json` and translate the values, keeping
keys and placeholders in braces (`{sessions}`, `{duration:>12}`: the part after the colon is a Python format, to keep as it
is). The `_about` key is a note for translators. The script has no plural forms: write the sentences so that they read well
with any number. It chooses the language from the `OROCLOCCO_LANGUAGE` variable, otherwise from the one saved in the
service, otherwise from the system; a language without a file falls back to English.

## 5. Checks and rebuild

```powershell
dotnet test --solution Oroclocco.slnx
```

```powershell
python -I -m unittest discover -s strumenti/ore-macchina -p "test_*.py"
```

```powershell
Push-Location web; npm run typecheck; npm run build; Pop-Location; dotnet build
```

- The service tests (`LocalizationTests`) check that every `.resx` file has the translation for every language in
  `Languages.cs`, with the same keys and the same placeholders as the English file, and that each one is found.
- The script test checks that every file in `locales/` has the keys and placeholders of the Italian one.
- The page files have no automatic check: compare them with the English ones. A missing key shows the English text.

Then choose the language in the «Settings» page (or with `update_settings`, `language` = `fr`) and go through the pages: the
calendar, the export with its Excel file, an error message (for example moving an invoiced entry). With a container, build
the image again: the translations and the holiday files go into it without extra steps.

## Adding a country

Holidays by country are a separate file in `src/Oroclocco/Holidays/`, with its own rules and checks: see
[`holidays-by-country.md`](holidays-by-country.md) (Italian version: [`festivita-paesi.md`](festivita-paesi.md)).
