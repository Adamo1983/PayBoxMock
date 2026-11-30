using System;
using System.Collections.Generic;
using System.Linq;
using PayBoxMock.Core.Protocollo;

namespace PayBoxMock.Core.Motore;

/// <summary>Esito di una richiesta di pagamento: l'id, oppure il codice mess dell'errore.</summary>
public readonly record struct EsitoPagamento(long? Id, int? Mess);

/// <summary>Esito di un annullo: mess (null se riuscito) e payment_status (OperationStatusCode).</summary>
public readonly record struct EsitoAnnullo(int? Mess, int StatoOperazione);

/// <summary>
/// La VNE simulata: un pagamento alla volta, il cliente che inserisce i contanti (dalla finestra),
/// il resto e le restituzioni dalle giacenze, il refill, l'operatore collegato.
/// <para>
/// E' chiamata da due parti: dal server (le richieste di Giano, su thread del pool) e dalla finestra
/// (il cliente, sul thread della UI). Tutto passa da un lock; gli eventi partono fuori dal lock.
/// </para>
/// <para>
/// Il tempo: quando il cliente ha messo abbastanza, o quando Giano chiede di restituire, la macchina
/// "eroga" per <see cref="TempoErogazioneMs"/>; in quel tempo il pagamento resta pending. La fase si
/// chiude alla prima richiesta di Giano o al primo <see cref="Avanza"/> (la finestra lo chiama col suo
/// timer) dopo la scadenza.
/// </para>
/// </summary>
public sealed class CassaVne
{
    private readonly object _lock = new();
    private readonly Func<DateTime> _ora;
    private readonly Dictionary<long, Pagamento> _pagamenti = new();
    private readonly List<Pagamento> _storico = new();
    private readonly List<string> _noteInAttesa = new();
    private bool _cambiatoInAttesa;

    private Giacenze _giacenze;
    private Pagamento? _corrente;
    private Pagamento? _ultimo;
    private long _prossimoId;
    private string _versione = "PayBoxMock 1.0";
    private int _tempoErogazioneMs = 1500;
    private int? _limiteErogazione;
    private string? _operatore;
    private bool _inRefill;
    private bool _refillAccettaTutto;
    private int _totaleRefill;

    /// <summary>Qualcosa e' cambiato (pagamento, giacenze, operatore, refill).</summary>
    public event EventHandler? Cambiato;

    /// <summary>Una riga per il log: azioni del cliente, cambi di stato, decisioni della macchina.</summary>
    public event EventHandler<string>? Nota;

    public CassaVne(Giacenze? giacenze = null, long prossimoId = 1, Func<DateTime>? orologio = null)
    {
        _giacenze = (giacenze ?? Giacenze.Piena()).Copia();
        _giacenze.Normalizza();
        _prossimoId = Math.Max(1, prossimoId);
        _ora = orologio ?? (() => DateTime.Now);
    }

    // ================================================================= impostazioni

    /// <summary>"version" della risposta 82.</summary>
    public string Versione
    {
        get { lock (_lock) return _versione; }
        set { lock (_lock) _versione = value ?? string.Empty; }
    }

    /// <summary>Quanto dura l'erogazione del resto o la restituzione (0 = subito).</summary>
    public int TempoErogazioneMs
    {
        get { lock (_lock) return _tempoErogazioneMs; }
        set { lock (_lock) _tempoErogazioneMs = Math.Clamp(value, 0, 60_000); }
    }

    /// <summary>
    /// Se impostato, la macchina non eroga piu' di tanto (centesimi) per volta, qualunque siano le
    /// giacenze: 0 vuol dire "erogatore bloccato". Null: decidono solo le giacenze.
    /// </summary>
    public int? LimiteErogazione
    {
        get { lock (_lock) return _limiteErogazione; }
        set { lock (_lock) _limiteErogazione = value is null ? null : Math.Max(0, value.Value); }
    }

