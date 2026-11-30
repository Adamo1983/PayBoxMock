using System.Collections.Generic;

namespace PayBoxMock.Core.Protocollo;

/// <summary>
/// I codici del protocollo, presi dagli enum di Giano in
/// Neo/AutomatedPaymentMachines/VneAutomaticCash/Common (i nomi inglesi sono quelli di Giano).
/// </summary>
public static class CodiciVne
{
    // req_status (RequestStatusCode)
    public const int RichiestaRiuscita = 1;   // Success
    public const int RichiestaFallita = 2;    // Error

    // payment_status (OperationStatusCode)
    public const int OperazioneRiuscita = 1;  // OperationSuccess
    public const int OperazioneInCorso = 2;   // OperationInProgress
    public const int OperazioneFallita = 3;   // OperationError

    // tipo_annullamento (PaymentCancellationMode)
    public const int AnnulloAccettaParziale = 1;  // AcceptPartialPayment
    public const int AnnulloRestituisci = 2;      // ReturnPartialPayment

    // mess (ErrorStatusCode)
    public const int MessFormatoRichiesta = 100;     // RequestFormatError
    public const int MessTipoRichiesta = 101;        // RequestTypeError
    public const int MessErroreGenerico = 102;       // GenericRequestError
    public const int MessGestioneRichiesta = 103;    // RequestHandlingError
    public const int MessId = 104;                   // IdError
    public const int MessPagamentoInCorso = 105;     // PendingPaymentPresent
    public const int MessContanteInsufficiente = 106; // NotEnoughCashAvailableError (solo prelievi)
    public const int MessPagamentoInSospeso = 107;   // PendingPaymentError
    public const int MessLogin = 108;                // LoginError
    public const int MessRimborsoNonPermesso = 165;  // RefundNotAllowedForSpecifiedPayment (solo rimborsi)

    /// <summary>Codici mess con il nome di Giano e una spiegazione.</summary>
    public static readonly IReadOnlyDictionary<int, string> DescrizioniMess = new SortedDictionary<int, string>
    {
        [MessFormatoRichiesta] = "RequestFormatError, richiesta malformata",
        [MessTipoRichiesta] = "RequestTypeError, tipo di richiesta sconosciuto",
        [MessErroreGenerico] = "GenericRequestError, errore generico",
        [MessGestioneRichiesta] = "RequestHandlingError, errore nella gestione",
        [MessId] = "IdError, id sconosciuto",
        [MessPagamentoInCorso] = "PendingPaymentPresent, c'è già un pagamento in corso",
        [MessContanteInsufficiente] = "NotEnoughCashAvailableError, contante insufficiente (prelievi)",
        [MessPagamentoInSospeso] = "PendingPaymentError, errore sul pagamento in sospeso",
        [MessLogin] = "LoginError, errore di login",
        [MessRimborsoNonPermesso] = "RefundNotAllowedForSpecifiedPayment, rimborso non permesso",
    };

    /// <summary>Le richieste che AutomaticCashProtocol sa mandare (campo "tipo").</summary>
    public static readonly IReadOnlyDictionary<int, string> NomiRichieste = new SortedDictionary<int, string>
    {
        [1] = "pagamento",
        [2] = "stato del pagamento",
        [3] = "annullo del pagamento",
        [5] = "pagamenti in sospeso",
        [10] = "prelievo",
        [11] = "stato del prelievo",
        [12] = "fine prelievo",
        [20] = "stato della cassa",
        [30] = "inizio refill",
        [31] = "fine refill",
        [32] = "quantità caricate",
        [40] = "login",
        [41] = "logout",
        [50] = "svuota hopper",
        [51] = "svuota riciclatore",
        [52] = "azzera quantità",
        [53] = "stato dello svuotamento",
        [55] = "apri il pannello",
        [60] = "chiusura di cassa",
        [65] = "rimborso",
        [70] = "elenco prelievi",
        [71] = "elenco pagamenti",
        [72] = "aperture del pannello",
        [73] = "elenco chiusure",
        [80] = "menu",
        [81] = "arresto",
        [82] = "versione",
        [90] = "configurazione periferiche",
        [91] = "configurazione software",
    };

    /// <summary>Le richieste che il simulatore esegue; alle altre risponde mess 101.</summary>
    public static readonly IReadOnlySet<int> RichiesteSimulate = new HashSet<int> { 1, 2, 3, 5, 20, 30, 31, 40, 41, 82 };

    public static string NomeRichiesta(int? tipo) =>
        tipo is int t && NomiRichieste.TryGetValue(t, out var nome) ? nome : "sconosciuta";
}
