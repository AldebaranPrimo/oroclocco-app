<p align="center">
  <img src="docs/logo/oroclocco-app.svg" width="112" alt="Oroclocco icon: a clock with legs, running">
</p>

<h1 align="center">Oroclocco</h1>

<p align="center"><b>English</b> · <a href="README.it.md">Italiano</a></p>

<p align="center">
  <b>A time log you can simply talk to.</b><br>
  Tell Claude what you worked on and for how long; at the end of the month it tells you what to invoice, and prepares the
  Excel file for the client. A calendar is there too, for when you would rather drag than type.
</p>

<p align="center">
  <img src="docs/immagini/en/mcp-conversation.png" width="820" alt="A conversation in Claude Code: the user asks to log two and a half hours on the cake orders, Claude calls the add_entry tool and confirms; then the user asks how many hours are left to invoice, Claude calls list_uninvoiced and answers with a table by client and project">
</p>

<p align="center"><sub>A real Claude Code session (<code>claude -p</code>) on the demo instance started with <code>node scripts/schermate.mjs --demo en</code>. Clients, projects, hours and amounts in every picture are made up.</sub></p>

Oroclocco is a small program for **one person** who works for several clients: a freelancer, a consultant, a developer. It
keeps track of the hours, knows the rates, remembers what has already been invoiced and never lets you change it by
mistake. It runs on your own PC or on a little server at home, with all the data in a single file.

What makes it different is that it is also an **[MCP](https://modelcontextprotocol.io) server**: Claude (Claude Code,
Claude Desktop or any other program that speaks MCP) can do everything the pages do, under exactly the same rules. You
can keep your hours without ever opening a page.

## Talking to it

You write in plain words, in your own language; Claude picks the right tools and tells you what it did. Some examples, all
with the same made-up data as the pictures:

| You say | What happens |
|---|---|
| “Log 2.5 hours this morning from 9 on the cake orders” | A new entry appears, also in any calendar page already open |
| “Start the timer on the greenhouse sensors” … “stop it” | The time runs until you ask to stop it |
| “Move yesterday's meeting at the museum to 2 pm and add a note: bring the plans” | The entry is changed, the note stays internal |
| “How many hours do I have to invoice, and for whom?” | The list by client and project, with dates and amounts |
| “Prepare the November Excel for the pastry shop” | The file is ready; nothing is marked as invoiced yet |
| “OK, that one is for the invoice, number 36” | The entries in the file become invoiced and locked |
| “Where does the visitor guide stand?” | Phase, last status line, next step, hours of the last eight weeks |
| “Show me everything done on the website, month by month” | The project diary |
| “Did Claude work on something I forgot to log this week?” | The days with machine hours and no hours of yours |
| “Switch to Italian and show the Italian holidays” | Pages, messages and Excel files change language |

### The tools

