using AntiCrm.Api.Features.SharePoint;
using AntiCrm.Api.Infrastructure;

namespace AntiCrm.Api.Features.BlackList;

public sealed class EmailNonInviabileException(string motivo) : InvalidOperationException(motivo);

/// <summary>
/// Barriera sugli invii: un'email commerciale non parte verso un destinatario non contattabile. Le email di servizio
/// partono sempre, anche verso chi ha revocato: l'interessato che revoca deve ricevere la conferma.
/// </summary>
public sealed class BloccoEmailCommerciali(IMailSender inner, IServiceScopeFactory scopes, ILogger<BloccoEmailCommerciali> logger) : IMailSender
{
    public async Task SendAsync(MailMessage message, CancellationToken ct = default)
    {
        if (message.Categoria == CategoriaEmail.Commerciale)
        {
            await using var scope = scopes.CreateAsyncScope();
            var esito = await scope.ServiceProvider.GetRequiredService<ContattabilitaService>().ValutaDestinatarioAsync(message.To, null, ct);
            if (!esito.Contattabile)
            {
                var motivo = esito.Blocchi[0].Descrizione;
                logger.LogWarning("Email commerciale non inviata: {Motivo}", motivo);
                throw new EmailNonInviabileException(motivo);
            }
        }
        await inner.SendAsync(message, ct);
        if (message.Categoria == CategoriaEmail.Commerciale) await RegistraInvioAsync(message, ct);
    }

    /// <summary>L'email è già partita: un errore nel registrarla come Attività non deve farla sembrare fallita.</summary>
    private async Task RegistraInvioAsync(MailMessage message, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<EmailAttivitaService>().RegistraInvioAsync(message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Email commerciale inviata ma non registrata come attività");
        }
    }
}
