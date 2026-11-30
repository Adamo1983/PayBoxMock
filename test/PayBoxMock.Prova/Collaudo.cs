using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using PayBoxMock.Core.Motore;
using PayBoxMock.Core.Server;

namespace PayBoxMock.Prova;

/// <summary>
/// I casi da provare, ciascuno con le verifiche su quello che legge Giano (la risposta passata da
/// AutomaticCashProtocol) e su cosa e' successo nella macchina.
/// </summary>
internal sealed class Collaudo
{
    public const int TempoErogazioneMs = 300;

    private readonly CassaVne _cassa;
    private readonly ServerVne _server;
    private readonly string _eseguibile;
    private readonly string _url;
    private readonly List<InfoScambio> _scambi = new();
    private readonly List<long> _tempiNormali = new();
    private readonly List<string> _fallimenti = new();
    private readonly List<string> _osservazioni = new();
    private ClienteGianoProcesso _giano;
    private string _scenario = string.Empty;

    public Collaudo(CassaVne cassa, ServerVne server, string eseguibile, string url)
    {
        _cassa = cassa;
        _server = server;
        _eseguibile = eseguibile;
        _url = url;
        _giano = new ClienteGianoProcesso(eseguibile, url, "Asporto");
        _server.ScambioConcluso += (_, s) => { lock (_scambi) _scambi.Add(s); };
    }

    public int Riusciti { get; private set; }
    public int Falliti { get; private set; }

    public void Esegui()
    {
        Scenario("Versione (82)", Versione);
        Scenario("Login e logout (40, 41)", LoginLogout);
        Scenario("Stato della cassa (20) letto da Giano", StatoCassa);
        Scenario("Pagamento giusto, flusso di Giano (5, 1, 2, 41)", PagamentoGiusto);
        Scenario("Pagamento con resto", PagamentoConResto);
        Scenario("Un pagamento alla volta (mess 105) e «Annulla» prima dei soldi", UnoAllaVolta);
        Scenario("«Restituisci» con monete sufficienti", RestituisciSufficiente);
        Scenario("«Restituisci» con monete insufficienti (banconota nello stacker)", RestituisciInsufficienteStacker);
        Scenario("«Restituisci» con l'erogatore limitato a 5 €", RestituisciErogatoreLimitato);
        Scenario("Resto non disponibile (notCompleted)", RestoNonDisponibile);
        Scenario("Il cliente annulla dalla macchina", ClienteAnnulla);
        Scenario("Annullo che accetta il parziale e chiusura partial", Parziale);
        Scenario("Id sconosciuto e pagamento già chiuso", IdSconosciuto);
        Scenario("Guasto: nessuna risposta (timeout di 3 s)", GuastoTimeout);
        Scenario("Guasto: req_status 2 sul pagamento", GuastoReqStatus2);
        Scenario("Guasto: HTTP 500 su uno stato", GuastoHttp500);
        Scenario("Guasto: connessione chiusa", GuastoConnessioneChiusa);
        Scenario("Guasto: JSON malformato", GuastoJsonMalformato);
        Scenario("Guasto: risposta in ritardo", GuastoRitardo);
        Scenario("Risposta persa: pagamento creato senza che Giano lo sappia", RispostaPersa);
        Scenario("Caduta a metà pagamento (5 tentativi come Giano)", Caduta);
        Scenario("Richieste che Giano non usa", RichiesteNonSimulate);
        Scenario("Refill (30, 31)", Refill);
        Scenario("Trasporto: HttpWebRequest di .NET Framework con http.sys", Trasporto);
        Scenario("Due HTTP 500 di fila con un client nuovo (pool di connessioni di Giano)", DueHttp500);

        _giano.Dispose();

        Console.WriteLine();
        Console.WriteLine(new string('=', 78));
        Console.WriteLine($"Verifiche riuscite: {Riusciti}, fallite: {Falliti}");
        foreach (string f in _fallimenti) Console.WriteLine($"  FALLITA  {f}");
        foreach (string o in _osservazioni) Console.WriteLine($"  NOTA     {o}");
    }

    // ================================================================= infrastruttura