The service offers 59 tools. Their names and descriptions are in English for everyone; the replies (confirmations, error
messages) follow the language chosen in the settings. The full list, with the API of the pages, is in
[Pages, MCP tools and API](docs/mcp-and-api.md#mcp-tools).

| Group | Tools |
|---|---|
| Entries and timer | `list_entries`, `add_entry`, `update_entry`, `delete_entry`, `start_timer`, `stop_timer`, `get_timer` |
| Clients | `list_clients`, `add_client`, `update_client`, `archive_client`, `delete_client` |
| Projects | `list_projects`, `add_project`, `update_project`, `derive_project`, `archive_project`, `delete_project` |
| Tasks and tags | `list_tasks`, `add_task`, `update_task`, `archive_task`, `delete_task`, `list_tags`, `add_tag`, `update_tag`, `archive_tag`, `delete_tag` |
| Reports | `get_hours_summary`, `get_hours_detail` |
| Invoicing and Excel export | `list_uninvoiced`, `preview_export`, `export_hours`, `mark_invoiced`, `clear_invoiced`, `list_invoices`, `set_invoice_reference`, `set_entries_invoice_reference` |
| Project status and diary | `get_project_overview`, `record_project_status`, `get_project_diary` |
| Machine hours | `record_machine_session`, `compare_machine_hours`, `list_machine_sessions`, `delete_machine_session`, `dismiss_uncovered_day`, `restore_uncovered_day`, `list_folder_links`, `link_folder`, `unlink_folder_project`, `delete_folder_link`, `list_unlinked_folders`, `dismiss_temporary_folder`, `restore_temporary_folder` |
| Holidays and settings | `get_settings`, `update_settings`, `list_holidays`, `get_work_schedule`, `update_work_schedule` |

### The same rules for pages and Claude

The rules live in one place inside the service, and both the pages and the MCP go through them. Claude cannot do anything
the pages would refuse:

- **An invoiced entry is locked.** It cannot be changed, moved or deleted, neither from the calendar nor by Claude, until
  the invoiced mark is removed on purpose (`clear_invoiced`). The only thing you can still add is the invoice reference.
- **Trying is free.** Previews and downloads of the Excel file change nothing. Entries become invoiced in two ways only:
  an export confirmed “for the invoice”, which marks exactly the entries in the file, or `mark_invoiced` with
  `confirm`, which marks the entries of one project in a period (without `confirm` it only shows what it would mark).
- **The internal note stays internal**: Claude and the pages see it, the files for the client never do.
- A project with invoiced hours does not change client: `derive_project` creates a “version 2” under the new client.

### Connecting Claude

**Claude Code**, with the service on the same PC:

```powershell
claude mcp add --transport http --scope user oroclocco http://127.0.0.1:5198/mcp
```

From another PC of the house use the server address instead of `127.0.0.1` (see *Using it from other devices* below).

**Claude Desktop** reaches it through the `mcp-remote` bridge (it needs [Node.js](https://nodejs.org)). Add this to its
configuration file, `claude_desktop_config.json`, with Claude Desktop **completely closed** (otherwise it may overwrite the
file when it quits), then start it again:

```json
{
  "mcpServers": {
    "oroclocco": { "command": "npx", "args": ["-y", "mcp-remote", "http://127.0.0.1:5198/mcp"] }
  }
}
```

The bridge accepts a plain `http` address only for `localhost`: for a server elsewhere in the house add `"--allow-http"`
after the address.

**Any other MCP client**: the service speaks MCP over streamable HTTP at `/mcp`, with no login. After an update that adds
tools, reconnect the session so that the client sees them.

## The pages

### Calendar

Drag on the calendar to create an entry, then move it or stretch it. Each entry has a project, a description and, if
needed, some tags and an internal note. Two totals are always at the top: the hours billed by the hour and the hours of
all entries.

<p align="center"><img src="docs/immagini/en/calendar-week.png" width="820" alt="A week in the calendar: each block is a piece of work in the client's colour, with its hours and a euro sign when it is billable"></p>

- **Clear at a glance**: the colour is the client's, **€** means billed by the hour, the parcel a fixed-price job, the
  dashed border hours that are not invoiced, the little house a personal project.
- **National holidays** are marked automatically, and the hours outside your working time are darker.
- **Open pages update themselves** when something changes elsewhere, for example when Claude logs an entry.

<p align="center"><img src="docs/immagini/en/calendar-month.png" width="820" alt="The month view of December, with two public holidays marked"></p>

It works from a phone too, in the browser.

<p align="center"><img src="docs/immagini/en/phone.png" width="260" alt="One day of the calendar on a phone"></p>

### Export and invoices

The «Export» page gathers the hours by client and project, with rate and amount, and turns them into an Excel file for the
client. Download it as many times as you like: it is a trial and changes nothing. With **Export for invoice** the entries
in the file become invoiced.

<p align="center"><img src="docs/immagini/en/export-table.png" width="820" alt="The Export page: filters at the top, then hours, rate and amount by client and project, and the buttons to download the file"></p>

The chart shows one column per day and one block per entry; those already invoiced are striped, with a padlock.

<p align="center"><img src="docs/immagini/en/export-chart.png" width="820" alt="The November chart: one column per day; invoiced entries are striped with a padlock"></p>

Rates are set on the client and apply to its projects, unless a project has its own. A fixed-price job has a fixed amount:
the hours are logged anyway, to know what it really cost. The «Invoiced hours» page keeps every count used for an invoice,
ready to download again.

<p align="center"><img src="docs/immagini/en/invoices.png" width="820" alt="The Invoiced hours page: one row per invoice, with date, reference, client, hours and amount"></p>

### Where the projects stand

The «Projects» page shows the last eight weeks: where work happened, what is stalled and for how long, and for each
project its phase, the latest status line and the next step. Claude can write that status line at the end of a work
session (`record_project_status`).

<p align="center"><img src="docs/immagini/en/projects.png" width="820" alt="The Projects page: one row per project with the hours of each week, and on the right the details of the selected one"></p>

The «Diary» tells everything done on a project, month by month, with what is still to invoice.

<p align="center"><img src="docs/immagini/en/diary.png" width="820" alt="The Diary of the cake orders project: totals at the top, then the entries of December"></p>

### Machine hours

If you work with Claude Code, a small Python script reads its local transcripts and records how long Claude really
worked on each project: the **machine hours**. They stay separate from your hours and never end up in a file for the
client. They also work as a reminder: if on some day Claude worked on a project and nobody logged any hours, Oroclocco
points it out. [How they are measured](docs/machine-hours.md).

<p align="center"><img src="docs/immagini/en/machine-hours.png" width="820" alt="The Machine hours page: machine hours and human hours per project, with one uncovered day"></p>

### Languages, countries and settings

Oroclocco speaks English and Italian: pages, messages, answers given to Claude and the Excel files follow the language
chosen in the «Settings» page, or by asking Claude (`update_settings`). The same page sets the country whose holidays are
shown, Italy for now, or none, and your working hours. A new log starts in English and without holidays.

<p align="center"><img src="docs/immagini/en/settings.png" width="560" alt="The Settings page: language, country for holidays and working hours"></p>

Another language or another country is added by copying and translating a few files, without touching the code:
[Adding a language](docs/adding-a-language.md) (with a section on countries) and
[Holidays by country](docs/holidays-by-country.md).

## What it does not do, and its limits

- **It is for one person.** No users, groups, permissions or approvals.
- **It does not ask for a password: never put it on the internet.** Anyone who reaches the address can read and change
  everything, MCP included. It is meant for your own PC or your home network.
- **It does not issue invoices.** It tells you which hours to invoice and remembers which ones already are; numbers, VAT
  and documents stay with your invoicing program.
- **Amounts already invoiced are recalculated** with the current rate: if you change a rate, they change in the
  «Invoiced hours» page too.
- **The timer starts and stops only from Claude**; from the pages, hours are written on the calendar.
- **It does not round hours** and does not correct several entries at once from the pages.
- **Two languages and one currency**: English or Italian, always in euros. Holidays are the national ones of the countries
  that have their file, today only Italy; no regional holidays, nor those tied to Orthodox Easter.
- **Backups sit next to the data**: one a day, the last 14. If the disk breaks both are lost, so now and then copy the
  folder somewhere else.
- **Some conveniences need an `https` address** (or the PC it runs on), because the browser allows them only there:
  notifications, the badge on the icon and the «Copy summary» button.
- **Machine hours** work only with Claude Code and are read from its transcripts, whose format is not documented and may
  change.

## Installing it

There are two ways: a container, to keep it always on, or building it, to try it or change it. First get the code:

```powershell
git clone https://github.com/AldebaranPrimo/oroclocco-app.git oroclocco
cd oroclocco
```

### With a container

All you need is Docker, or a compatible program. So far it has been tried on 64-bit Linux (amd64).

```powershell
docker build -t oroclocco --build-arg OROCLOCCO_VERSION=1 .
```

```powershell
docker run -d --name oroclocco --restart unless-stopped -p 127.0.0.1:5198:5198 -v oroclocco-data:/data oroclocco
```

Then open <http://127.0.0.1:5198/>. The number passed in `OROCLOCCO_VERSION` appears at the bottom of the menu: raising it
with every new image lets the pages left open notice the update. The data (`/data`) must be on a disk of the machine,
never on a network folder.

### Using it from other devices

Remove `127.0.0.1:` from the port and say by which name or address the service is reached, adding
`-e "AllowedHosts=server-name;localhost"`. If there is an `https` address in front of it, you also need
`-e "OROCLOCCO_ORIGINS=https://chosen-address"`, otherwise the pages can read but not save. Claude then connects to
`http://server-name:5198/mcp`.

### Building it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Node.js](https://nodejs.org) 24 or
later. The SDK must be of the 10.0.4xx band: `global.json` asks for 10.0.402 with `rollForward: latestPatch`, so any
later patch of the same band works, but not a 10.0.1xx or 10.0.5xx SDK
([how `rollForward` works](https://learn.microsoft.com/en-us/dotnet/core/tools/global-json#rollforward)).

```powershell
Push-Location web; npm ci; npm run build; Pop-Location; dotnet build
```

```powershell
$env:OROCLOCCO_DB = "$PWD/dati/oroclocco.db"
dotnet run --project src/Oroclocco
```

The calendar is at <http://127.0.0.1:5198/>. On the first start the log is empty and in English: choose language and
holiday country in «Settings», then add your clients («Clients») and projects («Project registry»), or simply ask Claude to
do it.

### Bringing hours over from Clockify

With a Clockify API key, which is only read from:

```powershell
$env:OROCLOCCO_CLOCKIFY_KEY = "your-key"
$env:OROCLOCCO_DB = "$PWD/dati/oroclocco.db"
dotnet run --project src/Oroclocco -- import-clockify
```

It can be repeated without creating duplicates. Beware: each time, the entries not yet invoiced go back to how they are on
Clockify, so corrections made here to those entries are lost.

### Settings

Environment variables, all optional. Language and country are not here: they are chosen in «Settings» or through Claude.

| Variable | What it sets | If missing |
|---|---|---|
| `OROCLOCCO_DB` | the data file, on a local disk | `dati/oroclocco.db` |
| `OROCLOCCO_EXPORTS` | where the Excel files prepared through Claude are saved | `esportazioni` |
| `OROCLOCCO_BACKUPS` | where the backups go | `copie`, next to the data |
| `OROCLOCCO_TIMEZONE` | the time zone | `Europe/Rome` |
| `AllowedHosts` | names and addresses it can be reached by, separated by semicolons | only the PC it runs on |
| `OROCLOCCO_ORIGINS` | other addresses the pages can save from, separated by commas | none |
| `OROCLOCCO_VERSION` | the version number announced to the pages | development version |
| `OROCLOCCO_CLOCKIFY_KEY` | the Clockify key | needed only to import |

## How it is built

A single program, with the data in a single SQLite file. The rules live in one place: pages, Claude and the machine hours
script all go through them.

```mermaid
flowchart LR
  browser[Calendar and pages] -->|API| rules{{Rules}}
  claude[Claude or another MCP client] -->|MCP| rules
  script[Machine hours script] -->|API| rules
  rules --> data[(SQLite file)]
  rules --> excel[Excel for the client]
  data -->|every day| backups[(Backups)]
  rules -.->|live notices| browser
```

Service in .NET 10 with the official MCP C# SDK, Dapper and ClosedXML; pages in Vue 3 and TypeScript, with FullCalendar,
OpenVue and vue-i18n; machine hours script in Python, standard library only. The code comments are in Italian.

| Folder | What it holds |
|---|---|
| `src/Oroclocco/Domain` | the rules: entries, projects, rates, export, machine hours |
| `src/Oroclocco/Mcp`, `src/Oroclocco/Api` | the tools for Claude and the API of the pages, with no rules of their own |
| `src/Oroclocco/Data`, `src/Oroclocco/Import` | storage, backups, import from Clockify |
| `src/Oroclocco/Resources`, `web/src/locales` | the texts of the service and of the pages, one file per language |
| `src/Oroclocco/Holidays` | the holidays, one file per country |
| `web` | the calendar and the other pages |
| `strumenti/ore-macchina` | the Python script that measures machine hours |
| `tests`, `web/tests` | service tests and browser tests |
| `docs` | guides: pages, MCP and API; machine hours; languages and countries |

### Development

Besides .NET and Node.js you need Python 3.10 or later and Playwright. Tests of the service, of the pages (after building)
and of the script:

```powershell
dotnet test --solution Oroclocco.slnx
```

```powershell
Push-Location web; npx playwright install chromium; npm test; Pop-Location
```

```powershell
python -I -m unittest discover -s strumenti/ore-macchina -p "test_*.py"
```

The tests use a temporary store, never real data. The pictures of this page are made the same way, with invented data, and
are redone with `node scripts/schermate.mjs` in `web` (after building); `node scripts/schermate.mjs --demo en` instead
leaves a demo instance running, to try the MCP with a real client.

## Why the name

Oroclocco is a made-up name, a blend of «orologio» (Italian for clock) and «clock».

## Licence

[MIT](LICENSE) © 2026 Marco Preti. Oroclocco is a personal project, not affiliated with Clockify or Anthropic.
