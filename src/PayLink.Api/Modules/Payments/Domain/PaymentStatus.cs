namespace PayLink.Api.Modules.Payments.Domain;

public enum PaymentStatus
{
    Initiated,
    FundsHeld,
    SentToBiller,
    Completed,
    Failed,
    Unknown,
    Rejected,
    Refunded
}