    /// <summary>Id del prossimo pagamento.</summary>
    public long ProssimoId
    {
        get { lock (_lock) return _prossimoId; }
        set { Esegui(() => { _prossimoId = Math.Max(1, value); Segna(); }); }
    }

    // ================================================================= stato osservabile

    /// <summary>Il pagamento pending, se c'e' (copia).</summary>
    public Pagamento? Corrente { get { lock (_lock) return _corrente?.Copia(); } }

    /// <summary>L'ultimo pagamento creato, anche se chiuso (copia): la finestra lo lascia in vista.</summary>
    public Pagamento? Ultimo { get { lock (_lock) return _ultimo?.Copia(); } }

    /// <summary>Tutti i pagamenti della sessione, dal piu' vecchio (copie).</summary>
    public IReadOnlyList<Pagamento> Storico { get { lock (_lock) return _storico.Select(x => x.Copia()).ToList(); } }

    /// <summary>Le giacenze (copia).</summary>
    public Giacenze Giacenze { get { lock (_lock) return _giacenze.Copia(); } }

    public string? Operatore { get { lock (_lock) return _operatore; } }
    public bool InRefill { get { lock (_lock) return _inRefill; } }
    public int TotaleRefill { get { lock (_lock) return _totaleRefill; } }

    /// <summary>Modifica le giacenze (dalla finestra). La nota va nel log.</summary>
    public void ModificaGiacenze(Action<Giacenze> modifica, string? nota = null)
    {
        Esegui(() =>
        {
            modifica(_giacenze);
            _giacenze.Normalizza();
            if (nota != null) Annota(nota);
            Segna();
        });
    }

    // ================================================================= richieste di Giano

    /// <summary>Richiesta 1. Un pagamento alla volta: con uno gia' aperto, mess 105.</summary>
    public EsitoPagamento NuovoPagamento(int importo, string? operatore, bool rimborsabile)
    {
        return Esegui(() =>
        {
            AvanzaSenzaLock();

            if (importo <= 0)
                return new EsitoPagamento(null, CodiciVne.MessFormatoRichiesta);

            if (_corrente != null)
            {
                Annota($"Richiesta di pagamento di {Euro.Testo(importo)} rifiutata: c'è già il pagamento {_corrente.Id} in corso (mess 105)");
                return new EsitoPagamento(null, CodiciVne.MessPagamentoInCorso);
            }

            if (_inRefill)
            {
                Annota($"Richiesta di pagamento di {Euro.Testo(importo)} rifiutata: la macchina è in refill (mess 103)");
                return new EsitoPagamento(null, CodiciVne.MessGestioneRichiesta);
            }

            var p = new Pagamento
            {
                Id = _prossimoId++,
                Importo = importo,
                Operatore = operatore,
                Rimborsabile = rimborsabile,
                Creato = _ora(),
            };
            _pagamenti[p.Id] = p;
            _storico.Add(p);
            _corrente = p;
            _ultimo = p;

            string chi = string.IsNullOrEmpty(operatore) ? string.Empty : $", operatore «{operatore}»";
            Annota($"Pagamento {p.Id}: da pagare {Euro.Testo(importo)}{chi}. Il cliente può inserire i contanti.");
            return new EsitoPagamento(p.Id, null);
        });
    }

    /// <summary>Richiesta 2: lo stato di un pagamento (copia), null se l'id non esiste.</summary>
    public Pagamento? Stato(long id)
    {
        return Esegui(() =>
        {
            AvanzaSenzaLock();
            return _pagamenti.TryGetValue(id, out var p) ? p.Copia() : null;
        });
    }

