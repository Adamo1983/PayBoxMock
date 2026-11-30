using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PayBoxMock.Core.Motore;
using PayBoxMock.Core.Protocollo;
using PayBoxMock.Core.Registro;

namespace PayBoxMock.Core.Server;

/// <summary>Un giro richiesta/risposta, per la finestra (ultima richiesta) e per il collaudo.</summary>
public sealed record InfoScambio(
    long Numero,
    DateTime Ora,
    string Client,
    string Metodo,
    string Percorso,
    int? TipoRichiesta,
    string Richiesta,
    int StatoHttp,
    string? Risposta,
    long Millisecondi,
    string? Expect,
    string? Connessione,
    bool KeepAlive,
    string VersioneHttp,
    string? Guasto);

/// <summary>Avvio non riuscito, con la spiegazione per l'operatore e, se serve, il comando netsh.</summary>
public sealed class ErroreAvvioServer : Exception
{
    public ErroreAvvioServer(string messaggio, int codice, string? comandoUrlacl)
        : base(messaggio)
    {
        Codice = codice;
        ComandoUrlacl = comandoUrlacl;
    }

    /// <summary>Codice Win32 di HttpListenerException (5 = accesso negato).</summary>
    public int Codice { get; }

    public string? ComandoUrlacl { get; }
}

/// <summary>
/// Il server HTTP della VNE simulata, su http.sys (<see cref="HttpListener"/>).
/// <para>
/// Giano chiama sempre http(s)://&lt;IP&gt;/selfcashapi/ sulla porta 80 (443 con https), senza porta
/// configurabile. Sul PC dell'ufficio la 80 e' di IIS (registrato su http://*:80/): un socket normale
/// non la puo' aprire, mentre http.sys smista per prefisso, e il "+" di http://+:80/selfcashapi/ vince
/// sull'"*" di IIS solo per quel percorso. Il resto della porta 80 resta a IIS.
/// </para>
/// <para>
/// Il prefisso va prenotato una volta, da amministratore (netsh http add urlacl), oppure il simulatore
/// va avviato come amministratore. Il prefisso http://+:80/Temporary_Listen_Addresses/ e' prenotato
/// per tutti da Windows: va bene per il collaudo, non per Giano, che il percorso non lo cambia.
/// </para>
/// </summary>
public sealed class ServerVne : IDisposable
{
    public const string PrefissoPredefinito = "http://+:80/selfcashapi/";
    public const string PrefissoSenzaPrenotazione = "http://+:80/Temporary_Listen_Addresses/selfcashapi/";

    private readonly CassaVne _cassa;
    private readonly GestoreRichieste _gestore;
    private readonly RegistroTraffico _log;
    private readonly object _statoLock = new();
    private readonly ConcurrentDictionary<HttpListenerContext, DateTime> _trattenute = new();
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Guasto _guasto = Guasto.Nessuno;
    private int _volteRimaste;
    private long _numero;

    public ServerVne(CassaVne cassa, RegistroTraffico log)
    {
        _cassa = cassa;
        _gestore = new GestoreRichieste(cassa);
        _log = log;
    }

    /// <summary>Un giro richiesta/risposta e' finito (anche senza risposta, per un guasto).</summary>
    public event EventHandler<InfoScambio>? ScambioConcluso;

    /// <summary>Avviato, fermato, guasto cambiato.</summary>
    public event EventHandler? StatoCambiato;

    public bool InAscolto
    {
        get { lock (_statoLock) return _listener?.IsListening == true; }
    }

    public string? Prefisso { get; private set; }

    /// <summary>Scrive nel log anche le intestazioni HTTP (Expect, Connection, keep-alive...).</summary>
    public bool DettagliHttp { get; set; }

    /// <summary>Per quanto si tiene aperta una richiesta senza risposta prima di chiuderla.</summary>
    public int TrattieniPerSecondi { get; set; } = 30;

    public Guasto Guasto
    {
        get { lock (_statoLock) return _guasto; }
    }

    /// <summary>Quante richieste mancano prima che il guasto si spenga da solo (0 se non ha un limite).</summary>
    public int VolteRimaste
    {
        get { lock (_statoLock) return _volteRimaste; }
    }

    /// <summary>Il comando della prenotazione per l'utente corrente (la finestra lo costruisce con WindowsIdentity).</summary>
    public static string ComandoUrlacl(string prefisso) =>
        $"netsh http add urlacl url={prefisso} user=\"{Environment.UserDomainName}\\{Environment.UserName}\"";

