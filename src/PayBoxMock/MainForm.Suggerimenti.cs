using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using PayBoxMock.Core.Motore;

namespace PayBoxMock;

/// <summary>
/// I suggerimenti che compaiono passando col mouse sui pulsanti: cosa succede se lo premi e cosa fa Giano.
/// Anche sui pulsanti spenti, che da soli in WinForms non mostrano il suggerimento: li gestisce il contenitore.
/// I comportamenti di Giano vengono dal suo codice (AutomatedPaymentWindowVM, VneAutomaticCashDevice).
/// </summary>
public sealed partial class MainForm
{
    private readonly ToolTip _suggerimenti = new()
    {
        AutoPopDelay = 30_000,
        InitialDelay = 400,
        ReshowDelay = 150,
        ShowAlways = true,
    };

    private readonly Dictionary<Control, string> _motiviSpento = new();
    private Control? _spentoSotto;
    private Control? _contenitoreSpento;

    /// <summary>Mette il suggerimento a un controllo; quandoSpento dice perche' e' spento, se lo e'.</summary>
    private T Suggerisci<T>(T controllo, string testo, string? quandoSpento = null) where T : Control
    {
        _suggerimenti.SetToolTip(controllo, Righe(testo));
        if (quandoSpento != null) _motiviSpento[controllo] = quandoSpento;
        return controllo;
    }