    /// <summary>
    /// Richiesta 3. Modo 1 (AcceptPartialPayment): la macchina tiene quello che c'e' (partial), o
    /// chiude senza soldi (deleted). Modo 2 (ReturnPartialPayment): la macchina restituisce i soldi
    /// inseriti; ci vuole tempo, quindi risponde "in corso" (payment_status 2) e il pagamento diventa
    /// returned quando ha finito: e' l'unico modo perche' Giano interroghi lo stato e veda una
    /// restituzione incompleta («Cifra non disponibile»).
    /// </summary>
    public EsitoAnnullo Annulla(long id, int modo)
    {
        return Esegui(() =>
        {
            AvanzaSenzaLock();

            if (!_pagamenti.TryGetValue(id, out var p))
            {
                Annota($"Annullo del pagamento {id}: id sconosciuto (mess 104)");
                return new EsitoAnnullo(CodiciVne.MessId, CodiciVne.OperazioneFallita);
            }

            if (modo != CodiciVne.AnnulloAccettaParziale && modo != CodiciVne.AnnulloRestituisci)
            {
                Annota($"Annullo del pagamento {id}: tipo_annullamento {modo} sconosciuto (mess 100)");
                return new EsitoAnnullo(CodiciVne.MessFormatoRichiesta, CodiciVne.OperazioneFallita);
            }

            if (p.Stato != StatoPagamento.Pending)
            {
                Annota($"Annullo del pagamento {id}: è già chiuso ({p.Stato.Codice()}), mess 107");
                return new EsitoAnnullo(CodiciVne.MessPagamentoInSospeso, CodiciVne.OperazioneFallita);
            }

            if (p.Fase == FasePagamento.ErogazioneResto)
            {
                Annota($"Annullo del pagamento {id}: la macchina sta già dando il resto, non si annulla (mess 107)");
                return new EsitoAnnullo(CodiciVne.MessPagamentoInSospeso, CodiciVne.OperazioneFallita);
            }

            if (p.Fase == FasePagamento.Restituzione)
                return new EsitoAnnullo(null, CodiciVne.OperazioneInCorso);

            string chi = modo == CodiciVne.AnnulloAccettaParziale
                ? "Annullato da Giano (tipo_annullamento 1, accetta il parziale)"
                : "Annullato da Giano (tipo_annullamento 2, restituisci)";

            if (p.Inserito == 0)
            {
                Chiudi(p, StatoPagamento.Deleted, 0, $"{chi}, nessun contante inserito");
                return new EsitoAnnullo(null, CodiciVne.OperazioneRiuscita);
            }

            if (modo == CodiciVne.AnnulloAccettaParziale)
            {
                Chiudi(p, StatoPagamento.Partial, 0, $"{chi}: la macchina trattiene {Euro.Testo(p.Inserito)}");
                return new EsitoAnnullo(null, CodiciVne.OperazioneRiuscita);
            }

            IniziaRestituzione(p, chi);
            return new EsitoAnnullo(null, CodiciVne.OperazioneInCorso);
        });
    }

    /// <summary>Richiesta 5: gli id dei pagamenti pending (al massimo uno).</summary>
    public IReadOnlyList<long> InSospeso()
    {
        return Esegui<IReadOnlyList<long>>(() =>
        {
            AvanzaSenzaLock();
            return _corrente is { Stato: StatoPagamento.Pending } p ? new[] { p.Id } : Array.Empty<long>();
        });
    }

    /// <summary>Richiesta 40.</summary>
    public void Login(string? operatore)
    {
        Esegui(() =>
        {
            _operatore = string.IsNullOrEmpty(operatore) ? "(senza nome)" : operatore;
            Annota($"Login dell'operatore «{_operatore}»");
        });
    }

    /// <summary>Richiesta 41. Giano la manda dopo ogni pagamento concluso o annullato.</summary>
    public void Logout(string? operatore)
    {
        Esegui(() =>
        {
            string chi = string.IsNullOrEmpty(operatore) ? string.Empty : $" di «{operatore}»";
            Annota($"Logout{chi}");
            _operatore = null;
        });
    }

