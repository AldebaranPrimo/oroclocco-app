// API delle ore macchina, sotto /api/machine-hours: la usano lo script strumenti/ore-macchina/ore_macchina.py, che registra le
// sessioni e legge le segnalazioni (filtrate sulla cartella di lavoro con il parametro folder), e la pagina delle ore macchina.
// Non contiene regole: chiama MachineHoursService come gli strumenti MCP. Ogni scrittura, comprese le segnalazioni ignorate e
// ripristinate, arriva alle pagine aperte tramite /api/events, come le altre, perché la sorveglianza guarda il database. Il
// solo messaggio proprio (progetto mancante) segue la lingua scelta.

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Oroclocco.Domain;
using Oroclocco.Localization;

namespace Oroclocco.Api;

/// <summary>Sessioni da registrare, inviate dallo script in un'unica richiesta.</summary>
public sealed record MachineSessionsBody(MachineSessionDraft[]? Sessions);

/// <summary>Progetto da aggiungere agli abbinamenti di una cartella.</summary>
public sealed record MachineFolderBody(string? Folder, long? ProjectId);

/// <summary>Giorno scoperto da ignorare o ripristinare (AAAA-MM-GG) per i progetti indicati, di norma quelli della riga.</summary>
public sealed record MachineDismissedDayBody(string? Date, long[]? ProjectIds);

/// <summary>Cartella la cui segnalazione si ignora o si ripristina.</summary>
public sealed record MachineDismissedFolderBody(string? Folder);

/// <summary>Registra gli endpoint delle ore macchina sotto /api; l'accesso è controllato da chi li ospita.</summary>
public static class MachineHoursEndpoints
{
    /// <summary>Aggiunge gli endpoint delle ore macchina all'applicazione.</summary>
    public static void MapMachineHoursApi(this WebApplication app)
    {
        var api = app.MapGroup("/api/machine-hours");

        api.MapPost("/sessions", (MachineSessionsBody body, MachineHoursService machineHours, CancellationToken cancellationToken) =>
            machineHours.RecordAsync(body.Sessions ?? [], cancellationToken));

        api.MapGet("/sessions", (string from, string to, long? projectId, MachineHoursService machineHours, CancellationToken cancellationToken) =>
            machineHours.ListSessionsAsync(TimeConverter.ParseDate(from), TimeConverter.ParseDate(to), projectId, cancellationToken));

        api.MapDelete("/sessions/{sessionId}", async (string sessionId, MachineHoursService machineHours, CancellationToken cancellationToken) =>
        {
            await machineHours.DeleteSessionAsync(sessionId, cancellationToken);
            return Results.NoContent();
        });

        api.MapGet("/comparison", (string from, string to, bool? onlyUncovered, int? minimumMinutes, string? folder, MachineHoursService machineHours, CancellationToken cancellationToken) =>
            machineHours.CompareAsync(
                TimeConverter.ParseDate(from),
                TimeConverter.ParseDate(to),
                onlyUncovered ?? false,
                minimumMinutes ?? MachineHoursService.DefaultMinimumMinutes,
                folder,
                cancellationToken));

        // DELETE con il corpo: le API minime non lo deducono da sole per DELETE, quindi [FromBody] è esplicito.
        api.MapPost("/dismissed-days", async (MachineDismissedDayBody body, MachineHoursService machineHours, CancellationToken cancellationToken) =>
        {
            await machineHours.DismissDayAsync(TimeConverter.ParseDate(body.Date ?? ""), body.ProjectIds ?? [], cancellationToken);
            return Results.NoContent();
        });

        api.MapDelete("/dismissed-days", async ([FromBody] MachineDismissedDayBody body, MachineHoursService machineHours, CancellationToken cancellationToken) =>
        {
            await machineHours.RestoreDayAsync(TimeConverter.ParseDate(body.Date ?? ""), body.ProjectIds ?? [], cancellationToken);
            return Results.NoContent();
        });

        api.MapPost("/dismissed-folders", async (MachineDismissedFolderBody body, MachineHoursService machineHours, CancellationToken cancellationToken) =>
        {
            await machineHours.DismissFolderAsync(body.Folder ?? "", cancellationToken);
            return Results.NoContent();
        });

        api.MapDelete("/dismissed-folders", async ([FromBody] MachineDismissedFolderBody body, MachineHoursService machineHours, CancellationToken cancellationToken) =>
        {
            await machineHours.RestoreFolderAsync(body.Folder ?? "", cancellationToken);
            return Results.NoContent();
        });

        api.MapGet("/folders", (MachineHoursService machineHours, CancellationToken cancellationToken) =>
            machineHours.ListLinksAsync(cancellationToken));

        api.MapPost("/folders", (MachineFolderBody body, MachineHoursService machineHours, IStringLocalizer<DomainTexts> texts, CancellationToken cancellationToken) =>
            machineHours.LinkFolderAsync(
                body.Folder ?? "",
                body.ProjectId ?? throw new DomainRuleException(texts["Project_Required"]),
                cancellationToken));

        api.MapDelete("/folders/{id:long}", async (long id, MachineHoursService machineHours, CancellationToken cancellationToken) =>
        {
            await machineHours.DeleteLinkAsync(id, cancellationToken);
            return Results.NoContent();
        });

        api.MapDelete("/folders/{id:long}/projects/{projectId:long}", async (long id, long projectId, MachineHoursService machineHours, CancellationToken cancellationToken) =>
        {
            await machineHours.UnlinkProjectAsync(id, projectId, cancellationToken);
            return Results.NoContent();
        });

        api.MapGet("/unmatched-folders", (string? folder, MachineHoursService machineHours, CancellationToken cancellationToken) =>
            machineHours.ListUnmatchedFoldersAsync(folder, cancellationToken));
    }
}