    private void Scenario(string nome, Action corpo)
    {
        _scenario = nome;
        Console.WriteLine();
        Console.WriteLine($"== {nome}");
        try
        {
            corpo();
        }
        catch (Exception ex)
        {
            Verifica(false, "lo scenario arriva in fondo", $"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Ripristina();
        }
    }

    /// <summary>Dopo ogni scenario: niente guasti, niente pagamenti aperti, giacenze piene.</summary>
    private void Ripristina()
    {
        _server.ImpostaGuasto(Guasto.Nessuno);
        _cassa.LimiteErogazione = null;
        _cassa.TempoErogazioneMs = TempoErogazioneMs;
        if (_cassa.InRefill) _cassa.FineRefill(null);

        var corrente = _cassa.Corrente;
        if (corrente != null)
        {
            if (corrente.Fase == FasePagamento.AttesaContanti)
                _cassa.Annulla(corrente.Id, 1);
            Thread.Sleep(TempoErogazioneMs + 100);
            _cassa.Avanza();
        }

        _cassa.ModificaGiacenze(g =>
        {
            var piena = Giacenze.Piena();
            g.Monete = piena.Monete;
            g.Cassetti = piena.Cassetti;
            g.SvuotaStacker();
        });
    }

    private Risultato G(string comando, int attesaMassimaMs = 60_000)
    {
        var r = _giano.Invia(comando, attesaMassimaMs);
        string testo = r.ToString();
        if (testo.Length > 230) testo = testo[..230] + "...";
        Console.WriteLine($"   giano> {comando,-30} {testo}");
        return r;
    }

    /// <summary>Come <see cref="G"/>, e conta il tempo fra quelli "normali" (per il trasporto).</summary>
    private Risultato GN(string comando)
    {
        var r = G(comando);
        if (r.Ok) lock (_tempiNormali) _tempiNormali.Add(r.Ms);
        return r;
    }

    private void Verifica(bool ok, string cosa, string? dettaglio = null)
    {
        if (ok)
        {
            Riusciti++;
            Console.WriteLine($"   [ok] {cosa}");
        }
        else
        {
            Falliti++;
            Console.WriteLine($"   [NO] {cosa}{(dettaglio == null ? string.Empty : $" — {dettaglio}")}");
            _fallimenti.Add($"{_scenario}: {cosa}{(dettaglio == null ? string.Empty : $" — {dettaglio}")}");
        }
    }

    private void Uguale(string? atteso, string? letto, string cosa) =>
        Verifica(atteso == letto, $"{cosa} = {atteso ?? "null"}", $"letto {letto ?? "null"}");

    private void UgualeNumero(double atteso, double? letto, string cosa) =>
        Verifica(letto is double d && Math.Abs(d - atteso) < 0.001, $"{cosa} = {atteso.ToString(CultureInfo.InvariantCulture)}",
            $"letto {letto?.ToString(CultureInfo.InvariantCulture) ?? "null"}");

    private static void Aspetta() => Thread.Sleep(TempoErogazioneMs + 200);

    private string Paga(string euro)
    {
        var r = GN($"pagamento {euro}");
        Uguale("Success", r.Campo("SuccessStatus"), "pagamento: SuccessStatus");
        return r.Campo("PaymentId") ?? throw new InvalidOperationException("nessun PaymentId");
    }

    private void Stato(string id, string statoAtteso, double? inserito = null, double? resto = null, double? importo = null)
    {
        var r = GN($"stato {id}");
        Uguale(statoAtteso, r.Campo("PaymentStatus"), "PaymentStatus");
        if (importo is double a) UgualeNumero(a, r.Numero("Amount"), "Amount");
        if (inserito is double i) UgualeNumero(i, r.Numero("Inserted"), "Inserted");
        if (resto is double re) UgualeNumero(re, r.Numero("Rest"), "Rest");
    }

    private static int Conta(JsonNode? nodo) => nodo is JsonArray a ? a.Count : -1;

    // ================================================================= scenari

    private void Versione()
    {
        var r = GN("versione");
        Uguale("Success", r.Campo("SuccessStatus"), "SuccessStatus");
        Uguale(_cassa.Versione, r.Campo("Version"), "Version");
    }

    private void LoginLogout()
    {
        var r = GN("login Mario");
        Uguale("Success", r.Campo("SuccessStatus"), "login: SuccessStatus");
        Uguale("Mario", _cassa.Operatore, "operatore collegato");
        r = GN("logout Mario");
        Uguale("Success", r.Campo("SuccessStatus"), "logout: SuccessStatus");
        Verifica(_cassa.Operatore == null, "nessun operatore collegato dopo il logout");
    }

    private void StatoCassa()
    {
        var g = _cassa.Giacenze;
        var r = GN("cassa");
        Verifica(r.Ok, "Giano legge la risposta 20 senza eccezioni", r.Testo);
        var j = r.Json;
        Verifica(Conta(j?["Recycler"]?["BankNotes"]) == 4, "4 cassetti (banconota_1..4)");
        Verifica(Conta(j?["Recycler"]?["StackerDetails"]) == 7, "7 tagli in detailNotesStacker");
        Verifica(Conta(j?["Hopper"]?["Coins"]) == 8, "8 monete (moneta_1..moneta_200)");
        Uguale(g.Cassetti[0].Quantita.ToString(CultureInfo.InvariantCulture), j?["Recycler"]?["BankNotes"]?[0]?["Quantity"]?.ToString(), "banconota_1.quantita");
        Uguale("500", j?["Recycler"]?["BankNotes"]?[0]?["ValueInt"]?.ToString(), "banconota_1.valore");
        Uguale(g.Monete[7].Quantita.ToString(CultureInfo.InvariantCulture), j?["Hopper"]?["Coins"]?[7]?["Quantity"]?.ToString(), "moneta_200");
        Uguale("OK", r.Campo("Recycler.StatusMessage"), "recycler.mess");
        Uguale("false", r.Campo("Hopper.IsErrorStatus"), "hopper.error = 0");
    }

    private void PagamentoGiusto()
    {
        var r = GN("sospesi");
        Verifica(Conta(r.Json?["PendingPaymentIds"]) == 0, "nessun pagamento in sospeso (pending_list vuoto letto come oggetto)", r.Testo);

        string id = Paga("20.00");
        Stato(id, "PaymentStillInProgress", inserito: 0, importo: 20);

        _cassa.Inserisci(1000);
        _cassa.Inserisci(1000);
        Stato(id, "PaymentCompletedSuccessfully", inserito: 20, resto: 0, importo: 20);

        r = GN("logout");
        Uguale("Success", r.Campo("SuccessStatus"), "logout dopo il pagamento");
    }

    private void PagamentoConResto()
    {
        int prima = _cassa.Giacenze.TotalePerResto;
        string id = Paga("20.00");
        _cassa.Inserisci(5000);

        var r = GN($"stato {id}");
        Uguale("PaymentStillInProgress", r.Campo("PaymentStatus"), "mentre eroga il resto: PaymentStatus");
        UgualeNumero(50, r.Numero("Inserted"), "mentre eroga il resto: Inserted (Giano mostra «Ritirare il resto...»)");

        Aspetta();
        Stato(id, "PaymentCompletedSuccessfully", inserito: 50, resto: 30);
        Verifica(_cassa.Giacenze.TotalePerResto == prima + 5000 - 3000,
            "giacenze: +50 € nel cassetto, -30 € di resto", $"prima {prima}, dopo {_cassa.Giacenze.TotalePerResto}");
    }

    private void UnoAllaVolta()
    {
        string a = Paga("10.00");

        var r = GN("pagamento 15.00");
        Uguale("Error", r.Campo("SuccessStatus"), "secondo pagamento: SuccessStatus");
        Uguale("PendingPaymentPresent", r.Campo("Error"), "secondo pagamento: mess 105 (Giano mostra «In coda...»)");
        Uguale(null, r.Campo("PaymentId"), "secondo pagamento: nessun id");

        r = GN("sospesi");
        Uguale(a, r.Json?["PendingPaymentIds"]?[0]?.ToString(), "pending_list ha il primo pagamento");

        r = GN($"annulla {a} 1");
        Uguale("OperationSuccess", r.Campo("OperationStatus"), "annullo: payment_status 1 (Giano non interroga lo stato)");
        Stato(a, "PaymentCancelledWithoutPartialPayment", inserito: 0);

        r = GN("sospesi");
        Verifica(Conta(r.Json?["PendingPaymentIds"]) == 0, "pending_list vuoto dopo l'annullo", r.Testo);
    }

    private void RestituisciSufficiente()
    {
        string id = Paga("30.00");
        _cassa.Inserisci(1000);
        Stato(id, "PaymentStillInProgress", inserito: 10);

        var r = GN($"annulla {id} 2");
        Uguale("OperationInProgress", r.Campo("OperationStatus"), "«Restituisci»: payment_status 2 (Giano interroga lo stato)");
        Stato(id, "PaymentStillInProgress");
        Aspetta();
        Stato(id, "PaymentCancelledWithPartialPaymentReturned", inserito: 10, resto: 10);
    }

    private void RestituisciInsufficienteStacker()
    {
        _cassa.ModificaGiacenze(g => g.Svuota());
        string id = Paga("150.00");
        _cassa.Inserisci(10000);
        Verifica(_cassa.Giacenze.StackerBanconote[10000] == 1, "la banconota da 100 € è nello stacker (nessun cassetto da 100)");

        var r = GN($"annulla {id} 2");
        Uguale("OperationInProgress", r.Campo("OperationStatus"), "«Restituisci»: payment_status 2");
        Aspetta();
        Stato(id, "PaymentCancelledWithPartialPaymentReturned", inserito: 100, resto: 0);
        Console.WriteLine("   (Giano: rest 0 < inserted 100 → «Cifra non disponibile» 100,00)");
    }

    private void RestituisciErogatoreLimitato()
    {
        _cassa.LimiteErogazione = 500;
        string id = Paga("30.00");
        _cassa.Inserisci(2000);
        GN($"annulla {id} 2");
        Aspetta();
        Stato(id, "PaymentCancelledWithPartialPaymentReturned", inserito: 20, resto: 5);
    }

    private void RestoNonDisponibile()
    {
        _cassa.ModificaGiacenze(g => g.PocheMonete());
        Verifica(_cassa.Giacenze.TotalePerResto == 389, "«Poche monete»: 3,89 € per il resto");

        string id = Paga("20.00");
        _cassa.Inserisci(5000);
        Aspetta();
        var r = GN($"stato {id}");
        Uguale("PaymentNotCompletedForRestError", r.Campo("PaymentStatus"), "PaymentStatus");
        UgualeNumero(50, r.Numero("Inserted"), "Inserted");
        UgualeNumero(3.89, r.Numero("Rest"), "Rest (dati 3,89 € sui 30 dovuti)");
        Uguale("OperationError", r.Campo("OperationStatus"), "payment_status 3");
        Console.WriteLine("   (Giano: resto non disponibile = 50 - 20 - 3,89 = 26,11)");
    }

    private void ClienteAnnulla()
    {
        string a = Paga("20.00");
        _cassa.ClienteAnnulla();
        Stato(a, "PaymentCancelledWithoutPartialPayment", inserito: 0);

        string b = Paga("20.00");
        _cassa.Inserisci(500);
        _cassa.ClienteAnnulla();
        Aspetta();
        Stato(b, "PaymentCancelledWithPartialPaymentReturned", inserito: 5, resto: 5);
    }

    private void Parziale()
    {
        string a = Paga("20.00");
        _cassa.Inserisci(500);
        var r = GN($"annulla {a} 1");
        Uguale("OperationSuccess", r.Campo("OperationStatus"), "annullo che accetta il parziale: payment_status 1");
        Stato(a, "PaymentCancelledWithPartialPaymentNotReturned", inserito: 5, resto: 0);

        string b = Paga("20.00");
        _cassa.Inserisci(1000);
        _cassa.ChiudiComeParziale();
        Stato(b, "PaymentCancelledWithPartialPaymentNotReturned", inserito: 10);
    }

    private void IdSconosciuto()
    {
        var r = G("stato 999999");
        Verifica(!r.Ok, "stato di un id sconosciuto: Giano non legge la risposta (errore di comunicazione)", r.Testo);

        r = G("annulla 999999 1");
        Uguale("Error", r.Campo("SuccessStatus"), "annullo di un id sconosciuto: SuccessStatus");
        Uguale("IdError", r.Campo("Error"), "annullo di un id sconosciuto: mess 104");
        Uguale("OperationError", r.Campo("OperationStatus"), "annullo di un id sconosciuto: payment_status 3");

        string id = Paga("5.00");
        _cassa.Inserisci(500);
        r = G($"annulla {id} 1");
        Uguale("PendingPaymentError", r.Campo("Error"), "annullo di un pagamento chiuso: mess 107");
        Uguale("OperationError", r.Campo("OperationStatus"), "annullo di un pagamento chiuso: payment_status 3");
    }

    private void GuastoTimeout()
    {
        _server.ImpostaGuasto(new Guasto(TipoGuasto.NessunaRisposta, SoloTipo: 82, Volte: 1));
        var r = G("versione");
        Verifica(!r.Ok && r.Testo.Contains("Timeout", StringComparison.Ordinal), "WebException di timeout", r.Testo);
        Verifica(r.Ms is >= 2900 and < 4500, "dopo circa 3 s", $"{r.Ms} ms");
        r = GN("versione");
        Verifica(r.Ok, "la richiesta dopo va (connessione nuova)", r.Testo);
    }

    private void GuastoReqStatus2()
    {
        _server.ImpostaGuasto(new Guasto(TipoGuasto.ErroreVne, SoloTipo: 1, Mess: 102, Volte: 1));
        var r = G("pagamento 10.00");
        Uguale("Error", r.Campo("SuccessStatus"), "SuccessStatus");
        Uguale("GenericRequestError", r.Campo("Error"), "mess 102");
        Uguale(null, r.Campo("PaymentId"), "nessun id (Giano poi fallisce 5 volte lo stato: «Errore» dopo circa 5 s)");
        Verifica(_cassa.Corrente == null, "la VNE non ha creato il pagamento");
    }

    private void GuastoHttp500()
    {
        string id = Paga("10.00");
        _server.ImpostaGuasto(new Guasto(TipoGuasto.Http500, SoloTipo: 2, Volte: 1));
        var r = G($"stato {id}");
        Verifica(!r.Ok && r.Testo.Contains("500", StringComparison.Ordinal), "WebException con HTTP 500", r.Testo);
        r = G($"stato {id}");
        Verifica(r.Ok && r.Campo("PaymentStatus") == "PaymentStillInProgress", "lo stato dopo va (Giano ritenta e prosegue)", r.Testo);
    }

    private void GuastoConnessioneChiusa()
    {
        _server.ImpostaGuasto(new Guasto(TipoGuasto.ChiudeConnessione, SoloTipo: 82, Volte: 1));
        var r = G("versione");
        Verifica(!r.Ok && r.Ms < 1500, "eccezione subito, senza aspettare il timeout", r.ToString());
        r = GN("versione");
        Verifica(r.Ok, "la richiesta dopo va", r.Testo);
    }

    private void GuastoJsonMalformato()
    {
        _server.ImpostaGuasto(new Guasto(TipoGuasto.RispostaMalformata, SoloTipo: 82, Volte: 1));
        var r = G("versione");
        Verifica(!r.Ok && r.Testo.Contains("Json", StringComparison.OrdinalIgnoreCase), "Giano non riesce a leggere il JSON", r.Testo);
        r = GN("versione");
        Verifica(r.Ok, "la richiesta dopo va", r.Testo);
    }

    private void GuastoRitardo()
    {
        _server.ImpostaGuasto(new Guasto(TipoGuasto.Ritardo, SoloTipo: 82, RitardoMs: 2000, Volte: 1));
        var r = G("versione");
        Verifica(r.Ok && r.Ms is >= 1900 and < 3000, "2 s di ritardo: risposta letta (sotto i 3 s)", r.ToString());

        _server.ImpostaGuasto(new Guasto(TipoGuasto.Ritardo, SoloTipo: 82, RitardoMs: 4000, Volte: 1));
        r = G("versione");
        Verifica(!r.Ok && r.Testo.Contains("Timeout", StringComparison.Ordinal), "4 s di ritardo: timeout a 3 s", r.ToString());
        Thread.Sleep(1500);
        r = GN("versione");
        Verifica(r.Ok, "la richiesta dopo va", r.Testo);
    }

    private void RispostaPersa()
    {
        _server.ImpostaGuasto(new Guasto(TipoGuasto.NessunaRisposta, SoloTipo: 1, Volte: 1, EseguiComunque: true));
        var r = G("pagamento 10.00");
        Verifica(!r.Ok && r.Testo.Contains("Timeout", StringComparison.Ordinal), "il pagamento va in timeout (Giano: «Errore»)", r.Testo);

        r = GN("sospesi");
        string? orfano = r.Json?["PendingPaymentIds"]?[0]?.ToString();
        Verifica(orfano != null, "sulla VNE il pagamento c'è: pending_list lo mostra", r.Testo);

        // Al pagamento dopo Giano annulla quelli in sospeso (CancelAllPendingPayments, modo 1).
        r = GN($"annulla {orfano} 1");
        Uguale("OperationSuccess", r.Campo("OperationStatus"), "Giano annulla il pagamento orfano");
        Stato(orfano!, "PaymentCancelledWithoutPartialPayment");
        string nuovo = Paga("12.00");
        Verifica(nuovo != orfano, "il pagamento nuovo parte");
    }

    private void Caduta()
    {
        string id = Paga("20.00");
        _cassa.Inserisci(1000);
        _server.ImpostaGuasto(Guasto.Caduta);

        var r = G($"stato-giano {id}", 90_000);
        Uguale("CommunicationsError", r.Campo("Esito"), "dopo 5 tentativi: errore di comunicazione (Giano: «Errore»)");
        Uguale("5", r.Campo("Tentativi"), "tentativi");
        Verifica(r.Ms is >= 18_000 and < 24_000, "in circa 20 s (5 × (3 s di timeout + 1 s di pausa))", $"{r.Ms} ms");

        _server.ImpostaGuasto(Guasto.Nessuno);
        Stato(id, "PaymentStillInProgress", inserito: 10);
        var c = GN($"annulla {id} 1");
        Uguale("OperationSuccess", c.Campo("OperationStatus"), "«Annulla» di Giano dopo l'errore: accetta il parziale");
        Stato(id, "PaymentCancelledWithPartialPaymentNotReturned", inserito: 10);
    }

    private void RichiesteNonSimulate()
    {
        var r = G("grezzo {\"tipo\": 10, \"importo\": 1000}");
        Verifica(r.Ok && r.Testo.Contains("\"req_status\":2", StringComparison.Ordinal) && r.Testo.Contains("\"mess\":101", StringComparison.Ordinal),
            "richiesta 10: req_status 2, mess 101", r.Testo);

        r = G("prelievo 10.00");
        Verifica(!r.Ok, "il prelievo di Giano non va avanti (manca importo nella risposta)", r.Testo);

        r = G("grezzo {\"tipo\": 32, \"refill\": {\"cassette_refill_1\" : 5, }}");
        Verifica(r.Ok && r.Testo.Contains("\"mess\":101", StringComparison.Ordinal), "richiesta 32 con la virgola in fondo (come la scrive Giano): letta, mess 101", r.Testo);

        r = G("grezzo questo non e' JSON");
        Verifica(r.Ok && r.Testo.Contains("\"mess\":100", StringComparison.Ordinal), "corpo non JSON: mess 100", r.Testo);

        r = G("grezzo {\"importo\": 100}");
        Verifica(r.Ok && r.Testo.Contains("\"mess\":100", StringComparison.Ordinal), "senza tipo: mess 100", r.Testo);
    }

    private void Refill()
    {
        int prima = _cassa.Giacenze.Monete.First(x => x.Valore == 200).Quantita;
        var r = GN("refill-inizio");
        Uguale("Success", r.Campo("SuccessStatus"), "inizio refill");
        Verifica(_cassa.InRefill, "la macchina è in refill");

        _cassa.Inserisci(200);
        _cassa.Inserisci(200);
        _cassa.Inserisci(1000);
        Verifica(_cassa.TotaleRefill == 1400, "caricati 14 €", $"{_cassa.TotaleRefill}");

        r = G("pagamento 5.00");
        Uguale("RequestHandlingError", r.Campo("Error"), "pagamento durante il refill: mess 103 (scelta del simulatore)");

        r = GN("cassa");
        Uguale((prima + 2).ToString(CultureInfo.InvariantCulture), r.Json?["Hopper"]?["Coins"]?[7]?["Quantity"]?.ToString(), "moneta_200 aumentata di 2");

        r = GN("refill-fine");
        Uguale("Success", r.Campo("SuccessStatus"), "fine refill");
        Verifica(!_cassa.InRefill, "la macchina non è più in refill");
    }

    private void Trasporto()
    {
        List<InfoScambio> scambi;
        lock (_scambi) scambi = _scambi.ToList();
        var post = scambi.Where(s => s.Metodo == "POST").ToList();

        int conExpect = post.Count(s => s.Expect?.Contains("100-continue", StringComparison.OrdinalIgnoreCase) == true);
        Console.WriteLine($"   richieste POST: {post.Count}, con Expect: 100-continue: {conExpect}, keep-alive: {post.Count(s => s.KeepAlive)}");
        Console.WriteLine($"   versioni HTTP: {string.Join(", ", post.Select(s => s.VersioneHttp).Distinct())}");

        // Una connessione riusata: la stessa porta del client in due richieste di fila.
        int riusi = 0;
        for (int i = 1; i < post.Count; i++)
            if (post[i].Client == post[i - 1].Client) riusi++;
        int connessioni = post.Select(s => s.Client).Distinct().Count();
        Console.WriteLine($"   connessioni diverse: {connessioni}, richieste sulla stessa connessione della precedente: {riusi}");
        Verifica(riusi > post.Count / 2, "HttpWebRequest tiene la connessione aperta e http.sys la riusa", $"{riusi} su {post.Count}");

        List<long> tempi;
        lock (_tempiNormali) tempi = _tempiNormali.OrderBy(x => x).ToList();
        long mediana = tempi.Count == 0 ? -1 : tempi[tempi.Count / 2];
        long massimo = tempi.Count == 0 ? -1 : tempi[^1];
        Console.WriteLine($"   tempi visti da Giano (richieste senza guasti): mediana {mediana} ms, massimo {massimo} ms, su {tempi.Count}");
        Verifica(mediana is >= 0 and < 100, "nessuna attesa di 350 ms sul 100-continue", $"mediana {mediana} ms");

        if (conExpect > 0)
            _osservazioni.Add($"Expect: 100-continue arriva al server in {conExpect} richieste su {post.Count}: http.sys risponde 100 da solo, mediana {mediana} ms.");
        else
            _osservazioni.Add($"Expect: 100-continue non compare fra le intestazioni lette da HttpListener (mediana {mediana} ms).");
    }

    private void DueHttp500()
    {
        // Un client nuovo, cosi' il pool di connessioni parte pulito (limite di Giano: 2, o 10 con Fiskaly).
        _giano.Dispose();
        _giano = new ClienteGianoProcesso(_eseguibile, _url, "Asporto");

        _server.ImpostaGuasto(new Guasto(TipoGuasto.Http500, SoloTipo: 82, Volte: 2));
        var a = G("versione");
        var b = G("versione");
        Verifica(!a.Ok && !b.Ok && a.Testo.Contains("500", StringComparison.Ordinal) && b.Testo.Contains("500", StringComparison.Ordinal), "due HTTP 500", $"{a} | {b}");

        var c = G("versione", 10_000);
        if (c.Ok)
        {
            Verifica(true, "dopo due 500 la richiesta va");
            _osservazioni.Add("Dopo due HTTP 500 di fila il client di Giano ha ancora una connessione: la richiesta dopo va.");
        }
        else
        {
            _osservazioni.Add($"Dopo due HTTP 500 di fila la richiesta dopo fallisce ({c.Testo}, {c.Ms} ms): RestClient di Giano non chiude " +
                              "la risposta d'errore e con il limite di 2 connessioni le richieste aspettano una connessione libera.");
            Console.WriteLine("   (osservazione, non un errore del simulatore: vedi le note in fondo)");
        }
    }
}
