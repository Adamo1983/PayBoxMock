using System;

namespace PayBoxMock.Core.Motore;

/// <summary>
/// Stato di un pagamento come lo legge Giano in payment_details.status (richiesta 2). Le stringhe
/// sono quelle di AutomaticCashProtocol.PollPendingPayment.
/// </summary>
public enum StatoPagamento
{
    /// <summary>"pending": in corso (anche mentre la macchina eroga il resto o restituisce).</summary>
    Pending,

    /// <summary>"completed": pagato, resto dato tutto.</summary>
    Completed,

    /// <summary>"notCompleted": pagato, ma la macchina non aveva tutto il resto.</summary>
    NotCompleted,

    /// <summary>"returned": annullato, i soldi inseriti resi (rest = quanto reso, anche meno).</summary>
    Returned,

    /// <summary>"partial": annullato, la macchina trattiene i soldi inseriti.</summary>
    Partial,

    /// <summary>"deleted": annullato prima che il cliente mettesse soldi.</summary>
    Deleted,
}

/// <summary>Cosa sta facendo la macchina col pagamento in corso.</summary>
public enum FasePagamento
{
    AttesaContanti,
    ErogazioneResto,
    Restituzione,
    Concluso,
}

public static class StatoPagamentoTesti
{
    /// <summary>La stringa del protocollo (payment_details.status).</summary>
    public static string Codice(this StatoPagamento s) => s switch
    {
        StatoPagamento.Pending => "pending",
        StatoPagamento.Completed => "completed",
        StatoPagamento.NotCompleted => "notCompleted",
        StatoPagamento.Returned => "returned",
        StatoPagamento.Partial => "partial",
        StatoPagamento.Deleted => "deleted",
        _ => "?",
    };

    public static string Descrizione(this StatoPagamento s) => s switch
    {
        StatoPagamento.Pending => "in corso",
        StatoPagamento.Completed => "pagato",
        StatoPagamento.NotCompleted => "pagato, resto non disponibile",
        StatoPagamento.Returned => "annullato, soldi resi",
        StatoPagamento.Partial => "annullato, soldi trattenuti",
        StatoPagamento.Deleted => "annullato senza soldi",
        _ => "?",
    };
}

/// <summary>Un pagamento chiesto da Giano (richiesta 1). Gli importi sono in centesimi.</summary>
public sealed class Pagamento
{
    public long Id { get; init; }

    /// <summary>"importo" della richiesta 1, "amount" nello stato.</summary>
    public int Importo { get; init; }

    /// <summary>"opName" della richiesta 1.</summary>
    public string? Operatore { get; init; }

    /// <summary>"refundable" della richiesta 1 (Giano manda sempre 0). Solo registrato.</summary>
    public bool Rimborsabile { get; init; }

    public DateTime Creato { get; init; }

    /// <summary>"inserted": quanto ha messo il cliente.</summary>
    public int Inserito { get; internal set; }

    /// <summary>"rest": quanto la macchina ha dato al cliente, come resto o come restituzione.</summary>
    public int Resto { get; internal set; }

    /// <summary>Quanto la macchina doveva dare (resto o restituzione), per il confronto con <see cref="Resto"/>.</summary>
    public int RestoDovuto { get; internal set; }

    public StatoPagamento Stato { get; internal set; } = StatoPagamento.Pending;
    public FasePagamento Fase { get; internal set; } = FasePagamento.AttesaContanti;

    /// <summary>Quando finisce l'erogazione (resto o restituzione) in corso.</summary>
    public DateTime? FineFase { get; internal set; }

    public DateTime? Concluso { get; internal set; }

    /// <summary>Come si e' chiuso, o chi l'ha annullato.</summary>
    public string Note { get; internal set; } = string.Empty;

    public int Mancante => Math.Max(0, Importo - Inserito);

    public Pagamento Copia() => (Pagamento)MemberwiseClone();
}
