// Codici HTTP con cui l'API delle pagine restituisce le regole violate: 409 per il cambio di cliente rifiutato (progetto
// con voci fatturate), perché la pagina «Progetti» offre la derivazione solo per quello; 400 per ogni altra regola. Il corpo è sempre
// { message } con il messaggio del servizio. Lo usa il controllo degli errori in Program.cs.

using Oroclocco.Domain;

namespace Oroclocco.Api;

/// <summary>Traduce una regola violata nel codice HTTP della risposta.</summary>
public static class ApiErrors
{
    /// <summary>409 per un progetto con voci fatturate che non può cambiare cliente, 400 per ogni altra regola.</summary>
    public static int StatusCodeOf(DomainRuleException error) =>
        error is ClientChangeRefusedException ? StatusCodes.Status409Conflict : StatusCodes.Status400BadRequest;
}
