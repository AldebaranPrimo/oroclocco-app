# Pages, MCP tools and API

The details of what the [README](../README.md) tells in short. Pages, MCP and API use the same services and therefore the
same rules; the MCP has at least every function of the pages. Italian version: [`pagine-mcp-api.md`](pagine-mcp-api.md).

## MCP tools

The service answers at `/mcp`. Each tool describes its own parameters. With Claude Code it is connected with the command in
the README; elsewhere this configuration is enough:

```json
{ "mcpServers": { "oroclocco": { "type": "http", "url": "http://127.0.0.1:5198/mcp" } } }
```

After an update that adds tools the session must be reconnected, otherwise it does not see them.

Tool names, descriptions and parameter values are in English, whatever the chosen language, because anyone using the MCP
sees them; the texts of the replies (confirmations, error messages) follow the chosen language instead. The accepted values
are those written in the descriptions: for example `billable`, `non_billable` or `all` for billability, `uninvoiced`,
`invoiced` or `all` for the invoicing status, `client`, `project`, `tag` or `date` for the grouping of the summary.

| Area | Tools |
|---|---|
| Entries and timer | `list_entries`, `add_entry`, `update_entry`, `delete_entry`, `start_timer`, `stop_timer`, `get_timer` |
| Clients | `list_clients`, `add_client`, `update_client`, `archive_client`, `delete_client` |
| Projects | `list_projects`, `add_project`, `update_project`, `derive_project`, `archive_project`, `delete_project` |
| Project status | `get_project_overview`, `record_project_status`, `get_project_diary` |
| Tasks | `list_tasks`, `add_task`, `update_task`, `archive_task`, `delete_task` |
| Tags | `list_tags`, `add_tag`, `update_tag`, `archive_tag`, `delete_tag` |
| Reports | `get_hours_summary`, `get_hours_detail` |
| Invoicing | `list_uninvoiced`, `mark_invoiced`, `clear_invoiced`, `list_invoices`, `set_invoice_reference`, `set_entries_invoice_reference` |
| Export | `preview_export`, `export_hours` |
| Machine hours | `record_machine_session`, `compare_machine_hours`, `list_machine_sessions`, `delete_machine_session`, `dismiss_uncovered_day`, `restore_uncovered_day` |
| Work folders | `list_folder_links`, `link_folder`, `unlink_folder_project`, `delete_folder_link`, `list_unlinked_folders`, `dismiss_temporary_folder`, `restore_temporary_folder` |
| Settings and holidays | `get_work_schedule`, `update_work_schedule`, `get_settings`, `update_settings` (language and country; `none` removes the country), `list_holidays` (holidays of the chosen country) |

## Project status

Each project has a phase (eleven, from «Idea» to «Closed»; empty = «Phase not set») and the latest status line with the
next step, written by the work sessions when they end. From the MCP: `get_project_overview` (phase, billing class, folders,
last activity, machine hours and human hours of the last eight weeks, status line; filter `billingClass` HOURLY, FIXED or
NOT_BILLABLE), `record_project_status` (from the work folder or from the project), the phase in `add_project` and
`update_project`. A project with invoiced entries does not change client: `derive_project` creates a «version 2» of it
under the new client. The same overview comes from `GET /api/project-overview`, the derivation from
`POST /api/projects/{id}/derive`.

The «Projects» page shows the same data in three views, chosen in the filter row and remembered by the browser: Weeks (map of
the eight weeks, with the projects stalled for longer faded step by step), List (by last activity) and Phases (one column per
phase). For each project the hours are the machine hours if there are any in the eight weeks, otherwise the human hours, with
the source written; the totals come from the service. In the same row there is the billing filter (all, hourly, fixed price,
not billable). A click on a project opens the detail band on the right, which stays open when changing project and closes
with Esc: status line and next step with their date, hours of both series, folders; phase and client are changed there,
saved as soon as they are chosen, and if the service refuses the change of client (invoiced entries) the «Derive a new
project» button creates the «version 2».

## Diary

The «Diary» page shows everything done on a project, once client and project are chosen (archived ones included), from the
most recent entry, by calendar month, with the status of each entry and the totals at the top; other projects of the same
client can be added alongside. From the MCP the same content comes from `get_project_diary` (one or more projects, status
filter `TO_INVOICE`, `INVOICED` or `NOT_BILLABLE`); `list_entries` also accepts several projects (`projectIds`). From the
API: `GET /api/diary?projectIds=…`.

## Machine hours

The time worked by the Claude Code sessions on the PC, by project and day, kept apart from the human hours. The script
`strumenti/ore-macchina/ore_macchina.py` (Python 3.10 or later, standard library only) measures it from the transcripts and
records it; running it again creates no duplicates.

```powershell
python -I strumenti/ore-macchina/ore_macchina.py --dry-run
python -I strumenti/ore-macchina/ore_macchina.py --url http://127.0.0.1:5198
```

The first command prints the sessions without sending them, the second records them and shows the uncovered days, with
machine hours and no human hours (never for personal projects). The comparison is on the «Machine hours» page; work folders
are linked to one or more projects on the «Work folders» page, or with `link_folder` (which adds a project) and
`unlink_folder_project`. Full guide: [`machine-hours.md`](machine-hours.md).

## API

It lives under `/api` and is the API of the pages: it has no versions and may change with them. Live notices come from
`/api/events`, machine hours are under `/api/machine-hours`, holidays in `GET /api/holidays?from=…&to=…`, language and
country in `GET` and `PATCH /api/settings`. The full list is in `src/Oroclocco/Api/`.