    /// <summary>Richiesta 30: da qui i contanti inseriti caricano la macchina invece di pagare.</summary>
    public void InizioRefill(bool accettaTutto, string? operatore)
    {
        Esegui(() =>
        {
            _inRefill = true;
            _refillAccettaTutto = accettaTutto;
            _totaleRefill = 0;
            string chi = string.IsNullOrEmpty(operatore) ? string.Empty : $" da «{operatore}»";
            Annota($"Refill iniziato{chi}{(accettaTutto ? " (acceptAll)" : string.Empty)}: i contanti inseriti caricano la macchina");
        });
    }

    /// <summary>Richiesta 31.</summary>
    public void FineRefill(string? operatore)
    {
        Esegui(() =>
        {
            if (_inRefill)
                Annota($"Refill finito: caricati {Euro.Testo(_totaleRefill)}");
            else
                Annota("Fine refill, ma la macchina non era in refill");
            _inRefill = false;
        });
    }

    // ================================================================= il cliente (dalla finestra)

    /// <summary>Il cliente infila un pezzo (moneta o banconota, in centesimi).</summary>
    public void Inserisci(int valore)
    {
        Esegui(() =>
        {
            AvanzaSenzaLock();
            InserisciPezzo(valore, silenzioso: false);
            ValutaCompletamento();
        });
    }

    /// <summary>
    /// Il cliente infila un importo qualunque, scomposto nei pezzi piu' grandi; il conto si fa dopo
    /// l'ultimo pezzo, come se li avesse messi tutti insieme.
    /// </summary>
    public void InserisciImporto(int centesimi)
    {
        Esegui(() =>
        {
            AvanzaSenzaLock();
            if (centesimi <= 0) return;

            var pezzi = Euro.Scomponi(centesimi);
            if (!_inRefill && _corrente is { Fase: FasePagamento.AttesaContanti } p)
                Annota($"Il cliente inserisce {Euro.Testo(centesimi)} ({Euro.Descrivi(pezzi)}) nel pagamento {p.Id}");

            foreach (int pezzo in pezzi)
                InserisciPezzo(pezzo, silenzioso: true);

            if (!_inRefill && _corrente is { } q)
                Annota($"Pagamento {q.Id}: inserito {Euro.Testo(q.Inserito)} su {Euro.Testo(q.Importo)}");

            ValutaCompletamento();
        });
    }

    /// <summary>Il cliente mette esattamente quello che manca.</summary>
    public void InserisciMancante()
    {
        int mancante;
        lock (_lock)
        {
            AvanzaSenzaLock();
            mancante = _corrente is { Fase: FasePagamento.AttesaContanti } p ? p.Mancante : 0;
        }

        if (mancante > 0)
            InserisciImporto(mancante);
        else
            Esegui(() => Annota("Importo giusto: nessun pagamento in attesa di contanti"));
    }

    /// <summary>
    /// Il cliente annulla dallo schermo della macchina: deleted se non aveva messo niente, altrimenti
    /// la macchina gli restituisce i soldi (returned).
    /// </summary>
    public void ClienteAnnulla()
    {
        Esegui(() =>
        {
            AvanzaSenzaLock();
            var p = _corrente;
            if (p == null)
            {
                Annota("Il cliente annulla: nessun pagamento in corso");
                return;
            }

            if (p.Fase != FasePagamento.AttesaContanti)
            {
                Annota($"Il cliente annulla: il pagamento {p.Id} non si può più annullare (la macchina sta erogando)");
                return;
            }

            if (p.Inserito == 0)
                Chiudi(p, StatoPagamento.Deleted, 0, "Annullato dal cliente sullo schermo della VNE, nessun contante inserito");
            else
                IniziaRestituzione(p, "Annullato dal cliente sullo schermo della VNE");
        });
    }