    // ================================================================= avvio e arresto

    public void Avvia(string prefisso)
    {
        Ferma();
        prefisso = (prefisso ?? string.Empty).Trim();

        var listener = new HttpListener();
        try
        {
            listener.Prefixes.Add(prefisso);
        }
        catch (ArgumentException ex)
        {
            Chiudi(listener);
            throw new ErroreAvvioServer(
                $"Prefisso non valido: «{prefisso}». Deve essere come {PrefissoPredefinito}, con la barra in fondo. ({ex.Message})",
                0, null);
        }

        try
        {
            listener.Start();
        }
        catch (HttpListenerException ex)
        {
            Chiudi(listener);
            throw new ErroreAvvioServer(Spiega(ex, prefisso), ex.ErrorCode, ex.ErrorCode == 5 ? ComandoUrlacl(prefisso) : null);
        }

        // IgnoreWriteExceptions resta false: se il client se n'e' andato (timeout) Scrivi lo deve sapere.
        var cts = new CancellationTokenSource();
        lock (_statoLock)
        {
            _listener = listener;
            _cts = cts;
            Prefisso = prefisso;
        }

        _ = Task.Run(() => CicloAscoltoAsync(listener, cts.Token));
        _log.Aggiungi(TipoRiga.Ok, $"In ascolto su {prefisso}");
        StatoCambiato?.Invoke(this, EventArgs.Empty);
    }

