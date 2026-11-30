namespace PayBoxMock.Core.Server;

/// <summary>Come risponde (o non risponde) la VNE quando si simula un guasto.</summary>
public enum TipoGuasto
{
    /// <summary>Risposte normali.</summary>
    Nessuno,

    /// <summary>La richiesta resta senza risposta: Giano va in timeout dopo 3 s.</summary>
    NessunaRisposta,

    /// <summary>Risponde normalmente, ma dopo un ritardo.</summary>
    Ritardo,

    /// <summary>HTTP 200 con req_status 2 e il mess scelto.</summary>
    ErroreVne,

    /// <summary>HTTP 500.</summary>
    Http500,

    /// <summary>La connessione si chiude senza risposta.</summary>
    ChiudeConnessione,

    /// <summary>HTTP 200 con un JSON troncato.</summary>
    RispostaMalformata,
}

/// <summary>
/// Un guasto da simulare. SoloTipo: solo per le richieste con quel "tipo" (null = tutte). Volte: per
/// quante richieste (0 = finche' non lo si toglie). EseguiComunque: la macchina esegue la richiesta e
/// si perde solo la risposta (per esempio un pagamento creato di cui Giano non sa l'id).
/// </summary>
public sealed record Guasto(
    TipoGuasto Tipo,
    int? SoloTipo = null,
    int Mess = 102,
    int RitardoMs = 5000,
    int Volte = 0,
    bool EseguiComunque = false)
{
    public static Guasto Nessuno { get; } = new(TipoGuasto.Nessuno);

    /// <summary>La macchina spenta o staccata a metà pagamento: nessuna risposta a niente.</summary>
    public static Guasto Caduta { get; } = new(TipoGuasto.NessunaRisposta);

    public bool Attivo => Tipo != TipoGuasto.Nessuno;

    public bool SiApplicaA(int? tipoRichiesta) => Attivo && (SoloTipo is null || SoloTipo == tipoRichiesta);

    /// <summary>Il guasto cambia qualcosa anche nella macchina (oltre che nella risposta)?</summary>
    public bool SaltaLaMacchina => Tipo is TipoGuasto.ErroreVne
        || (!EseguiComunque && Tipo is TipoGuasto.NessunaRisposta or TipoGuasto.Http500 or TipoGuasto.ChiudeConnessione or TipoGuasto.RispostaMalformata);

    public static string Nome(TipoGuasto tipo) => tipo switch
    {
        TipoGuasto.Nessuno => "risposte normali",
        TipoGuasto.NessunaRisposta => "nessuna risposta (timeout)",
        TipoGuasto.Ritardo => "risposta in ritardo",
        TipoGuasto.ErroreVne => "req_status 2 con un mess",
        TipoGuasto.Http500 => "HTTP 500",
        TipoGuasto.ChiudeConnessione => "chiude la connessione",
        TipoGuasto.RispostaMalformata => "JSON malformato",
        _ => tipo.ToString(),
    };

    public string Descrizione()
    {
        if (!Attivo) return Nome(Tipo);

        string cosa = Tipo switch
        {
            TipoGuasto.ErroreVne => $"req_status 2, mess {Mess}",
            TipoGuasto.Ritardo => $"risposta dopo {RitardoMs} ms",
            _ => Nome(Tipo),
        };
        string aChi = SoloTipo is int t ? $"solo alla richiesta {t}" : "a tutte le richieste";
        string quante = Volte > 0 ? $", per {Volte} {(Volte == 1 ? "volta" : "volte")}" : ", finché non lo togli";
        string esegue = EseguiComunque && Tipo is TipoGuasto.NessunaRisposta or TipoGuasto.Http500 or TipoGuasto.ChiudeConnessione or TipoGuasto.RispostaMalformata
            ? " (la VNE esegue comunque la richiesta)"
            : string.Empty;
        return $"{cosa}, {aChi}{quante}{esegue}";
    }
}