    /// <summary>La macchina chiude il pagamento tenendo i soldi inseriti (partial), senza Giano.</summary>
    public void ChiudiComeParziale()
    {
        Esegui(() =>
        {
            AvanzaSenzaLock();
            var p = _corrente;
            if (p == null || p.Fase != FasePagamento.AttesaContanti)
            {
                Annota("Chiusura come partial: nessun pagamento in attesa di contanti");
                return;
            }

            if (p.Inserito == 0)
                Chiudi(p, StatoPagamento.Deleted, 0, "Chiuso dalla macchina senza contanti inseriti");
            else
                Chiudi(p, StatoPagamento.Partial, 0, $"Chiuso dalla macchina: trattiene {Euro.Testo(p.Inserito)}");
        });
    }

    // ================================================================= tempo

    /// <summary>Chiude l'erogazione in corso se il suo tempo e' passato.</summary>
    public void Avanza() => Esegui(AvanzaSenzaLock);

    private void AvanzaSenzaLock()
    {
        var p = _corrente;
        if (p == null || p.FineFase == null || _ora() < p.FineFase.Value)
            return;

        int obiettivo = Math.Min(p.RestoDovuto, _limiteErogazione ?? int.MaxValue);
        var pezzi = CalcoloResto.Componi(_giacenze.PezziPerResto(), obiettivo, out int erogato);
        _giacenze.Togli(pezzi);
        string quali = pezzi.Count == 0 ? "nessun pezzo" : Euro.Descrivi(pezzi);
        string limite = _limiteErogazione is int l && l < p.RestoDovuto ? $" (erogatore limitato a {Euro.Testo(l)})" : string.Empty;

        if (p.Fase == FasePagamento.ErogazioneResto)
        {
            if (erogato == p.RestoDovuto)
                Chiudi(p, StatoPagamento.Completed, erogato, $"Resto di {Euro.Testo(erogato)} dato: {quali}");
            else
                Chiudi(p, StatoPagamento.NotCompleted, erogato,
                    $"Resto non disponibile{limite}: dati {Euro.Testo(erogato)} su {Euro.Testo(p.RestoDovuto)} ({quali}), " +
                    $"mancano {Euro.Testo(p.RestoDovuto - erogato)}");
        }
        else if (p.Fase == FasePagamento.Restituzione)
        {
            string esito = erogato == p.RestoDovuto
                ? $"resi tutti i {Euro.Testo(erogato)} ({quali})"
                : $"resi {Euro.Testo(erogato)} su {Euro.Testo(p.RestoDovuto)} ({quali}){limite}, mancano {Euro.Testo(p.RestoDovuto - erogato)}";
            Chiudi(p, StatoPagamento.Returned, erogato, $"{p.Note}: {esito}");
        }
    }

    // ================================================================= interni

    private void InserisciPezzo(int valore, bool silenzioso)
    {
        string nome = Euro.IsMoneta(valore) ? $"moneta da {Euro.Taglio(valore)}" : $"banconota da {Euro.Taglio(valore)}";

        if (_inRefill)
        {
            var destinoRefill = _giacenze.Inserisci(valore, _refillAccettaTutto, out int cassettoRefill);
            if (destinoRefill == DestinoPezzo.Rifiutato)
            {
                Annota($"Refill: {nome} rifiutata dalla gettoniera");
                return;
            }

            _totaleRefill += valore;
            Annota($"Refill: {nome} → {Dove(destinoRefill, cassettoRefill)} (caricati {Euro.Testo(_totaleRefill)})");
            return;
        }

        var p = _corrente;
        if (p == null)
        {
            Annota($"Il cliente inserisce una {nome}, ma non c'è un pagamento in corso: la macchina la rende");
            return;
        }

        if (p.Fase != FasePagamento.AttesaContanti)
        {
            Annota($"Il cliente inserisce una {nome}, ma il pagamento {p.Id} non accetta più contanti: la macchina la rende");
            return;
        }

        var destino = _giacenze.Inserisci(valore, accettaTutto: false, out int cassetto);
        if (destino == DestinoPezzo.Rifiutato)
        {
            Annota($"La gettoniera rifiuta la {nome} (non accettata) e la rende al cliente");
            return;
        }

        p.Inserito += valore;
        if (silenzioso)
            Segna();
        else
            Annota($"Il cliente inserisce una {nome} → {Dove(destino, cassetto)}. Pagamento {p.Id}: inserito {Euro.Testo(p.Inserito)} su {Euro.Testo(p.Importo)}");
    }

