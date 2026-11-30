using System.Globalization;
using System.Text.Json.Nodes;
using PayBoxMock.Core.Motore;

namespace PayBoxMock.Core.Protocollo;

/// <summary>
/// Dalla richiesta JSON di Giano alla risposta della VNE simulata. Il contratto e' il codice di Giano
/// (AutomaticCashProtocol.cs): i nomi dei campi, i tipi e cosa succede se un campo manca stanno in
/// doc/protocollo-vne.md.
/// <para>
/// Regole comuni: la risposta ripete "tipo" (Giano lancia un'eccezione se e' diverso), ha sempre
/// "req_status" (1 riuscita, 2 errore) e, solo sugli errori, "mess" col codice. Le richieste che Giano
/// non usa ricevono req_status 2 e mess 101.
/// </para>
/// </summary>
public sealed class GestoreRichieste
{
    private readonly CassaVne _cassa;

    public GestoreRichieste(CassaVne cassa) => _cassa = cassa;

    public JsonObject Rispondi(JsonObject richiesta)
    {
        int? tipo = Json.Intero(richiesta["tipo"]);
        if (tipo is null)
            return Errore(null, CodiciVne.MessFormatoRichiesta);

        string? operatore = Json.Testo(richiesta["opName"]);

        switch (tipo.Value)
        {
            case 82:
                _cassa.Avanza();
                return new JsonObject { ["tipo"] = 82, ["req_status"] = CodiciVne.RichiestaRiuscita, ["version"] = _cassa.Versione };

            case 1:
                return Pagamento(richiesta, operatore);

            case 2:
                return StatoPagamento(richiesta);

            case 3:
                return Annullo(richiesta);

            case 5:
                return InSospeso();

            case 20:
                return StatoCassa();

            case 30:
                _cassa.InizioRefill(Json.Intero(richiesta["acceptAll"]) == 1, operatore);
                return Riuscita(30);

            case 31:
                _cassa.FineRefill(operatore);
                return Riuscita(31);

            case 40:
                _cassa.Login(operatore);
                return Riuscita(40);

            case 41:
                _cassa.Logout(operatore);
                return Riuscita(41);

            default:
                return Errore(tipo, CodiciVne.MessTipoRichiesta);
        }
    }

    /// <summary>Risposta d'errore: tipo (se c'e'), req_status 2, mess.</summary>
    public static JsonObject Errore(int? tipo, int mess)
    {
        var o = new JsonObject();
        if (tipo is int t) o["tipo"] = t;
        o["req_status"] = CodiciVne.RichiestaFallita;
        o["mess"] = mess;
        return o;
    }

    private static JsonObject Riuscita(int tipo) =>
        new() { ["tipo"] = tipo, ["req_status"] = CodiciVne.RichiestaRiuscita };

    // ----------------------------------------------------------------- 1

    private JsonObject Pagamento(JsonObject richiesta, string? operatore)
    {
        int? importo = Json.Intero(richiesta["importo"]);
        if (importo is null or <= 0)
            return Errore(1, CodiciVne.MessFormatoRichiesta);

        bool rimborsabile = Json.Intero(richiesta["refundable"]) == 1;
        var esito = _cassa.NuovoPagamento(importo.Value, operatore, rimborsabile);

        if (esito.Id is long id)
        {
            // Giano controlla che "importo", se c'e', sia quello che ha mandato.
            return new JsonObject
            {
                ["tipo"] = 1,
                ["req_status"] = CodiciVne.RichiestaRiuscita,
                ["importo"] = importo.Value,
                ["id"] = id,
            };
        }

        return Errore(1, esito.Mess ?? CodiciVne.MessErroreGenerico);
    }

    // ----------------------------------------------------------------- 2

    private JsonObject StatoPagamento(JsonObject richiesta)
    {
        long? id = Json.Lungo(richiesta["id"]);
        if (id is null)
            return Errore(2, CodiciVne.MessFormatoRichiesta);

        var p = _cassa.Stato(id.Value);
        if (p is null)
        {
            // Senza payment_status e payment_details Giano non riesce a leggere la risposta e la tratta
            // come un errore di comunicazione (5 tentativi): e' la scelta piu' prudente per un id che
            // la macchina non conosce.
            var errore = Errore(2, CodiciVne.MessId);
            errore["id"] = richiesta["id"]?.DeepClone();
            return errore;
        }

        // Giano confronta "id" (come stringa) con quello che ha mandato.
        return new JsonObject
        {
            ["tipo"] = 2,
            ["req_status"] = CodiciVne.RichiestaRiuscita,
            ["id"] = p.Id,
            ["payment_status"] = StatoOperazione(p),
            ["payment_details"] = new JsonObject
            {
                ["amount"] = p.Importo,
                ["inserted"] = p.Inserito,
                ["rest"] = p.Resto,
                ["status"] = p.Stato.Codice(),
            },
        };
    }

