namespace AntiCrm.Api.Domain;

public sealed class WhatsAppLink
{
    public int Id { get; set; }
    public string UserId { get; set; } = "";
    public string? Sender { get; set; }
    public string? CodeHash { get; set; }
    public DateTime? CodeExpiresAt { get; set; }
    public string? PinHash { get; set; }
    public int PinFailures { get; set; }
    public DateTime? PinLockedUntil { get; set; }
    public int? ConversationId { get; set; }
}

public sealed class WhatsAppProcessedMessage
{
    public string MessageId { get; set; } = "";
    public string Sender { get; set; } = "";
    public string Reply { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