    private void ValutaCompletamento()
    {
        var p = _corrente;
        if (_inRefill || p == null || p.Fase != FasePagamento.AttesaContanti || p.Inserito < p.Importo)
            return;

        int resto = p.Inserito - p.Importo;
        if (resto == 0)
        {
            Chiudi(p, StatoPagamento.Completed, 0, "Pagato l'importo giusto, niente resto");
            return;
        }

        p.Fase = FasePagamento.ErogazioneResto;
        p.RestoDovuto = resto;
        p.FineFase = _ora().AddMilliseconds(_tempoErogazioneMs);
        Annota($"Pagamento {p.Id}: coperto, la macchina eroga il resto di {Euro.Testo(resto)}" +
               (_tempoErogazioneMs > 0 ? $" (ci mette {_tempoErogazioneMs} ms, intanto lo stato resta pending)" : string.Empty));
        AvanzaSenzaLock();
    }

    private void IniziaRestituzione(Pagamento p, string chi)
    {
        p.Fase = FasePagamento.Restituzione;
        p.RestoDovuto = p.Inserito;
        p.FineFase = _ora().AddMilliseconds(_tempoErogazioneMs);
        p.Note = chi;
        Annota($"Pagamento {p.Id}: {chi}. La macchina restituisce {Euro.Testo(p.Inserito)}" +
               (_tempoErogazioneMs > 0 ? $" (ci mette {_tempoErogazioneMs} ms)" : string.Empty));
        AvanzaSenzaLock();
    }

    private void Chiudi(Pagamento p, StatoPagamento stato, int resto, string nota)
    {
        p.Stato = stato;
        p.Fase = FasePagamento.Concluso;
        p.Resto = resto;
        p.FineFase = null;
        p.Concluso = _ora();
        p.Note = nota;
        if (ReferenceEquals(_corrente, p)) _corrente = null;
        Annota($"Pagamento {p.Id}: {stato.Codice()} ({stato.Descrizione()}). {nota}");
    }

    private static string Dove(DestinoPezzo destino, int cassetto) => destino switch
    {
        DestinoPezzo.Hopper => "hopper (riciclata)",
        DestinoPezzo.StackerMonete => "stacker delle monete (non dà resto)",
        DestinoPezzo.Cassetto => $"cassetto {cassetto} del riciclatore",
        DestinoPezzo.StackerBanconote => "stacker delle banconote (non dà resto)",
        _ => "rifiutata",
    };

    private void Annota(string testo)
    {
        _noteInAttesa.Add(testo);
        _cambiatoInAttesa = true;
    }

    private void Segna() => _cambiatoInAttesa = true;

    private void Esegui(Action azione)
    {
        lock (_lock) azione();
        Notifica();
    }

    private T Esegui<T>(Func<T> funzione)
    {
        T risultato;
        lock (_lock) risultato = funzione();
        Notifica();
        return risultato;
    }

    private void Notifica()
    {
        string[] note;
        bool cambiato;
        lock (_lock)
        {
            if (!_cambiatoInAttesa && _noteInAttesa.Count == 0) return;
            note = _noteInAttesa.ToArray();
            _noteInAttesa.Clear();
            cambiato = _cambiatoInAttesa;
            _cambiatoInAttesa = false;
        }

        foreach (string n in note) Nota?.Invoke(this, n);
        if (cambiato || note.Length > 0) Cambiato?.Invoke(this, EventArgs.Empty);
    }
}