    public void Ferma()
    {
        HttpListener? listener;
        CancellationTokenSource? cts;
        lock (_statoLock)
        {
            listener = _listener;
            cts = _cts;
            _listener = null;
            _cts = null;
        }

        if (listener == null) return;

        cts?.Cancel();
        RilasciaTrattenute();
        Chiudi(listener);
        cts?.Dispose();
        _log.Aggiungi(TipoRiga.Info, "Server fermato");
        StatoCambiato?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() => Ferma();

    private static void Chiudi(HttpListener listener)
    {
        try
        {
            if (listener.IsListening) listener.Stop();
            listener.Close();
        }
        catch (Exception)
        {
            // Un listener mai partito o gia' chiuso: niente da fare.
        }
    }

    private static string Spiega(HttpListenerException ex, string prefisso) => ex.ErrorCode switch
    {
        5 => $"Accesso negato: Windows non lascia a questo utente ascoltare su {prefisso}. " +
             "Manca la prenotazione dell'indirizzo (netsh http add urlacl), che si fa una volta sola da amministratore.",
        183 => $"Il prefisso {prefisso} è già in uso da un altro programma che passa da http.sys (forse un altro PayBoxMock aperto).",
        32 => $"La porta di {prefisso} è occupata da un programma che non passa da http.sys.",
        _ => $"Avvio non riuscito su {prefisso} (errore {ex.ErrorCode}): {ex.Message}",
    };

    // ================================================================= guasti

    public void ImpostaGuasto(Guasto guasto)
    {
        lock (_statoLock)
        {
            _guasto = guasto;
            _volteRimaste = guasto.Volte;
        }

        if (guasto.Attivo)
            _log.Aggiungi(TipoRiga.Errore, $"Guasto attivo: {guasto.Descrizione()}");
        else
            _log.Aggiungi(TipoRiga.Ok, "Guasto tolto: la VNE risponde normalmente");

        if (guasto.Tipo != TipoGuasto.NessunaRisposta)
            RilasciaTrattenute();

        StatoCambiato?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Il guasto da applicare a questa richiesta, contando le volte.</summary>
    private Guasto? PrendiGuasto(int? tipoRichiesta)
    {
        Guasto guasto;
        bool esaurito = false;
        lock (_statoLock)
        {
            if (!_guasto.SiApplicaA(tipoRichiesta)) return null;
            guasto = _guasto;
            if (guasto.Volte > 0)
            {
                _volteRimaste--;
                if (_volteRimaste <= 0)
                {
                    _guasto = Guasto.Nessuno;
                    _volteRimaste = 0;
                    esaurito = true;
                }
            }
        }

        if (esaurito)
        {
            _log.Aggiungi(TipoRiga.Ok, "Guasto esaurito: dalla prossima richiesta la VNE risponde normalmente");
            StatoCambiato?.Invoke(this, EventArgs.Empty);
        }

        return guasto;
    }

    private void Trattieni(HttpListenerContext ctx)
    {
        _trattenute[ctx] = DateTime.Now;
        int secondi = Math.Max(1, TrattieniPerSecondi);
        _ = Task.Delay(TimeSpan.FromSeconds(secondi)).ContinueWith(_ => Rilascia(ctx), TaskScheduler.Default);
    }

    private void RilasciaTrattenute()
    {
        foreach (var ctx in _trattenute.Keys.ToList())
            Rilascia(ctx);
    }

    private void Rilascia(HttpListenerContext ctx)
    {
        if (!_trattenute.TryRemove(ctx, out _)) return;
        try
        {
            ctx.Response.Abort();
        }
        catch (Exception)
        {
            // Il client se n'e' gia' andato (timeout): la connessione non c'e' piu'.
        }
    }

    // ================================================================= richieste

    private async Task CicloAscoltoAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (ct.IsCancellationRequested || !listener.IsListening)
            {
                break;
            }
            catch (HttpListenerException ex)
            {
                _log.Aggiungi(TipoRiga.Errore, $"Errore in ascolto: {ex.Message} ({ex.ErrorCode})");
                continue;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            _ = Task.Run(() => GestisciAsync(ctx));
        }
    }

    private async Task GestisciAsync(HttpListenerContext ctx)
    {
        var cronometro = Stopwatch.StartNew();
        long numero = Interlocked.Increment(ref _numero);
        var req = ctx.Request;
        string client = req.RemoteEndPoint?.ToString() ?? "?";
        string percorso = req.Url?.AbsolutePath ?? "?";
        string? expect = req.Headers["Expect"];
        string? connessione = req.Headers["Connection"];
        string versioneHttp = req.ProtocolVersion.ToString();

        string corpo;
        try
        {
            using var reader = new StreamReader(req.InputStream, Encoding.UTF8);
            corpo = await reader.ReadToEndAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Aggiungi(TipoRiga.Errore, $"{client}: richiesta interrotta mentre arrivava il corpo ({ex.Message})");
            Abbatti(ctx);
            return;
        }

        var richiesta = Json.Leggi(corpo, out string? erroreJson);
        int? tipo = richiesta is null ? null : Json.Intero(richiesta["tipo"]);

        _log.Aggiungi(TipoRiga.Rx, $"{client} {req.HttpMethod} {percorso} {corpo.Trim()}", tipo);
        if (DettagliHttp)
        {
            _log.Aggiungi(TipoRiga.Info,
                $"     HTTP/{versioneHttp}, Expect: {expect ?? "-"}, Connection: {connessione ?? "-"}, keep-alive: {(req.KeepAlive ? "sì" : "no")}, " +
                $"Content-Length: {req.ContentLength64}, Content-Type: {(string.IsNullOrEmpty(req.ContentType) ? "-" : req.ContentType)}",
                tipo);
        }

        void Concluso(int statoHttp, string? risposta, string? guasto) =>
            ScambioConcluso?.Invoke(this, new InfoScambio(numero, DateTime.Now, client, req.HttpMethod, percorso, tipo, corpo,
                statoHttp, risposta, cronometro.ElapsedMilliseconds, expect, connessione, req.KeepAlive, versioneHttp, guasto));

        // Un browser che apre l'indirizzo: due righe per dire che il simulatore c'e'.
        if (req.HttpMethod == "GET")
        {
            string testo = $"PayBoxMock: simulatore della cassa automatica VNE «Pay Box», in ascolto su {Prefisso}.\r\n" +
                           "Giano manda POST con un JSON che ha il campo \"tipo\" (vedi doc/protocollo-vne.md).\r\n";
            Scrivi(ctx, 200, "text/plain; charset=utf-8", testo);
            _log.Aggiungi(TipoRiga.Tx, $"200 in {cronometro.ElapsedMilliseconds} ms (pagina di prova per il browser)");
            Concluso(200, testo, null);
            return;
        }

        if (req.HttpMethod != "POST")
        {
            Scrivi(ctx, 405, "text/plain; charset=utf-8", "Solo POST\r\n");
            _log.Aggiungi(TipoRiga.Errore, $"405 in {cronometro.ElapsedMilliseconds} ms: metodo {req.HttpMethod} non previsto");
            Concluso(405, null, null);
            return;
        }

        var guasto = PrendiGuasto(tipo);
        string? nomeGuasto = guasto?.Descrizione();

        if (guasto is { Tipo: TipoGuasto.Ritardo })
            await Task.Delay(Math.Max(0, guasto.RitardoMs)).ConfigureAwait(false);

        // La risposta "vera" della macchina: si calcola anche con i guasti che perdono solo la risposta.
        string? json = null;
        if (guasto is null || !guasto.SaltaLaMacchina)
        {
            try
            {
                var risposta = richiesta is null
                    ? GestoreRichieste.Errore(null, CodiciVne.MessFormatoRichiesta)
                    : _gestore.Rispondi(richiesta);
                json = Json.Scrivi(risposta);
            }
            catch (Exception ex)
            {
                // Non dovrebbe succedere: lo si dice come errore della VNE, non come HTTP 500.
                _log.Aggiungi(TipoRiga.Errore, $"Errore interno del simulatore: {ex.GetType().Name}: {ex.Message}", tipo);
                json = Json.Scrivi(GestoreRichieste.Errore(tipo, CodiciVne.MessGestioneRichiesta));
            }

            if (richiesta is null)
                _log.Aggiungi(TipoRiga.Errore, $"JSON non leggibile ({erroreJson}): risposta mess 100", tipo);
        }

        switch (guasto?.Tipo)
        {
            case TipoGuasto.NessunaRisposta:
                Trattieni(ctx);
                _log.Aggiungi(TipoRiga.Errore, $"Nessuna risposta (guasto){(json != null ? $"; la VNE l'ha eseguita, avrebbe risposto {json}" : string.Empty)}", tipo);
                Concluso(0, null, nomeGuasto);
                return;

            case TipoGuasto.ChiudeConnessione:
                Abbatti(ctx);
                _log.Aggiungi(TipoRiga.Errore, $"Connessione chiusa senza risposta (guasto){(json != null ? $"; la VNE l'ha eseguita, avrebbe risposto {json}" : string.Empty)}", tipo);
                Concluso(0, null, nomeGuasto);
                return;

            case TipoGuasto.Http500:
                const string testo500 = "Internal Server Error (PayBoxMock, guasto simulato)";
                bool scritto500 = Scrivi(ctx, 500, "text/plain; charset=utf-8", testo500);
                _log.Aggiungi(TipoRiga.Errore, $"500 in {cronometro.ElapsedMilliseconds} ms (guasto){(scritto500 ? string.Empty : ", ma il client se n'era già andato")}{(json != null ? $"; la VNE l'ha eseguita, avrebbe risposto {json}" : string.Empty)}", tipo);
                Concluso(500, testo500, nomeGuasto);
                return;

            case TipoGuasto.RispostaMalformata:
                string troncato = "{\"tipo\": " + (tipo?.ToString() ?? "0") + ", \"req_sta";
                bool scrittoMalformato = Scrivi(ctx, 200, "application/json", troncato);
                _log.Aggiungi(TipoRiga.Errore, $"200 in {cronometro.ElapsedMilliseconds} ms con JSON troncato (guasto): {troncato}{(scrittoMalformato ? string.Empty : ", ma il client se n'era già andato")}", tipo);
                Concluso(200, troncato, nomeGuasto);
                return;

            case TipoGuasto.ErroreVne:
                json = Json.Scrivi(GestoreRichieste.Errore(tipo, guasto.Mess));
                break;
        }

        bool scritto = Scrivi(ctx, 200, "application/json", json!);
        string nota = guasto is null ? string.Empty : " (guasto)";
        if (scritto)
            _log.Aggiungi(guasto is null ? TipoRiga.Tx : TipoRiga.Errore, $"200 in {cronometro.ElapsedMilliseconds} ms{nota} {json}", tipo);
        else
            _log.Aggiungi(TipoRiga.Errore, $"Risposta non consegnata dopo {cronometro.ElapsedMilliseconds} ms: il client ha chiuso la connessione (timeout?) {json}", tipo);
        Concluso(scritto ? 200 : 0, json, nomeGuasto);
    }

    /// <summary>Scrive la risposta e chiude; false se il client non c'e' piu'.</summary>
    private static bool Scrivi(HttpListenerContext ctx, int stato, string contentType, string testo)
    {
        try
        {
            byte[] dati = new UTF8Encoding(false).GetBytes(testo);
            var r = ctx.Response;
            r.StatusCode = stato;
            r.ContentType = contentType;
            r.ContentLength64 = dati.Length;
            r.OutputStream.Write(dati, 0, dati.Length);
            r.OutputStream.Close();
            r.Close();
            return true;
        }
        catch (Exception)
        {
            Abbatti(ctx);
            return false;
        }
    }

    private static void Abbatti(HttpListenerContext ctx)
    {
        try
        {
            ctx.Response.Abort();
        }
        catch (Exception)
        {
            // gia' chiusa
        }
    }
}