    /// <summary>Va a capo intorno ai 75 caratteri: un suggerimento su una riga sola sarebbe largo come lo schermo.</summary>
    internal static string Righe(string testo, int larghezza = 75)
    {
        var sb = new StringBuilder();
        foreach (string paragrafo in testo.Replace("\r\n", "\n").Split('\n'))
        {
            if (sb.Length > 0) sb.Append("\r\n");
            int riga = 0;
            foreach (string parola in paragrafo.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (riga > 0 && riga + 1 + parola.Length > larghezza)
                {
                    sb.Append("\r\n");
                    riga = 0;
                }
                else if (riga > 0)
                {
                    sb.Append(' ');
                    riga++;
                }
                sb.Append(parola);
                riga += parola.Length;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Un pulsante spento non riceve il mouse, quindi il suo suggerimento non compare: il messaggio arriva al
    /// contenitore, che lo mostra lui, con in fondo perche' il pulsante e' spento.
    /// </summary>
    private void SuggerimentiSuiSpenti(Control contenitore)
    {
        foreach (Control figlio in contenitore.Controls)
            SuggerimentiSuiSpenti(figlio);

        if (contenitore.Controls.Count == 0) return;

        contenitore.MouseMove += (_, e) =>
        {
            var figlio = contenitore.GetChildAtPoint(e.Location);
            if (figlio is { Enabled: false, Visible: true })
            {
                if (ReferenceEquals(figlio, _spentoSotto)) return;
                string testo = _suggerimenti.GetToolTip(figlio) ?? string.Empty;
                if (testo.Length == 0) return;

                NascondiSpento();
                if (_motiviSpento.TryGetValue(figlio, out string? motivo))
                    testo += "\r\n\r\n" + Righe("Ora è spento: " + motivo);
                _spentoSotto = figlio;
                _contenitoreSpento = contenitore;
                _suggerimenti.Show(testo, contenitore, e.X + 14, e.Y + 22, _suggerimenti.AutoPopDelay);
            }
            else if (_spentoSotto != null)
            {
                NascondiSpento();
            }
        };
        contenitore.MouseLeave += (_, _) =>
        {
            if (ReferenceEquals(contenitore, _contenitoreSpento)) NascondiSpento();
        };
    }

    private void NascondiSpento()
    {
        if (_contenitoreSpento != null) _suggerimenti.Hide(_contenitoreSpento);
        _spentoSotto = null;
        _contenitoreSpento = null;
    }

    /// <summary>I testi, in un posto solo.</summary>
    private static class Suggerimenti
    {
        // ------------------------------------------------------------- barra del server
        public const string Avvia =
            "Mette in ascolto il server sul prefisso scritto qui a sinistra: da lì Giano trova la VNE. " +
            "Se manca la prenotazione dell'indirizzo compare l'avviso giallo con «Registra l'indirizzo».";
        public const string AvviaSpento = "il server è già in ascolto. Per cambiare prefisso prima «Ferma».";

        public const string Ferma =
            "Ferma il server. Da qui su /selfcashapi/ risponde IIS con un errore (404): durante un pagamento Giano " +
            "ritenta 5 volte e dopo circa 5 s mostra «Errore»; prima di un pagamento «Errore» subito. " +
            "Il pagamento in corso e i soldi inseriti restano: «Avvia» riprende da lì.";
        public const string FermaSpento = "il server è già fermo.";

        public const string PrefissoGiano =
            "Scrive nella casella il prefisso che chiama Giano, http://+:80/selfcashapi/. Per ascoltarci: «Ferma», poi «Avvia».";

        public const string PrefissoProva =
            "Scrive nella casella il prefisso di prova (http://+:80/Temporary_Listen_Addresses/selfcashapi/): non chiede " +
            "la prenotazione, ma Giano non lo raggiunge, perché chiama sempre /selfcashapi/. Serve al collaudo e a " +
            "ClienteGiano. Per ascoltarci: «Ferma», poi «Avvia».";

        public const string Prenotazione =
            "Il menu della prenotazione dell'indirizzo: registrarla (una volta sola, con i permessi di amministratore), " +
            "toglierla, vedere per chi è, copiare il comando da lanciare a mano.";

        public const string RiavviaAmministratore =
            "Chiude PayBoxMock e lo riapre come amministratore: Windows chiede i permessi. Così ascolta anche senza " +
            "prenotazione, ma i permessi li chiede a ogni avvio: meglio «Registra l'indirizzo», una volta sola.";

        public const string MenuRegistra =
            "Windows chiede i permessi di amministratore; PayBoxMock lancia netsh http add urlacl sul prefisso scritto, " +
            "per il tuo utente, e riavvia il server. La prenotazione resta anche dopo il riavvio del PC.";
        public const string MenuTogli =
            "Toglie la prenotazione del prefisso scritto (con i permessi di amministratore). Il server in ascolto " +
            "continua finché non lo fermi; al prossimo avvio servirà di nuovo la prenotazione.";
        public const string MenuMostra = "Dice per quale utente è prenotato il prefisso scritto. Non chiede permessi.";
        public const string MenuCopia =
            "Copia negli appunti il comando netsh da lanciare a mano in un PowerShell aperto come amministratore.";

        // ------------------------------------------------------------- avviso giallo
        public const string AvvisoCopia =
            "Copia negli appunti il comando netsh scritto qui sopra, da lanciare a mano in un PowerShell aperto come amministratore.";
        public const string AvvisoProva =
            "Passa al prefisso di prova, che non chiede la prenotazione, e avvia il server. Va bene per ClienteGiano e il collaudo, non per Giano.";
        public const string AvvisoChiudi = "Nasconde l'avviso. Il server resta com'è.";

        // ------------------------------------------------------------- traffico
        public const string FinestraLog =
            "Apre il traffico in una finestra grande, con i filtri (RX, TX, note, errori), la ricerca e il salvataggio su file.";
        public const string PulisciLog = "Svuota il traffico nel pannello e nella finestra del log. Il file del giorno resta com'è.";
        public const string CopiaTutto = "Copia negli appunti tutto il traffico in memoria, con data e ora.";
        public const string CartellaLog = "Apre la cartella dei file del log (%LOCALAPPDATA%\\PayBoxMock\\logs), uno al giorno.";
        public const string RegistraSuFile = "Scrive ogni riga del traffico nel file del giorno.";
        public const string DettagliHttp =
            "Per ogni richiesta scrive anche le intestazioni HTTP: Expect: 100-continue, Connection, keep-alive, Content-Length.";
        public const string NascondiRoutine =
            "Nasconde nel pannello le richieste di stato (2), che Giano manda ogni mezzo secondo durante un pagamento, " +
            "e di versione (82). Il file le ha tutte.";

        // ------------------------------------------------------------- il cliente
        public static string Banconota(int valore) =>
            $"Il cliente infila una banconota da {Euro.Taglio(valore)}.\n" +
            "Va nel cassetto del riciclatore del suo taglio, che dà resto; se il cassetto non c'è o è pieno, nello " +
            "stacker, che non dà resto.\n" +
            "Se con questa il pagamento è coperto, la VNE dà il resto: Giano mostra «Ritirare il resto...», poi " +
            "«Pagamento completato». Se il resto non c'è: «Resto non disponibile».\n" +
            "In refill la banconota carica la macchina.";

        public static string Moneta(int valore) =>
            $"Il cliente infila una moneta da {Euro.Taglio(valore)}.\n" +
            "Va nell'hopper, che dà resto, se è «Riciclata» e c'è posto; altrimenti nello stacker. Se non è " +
            "«Accettata» la VNE la rende subito.\n" +
            "Se con questa il pagamento è coperto, la VNE dà il resto («Ritirare il resto...», poi «Pagamento completato»).\n" +
            "In refill la moneta carica la macchina.";

        public const string ContantiSpento = "si accende quando Giano chiede un pagamento (o con il refill).";

        public const string Inserisci =
            "Il cliente infila l'importo scritto a sinistra, scomposto nei pezzi più grandi (23,50 € = 20 € + 2 € + 1 € " +
            "+ 50 cent) e contato tutto insieme. Più del dovuto: la VNE dà il resto. In refill carica la macchina.";

        public const string ImportoGiusto =
            "Il cliente mette esattamente quello che manca. Giano mostra «Pagamento completato» e chiude la sua finestra dopo 2 s.";

        public const string PagamentoSpento = "si accende con un pagamento in attesa di contanti.";

        public const string ClienteAnnulla =
            "Il cliente annulla dallo schermo della VNE.\n" +
            "Senza soldi inseriti il pagamento diventa deleted: Giano resta su «In attesa del pagamento...» e si chiude con «Annulla».\n" +
            "Con soldi inseriti la VNE li restituisce (returned) e in Giano non si accende nessun pulsante (difetto noto). " +
            "Per uscire: «Caduta della VNE», aspetta «Errore» (circa 20 s), «La VNE torna su», poi «Annulla» in Giano.";

        public const string Parziale =
            "La VNE chiude il pagamento tenendo i soldi inseriti (partial), come dopo l'«Annulla» di Giano.\n" +
            "In Giano, con soldi inseriti, non si accende nessun pulsante, come con «Il cliente annulla» (stessa uscita). " +
            "Senza soldi il pagamento è deleted.";

        // ------------------------------------------------------------- giacenze
        public const string Piena = "Riempie hopper e cassetti (gli stacker restano come sono): il resto c'è quasi sempre.";

        public const string Vuota =
            "Svuota hopper e cassetti.\n" +
            "Con più del dovuto la VNE non ha il resto: Giano mostra «Resto non disponibile» e la cifra che manca.\n" +
            "Dopo «Restituisci» la VNE rende solo i pezzi finiti nei cassetti: una banconota da 100 € va nello stacker " +
            "e dà «Cifra non disponibile».";

        public const string PocheMonete =
            "Una moneta per taglio (due da 1 cent) e cassetti vuoti: 3,89 € di resto in tutto. Con 50 € su 20 Giano " +
            "mostra «Resto non disponibile» con 26,11 €.";

        public const string SvuotaStacker = "Azzera gli stacker, come quando si ritira l'incasso. Il resto disponibile non cambia.";

        // ------------------------------------------------------------- erogatore
        public const string TempoErogazione =
            "Quanto ci mette la VNE a dare il resto o a restituire. In questo tempo Giano vede il pagamento ancora in " +
            "corso («Ritirare il resto...» o «Ritirare la cifra...»). Con 0 chiude subito.";

        public const string Limita =
            "Con la spunta la VNE non eroga più della cifra a destra, qualunque siano le giacenze; con 0 non dà né resto né restituzioni.\n" +
            "È il modo più rapido per «Resto non disponibile» (il cliente paga più del dovuto) e «Cifra non disponibile» " +
            "(paga meno, poi «Restituisci» in Giano).";

        public const string Versione = "Il testo che Giano legge come versione: Hardware → Pay Box → «Test» → «Versione».";
        public const string ProssimoId = "L'id che avrà il prossimo pagamento.";

        // ------------------------------------------------------------- guasti
        private const string AttenzioneRestituisci =
            "\nAttenzione: se in Giano premi «Restituisci» mentre la VNE non risponde, la finestra di Giano resta bloccata " +
            "e si chiude solo chiudendo Giano (difetto di Giano).";

        public const string Caduta =
            "Da ora la VNE non risponde a nessuna richiesta: Giano va in timeout dopo 3 s.\n" +
            "Prima di un pagamento: «Errore» dopo 3 s. Durante un pagamento: «Errore» dopo circa 20 s (5 tentativi). " +
            "Il pagamento e i soldi inseriti restano.\n" +
            "Vale finché non premi «La VNE torna su»." + AttenzioneRestituisci;

        public const string TornaSu =
            "Toglie qualunque guasto: la VNE risponde di nuovo. Dopo una caduta, «Annulla» in Giano annulla il " +
            "pagamento tenendo i soldi nella VNE (partial).";

        public const string RifiutaPagamento =
            "Alla prossima richiesta di pagamento la VNE risponde req_status 2, mess 102, senza id. Giano prova a " +
            "leggere lo stato 5 volte e dopo circa 5 s mostra «Errore»; poi «Annulla». Vale una volta.";

        public const string PagamentoSenzaRisposta =
            "La VNE crea il prossimo pagamento ma la risposta si perde: Giano va in timeout dopo 3 s e mostra «Errore». " +
            "Con «Annulla» Giano annulla anche il pagamento rimasto sulla VNE (deleted). Vale una volta.";

        public const string Http500Stato =
            "La prossima richiesta di stato riceve HTTP 500. Giano ritenta dopo 1 s e va avanti: non si vede niente. Vale una volta.";

        public const string TimeoutStato =
            "La prossima richiesta di stato resta senza risposta. Giano ritenta dopo 3 s di timeout e 1 s di pausa e va " +
            "avanti: il pagamento si ferma per circa 4 s. Vale una volta.";

        public const string ChiudeAnnullo =
            "Al prossimo annullo la VNE esegue l'annullo, ma chiude la connessione senza rispondere. Vale una volta.\n" +
            "Dopo «Annulla» Giano chiude lo stesso la sua finestra (l'errore va solo nel suo log).\n" +
            "Dopo «Restituisci» Giano mostra «Errore» e la finestra resta bloccata (difetto di Giano): si esce solo " +
            "chiudendo Giano. La VNE intanto restituisce i soldi.";

        public const string AttivaGuasto =
            "Attiva il guasto scelto qui sopra: la risposta, a quale richiesta, il mess, il ritardo e per quante richieste.";
        public const string TogliGuasto = "Toglie qualunque guasto: la VNE risponde di nuovo normalmente.";

        public const string EseguiComunque =
            "Con la spunta la VNE esegue la richiesta e si perde solo la risposta: per esempio il pagamento esiste sulla " +
            "VNE ma Giano non ne conosce l'id. Vale per nessuna risposta, HTTP 500, connessione chiusa e JSON malformato.";

        public const string Volte =
            "Per quante richieste vale il guasto, contando solo quelle del tipo scelto. 0 = finché non lo togli.";
    }

    /// <summary>I suggerimenti dei pulsanti dei contanti, uno per taglio.</summary>
    private void SuggerimentiContanti()
    {
        foreach (var b in _pulsantiContanti)
        {
            if (b.Tag is not int valore) continue;
            Suggerisci(b, Euro.IsMoneta(valore) ? Suggerimenti.Moneta(valore) : Suggerimenti.Banconota(valore), Suggerimenti.ContantiSpento);
        }
    }

    /// <summary>Quanti controlli hanno un suggerimento (per la prova a riga di comando).</summary>
    internal int ContaSuggerimenti() =>
        Tutti(this).Count(c => !string.IsNullOrEmpty(_suggerimenti.GetToolTip(c)));

    private static IEnumerable<Control> Tutti(Control radice)
    {
        foreach (Control c in radice.Controls)
        {
            yield return c;
            foreach (var d in Tutti(c)) yield return d;
        }
    }
}