    /// <summary>
    /// payment_status nello stato di un pagamento. Giano qui non lo usa (decide con
    /// payment_details.status), ma lo deve trovare: e' un enum non nullable.
    /// </summary>
    public static int StatoOperazione(Pagamento p) => p.Stato switch
    {
        Motore.StatoPagamento.Pending => CodiciVne.OperazioneInCorso,
        Motore.StatoPagamento.NotCompleted => CodiciVne.OperazioneFallita,
        Motore.StatoPagamento.Returned when p.Resto < p.Inserito => CodiciVne.OperazioneFallita,
        _ => CodiciVne.OperazioneRiuscita,
    };

    // ----------------------------------------------------------------- 3

    private JsonObject Annullo(JsonObject richiesta)
    {
        long? id = Json.Lungo(richiesta["id"]);
        int? modo = Json.Intero(richiesta["tipo_annullamento"]);

        if (id is null || modo is null)
        {
            var errore = Errore(3, CodiciVne.MessFormatoRichiesta);
            errore["payment_status"] = CodiciVne.OperazioneFallita;
            return errore;
        }

        var esito = _cassa.Annulla(id.Value, modo.Value);
        var o = new JsonObject
        {
            ["tipo"] = 3,
            ["req_status"] = esito.Mess is null ? CodiciVne.RichiestaRiuscita : CodiciVne.RichiestaFallita,
        };
        if (esito.Mess is int mess) o["mess"] = mess;
        o["id"] = richiesta["id"]?.DeepClone();
        o["payment_status"] = esito.StatoOperazione;
        return o;
    }

    // ----------------------------------------------------------------- 5

    private JsonObject InSospeso()
    {
        // Giano legge pending_list come oggetto (cast a JObject): un array lo farebbe fallire, anche vuoto.
        var lista = new JsonObject();
        var ids = _cassa.InSospeso();
        for (int i = 0; i < ids.Count; i++)
            lista[i.ToString(CultureInfo.InvariantCulture)] = ids[i];

        return new JsonObject { ["tipo"] = 5, ["req_status"] = CodiciVne.RichiestaRiuscita, ["pending_list"] = lista };
    }

    // ----------------------------------------------------------------- 20

    private JsonObject StatoCassa()
    {
        _cassa.Avanza();
        var g = _cassa.Giacenze;

        var riciclatore = new JsonObject
        {
            ["error"] = g.ErroreRiciclatore ? 1 : 0,
            ["mess"] = g.MessaggioRiciclatore,
        };
        for (int i = 0; i < g.Cassetti.Count && i < Giacenze.NumeroCassetti; i++)
        {
            var c = g.Cassetti[i];
            riciclatore[$"banconota_{i + 1}"] = new JsonObject
            {
                ["valore"] = c.Valore,
                ["quantita"] = c.Quantita,
                ["alert"] = AllarmeCassetto(c),
                ["min_level"] = c.Minimo,
                ["max_level"] = c.Massimo,
            };
        }
        riciclatore["stacker"] = g.TotaleStackerBanconote;

        // Giano lo scorre come oggetto: chiavi = taglio in centesimi (int.Parse), valori = quantita'.
        var dettaglio = new JsonObject();
        foreach (var (valore, quantita) in g.StackerBanconote)
            dettaglio[valore.ToString(CultureInfo.InvariantCulture)] = quantita;
        riciclatore["detailNotesStacker"] = dettaglio;

        var hopper = new JsonObject
        {
            ["error"] = g.ErroreHopper ? 1 : 0,
            ["mess"] = g.MessaggioHopper,
        };
        foreach (var m in g.Monete)
        {
            string k = $"moneta_{m.Valore}";
            hopper[k] = m.Quantita;
            hopper[k + "_alert"] = AllarmeMoneta(m);
            hopper[k + "_min_level"] = m.Minimo;
            hopper[k + "_max_level"] = m.Massimo;
            hopper[k + "_accept"] = m.Accettata ? 1 : 0;
            hopper[k + "_recycle"] = m.Riciclata ? 1 : 0;
        }
        hopper["stacker"] = g.TotaleStackerMonete;

        return new JsonObject
        {
            ["tipo"] = 20,
            ["req_status"] = CodiciVne.RichiestaRiuscita,
            ["recycler"] = riciclatore,
            ["hopper"] = hopper,
        };
    }

    /// <summary>BankNoteLevelAlert: 0 Ok, 1 Low, 2 Empty.</summary>
    public static int AllarmeCassetto(Cassetto c) =>
        c.Quantita == 0 ? 2 : c.Quantita < c.Minimo ? 1 : 0;

    /// <summary>CoinLevelAlert: 0 Ok, 1 Low, 2 NotEnough, 3 NotRecyclable.</summary>
    public static int AllarmeMoneta(Moneta m) =>
        !m.Riciclata ? 3 : m.Quantita == 0 ? 2 : m.Quantita < m.Minimo ? 1 : 0;
}
