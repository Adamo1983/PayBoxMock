using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using PayBoxMock.Core.Motore;
using PayBoxMock.Core.Protocollo;
using PayBoxMock.Core.Server;
using static PayBoxMock.UiKit;

namespace PayBoxMock;

/// <summary>Le schede Erogatore, Guasti, Storico e Aiuto.</summary>
public sealed partial class MainForm
{
    /// <summary>Una voce di ComboBox: il valore e il testo da mostrare.</summary>
    private sealed record Voce<T>(T Valore, string Testo)
    {
        public override string ToString() => Testo;
    }

    // ================================================================= erogatore e risposte

    private readonly NumericUpDown _tempoErogazione = Num(1500, 0, 60000, 0, 90);
    private readonly CheckBox _limita = Chk("Limita l'erogatore: al massimo");
    private readonly NumericUpDown _limite = Num(0, 0, 9999.99m, 2, 90);
    private readonly TextBox _versione = Txt(string.Empty, 260);
    private readonly NumericUpDown _prossimoId = Num(1, 1, 999_999_999, 0, 110);
    private bool _caricandoErogatore;

    private TabPage CreaSchedaErogatore()
    {
        var pagina = new TabPage("Erogatore e risposte");
        var col = Column();

        _tempoErogazione.Increment = 100;
        _tempoErogazione.Value = Math.Clamp(_cassa.TempoErogazioneMs, 0, 60000);
        _limita.Checked = _cassa.LimiteErogazione != null;
        _limite.Value = Math.Clamp((_cassa.LimiteErogazione ?? _impostazioni.LimiteErogazione) / 100m, 0, 9999.99m);
        _versione.Text = _cassa.Versione;
        _prossimoId.Value = Math.Clamp(_cassa.ProssimoId, 1, 999_999_999);

        _tempoErogazione.ValueChanged += (_, _) => _cassa.TempoErogazioneMs = (int)_tempoErogazione.Value;
        _limita.CheckedChanged += (_, _) => ApplicaLimite();
        _limite.ValueChanged += (_, _) => ApplicaLimite();
        _versione.TextChanged += (_, _) => _cassa.Versione = _versione.Text;
        _prossimoId.ValueChanged += (_, _) =>
        {
            if (!_caricandoErogatore) _cassa.ProssimoId = (long)_prossimoId.Value;
        };

        Suggerisci(_tempoErogazione, Suggerimenti.TempoErogazione);
        Suggerisci(_limita, Suggerimenti.Limita);
        Suggerisci(_limite, Suggerimenti.Limita);
        Suggerisci(_versione, Suggerimenti.Versione);
        Suggerisci(_prossimoId, Suggerimenti.ProssimoId);

        col.Controls.Add(Title("Erogatore"));
        col.Controls.Add(Row(Lbl("Tempo per dare il resto o restituire"), _tempoErogazione, Lbl("ms")));
        col.Controls.Add(Note(
            "In questo tempo il pagamento resta pending con l'inserito oltre l'importo (Giano mostra «Ritirare il resto...»), " +
            "oppure, dopo «Restituisci», pending finché la VNE ha reso. Con 0 la VNE chiude subito.", 620));
        col.Controls.Add(Row(_limita, _limite, Lbl("€ per volta (0 = l'erogatore non dà niente)")));
        col.Controls.Add(Note(
            "Senza limite decidono le giacenze. Col limite la VNE non eroga più di tanto, qualunque siano le giacenze: " +
            "è il modo più rapido per avere «resto non disponibile» (notCompleted) e la restituzione incompleta.", 620));

        col.Controls.Add(Title("Risposte"));
        col.Controls.Add(Row(Lbl("Versione (risposta alla richiesta 82)"), _versione));
        col.Controls.Add(Row(Lbl("Id del prossimo pagamento"), _prossimoId));

        col.Controls.Add(Title("Come si ottengono i casi della finestra «Pagamento con Pay Box» di Giano"));
        col.Controls.Add(Note(
            "• Pagato giusto: «Importo giusto», o i pezzi che fanno l'importo → completed.\r\n" +
            "• Pagato con resto: un pezzo più grande del dovuto → pending con l'inserito oltre l'importo per il tempo qui sopra, poi completed con rest = resto.\r\n" +
            "• Resto non disponibile: giacenze «Vuota» o «Poche monete», oppure l'erogatore limitato, poi più del dovuto → notCompleted con rest minore del resto. Giano mostra «Resto non disponibile» e la cifra che manca.\r\n" +
            "• «Restituisci» di Giano con monete sufficienti: il cliente mette meno del dovuto, Giano preme «Restituisci» → returned con rest uguale all'inserito.\r\n" +
            "• «Restituisci» con monete insufficienti: come sopra con l'erogatore limitato (anche a 0), o con i pezzi finiti nello stacker → returned con rest minore dell'inserito. Giano mostra «Cifra non disponibile».\r\n" +
            "• «Annulla» di Giano prima che il cliente metta soldi → deleted.\r\n" +
            "• Il cliente annulla dalla macchina: «Il cliente annulla» → deleted, o returned se aveva messo soldi (in Giano la finestra resta senza pulsanti accesi: vedi il README).\r\n" +
            "• Un pagamento alla volta: un secondo pagamento con uno aperto riceve mess 105 e Giano mostra «In coda...».\r\n" +
            "• Timeout, req_status 2, HTTP 500, caduta a metà pagamento: scheda «Guasti».", 640));

        pagina.Controls.Add(col);
        return pagina;
    }

    private void ApplicaLimite()
    {
        if (_caricandoErogatore) return;
        int? limite = _limita.Checked ? Euro.DaEuro(_limite.Value) : null;
        _cassa.LimiteErogazione = limite;
        if (limite is int l) _impostazioni.LimiteErogazione = l;
        _traffico.Aggiungi(Core.Registro.TipoRiga.Info, limite is int x
            ? $"Erogatore limitato: al massimo {Euro.Testo(x)} per volta"
            : "Erogatore senza limite: decidono le giacenze");
        RichiediAggiornamento();
    }

    private void AggiornaErogatore()
    {
        _caricandoErogatore = true;
        try
        {
            if (!_prossimoId.Focused) _prossimoId.Value = Math.Clamp(_cassa.ProssimoId, 1, 999_999_999);
        }
        finally
        {
            _caricandoErogatore = false;
        }
    }

    // ================================================================= guasti

    private readonly ComboBox _tipoGuasto = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ComboBox _soloTipo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly ComboBox _mess = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 420 };
    private readonly NumericUpDown _ritardo = Num(5000, 0, 120_000, 0, 90);
    private readonly NumericUpDown _volte = Num(1, 0, 1000, 0, 70);
    private readonly CheckBox _eseguiComunque = Chk("la VNE esegue comunque la richiesta (si perde solo la risposta)");
    private readonly Label _guastoAttuale = new() { AutoSize = true, Font = new Font("Segoe UI", 10F, FontStyle.Bold), Margin = new Padding(3, 8, 3, 8) };

    private TabPage CreaSchedaGuasti()
    {
        var pagina = new TabPage("Guasti");
        var col = Column();

        foreach (var t in Enum.GetValues<TipoGuasto>().Where(x => x != TipoGuasto.Nessuno))
            _tipoGuasto.Items.Add(new Voce<TipoGuasto>(t, Guasto.Nome(t)));
        _tipoGuasto.SelectedIndex = 0;

        _soloTipo.Items.Add(new Voce<int?>(null, "tutte le richieste"));
        foreach (int t in CodiciVne.RichiesteSimulate)
            _soloTipo.Items.Add(new Voce<int?>(t, $"{t}: {CodiciVne.NomeRichiesta(t)}"));
        _soloTipo.SelectedIndex = 0;

        foreach (var (codice, descrizione) in CodiciVne.DescrizioniMess)
            _mess.Items.Add(new Voce<int>(codice, $"{codice}: {descrizione}"));
        _mess.SelectedIndex = 2; // 102

        _ritardo.Increment = 500;

        col.Controls.Add(_guastoAttuale);

        col.Controls.Add(Title("Scorciatoie"));
        col.Controls.Add(Row(
            Suggerisci(Btn("Caduta della VNE (non risponde più)", () => _server.ImpostaGuasto(Guasto.Caduta), 250), Suggerimenti.Caduta),
            Suggerisci(Btn("La VNE torna su", () => _server.ImpostaGuasto(Guasto.Nessuno), 150), Suggerimenti.TornaSu)));
        col.Controls.Add(Row(
            Suggerisci(Btn("Rifiuta il prossimo pagamento (mess 102)", () => _server.ImpostaGuasto(new Guasto(TipoGuasto.ErroreVne, SoloTipo: 1, Mess: 102, Volte: 1)), 280),
                Suggerimenti.RifiutaPagamento),
            Suggerisci(Btn("Prossimo pagamento creato ma senza risposta", () => _server.ImpostaGuasto(new Guasto(TipoGuasto.NessunaRisposta, SoloTipo: 1, Volte: 1, EseguiComunque: true)), 300),
                Suggerimenti.PagamentoSenzaRisposta)));
        col.Controls.Add(Row(
            Suggerisci(Btn("HTTP 500 al prossimo stato (2)", () => _server.ImpostaGuasto(new Guasto(TipoGuasto.Http500, SoloTipo: 2, Volte: 1)), 220),
                Suggerimenti.Http500Stato),
            Suggerisci(Btn("Timeout al prossimo stato (2)", () => _server.ImpostaGuasto(new Guasto(TipoGuasto.NessunaRisposta, SoloTipo: 2, Volte: 1)), 220),
                Suggerimenti.TimeoutStato),
            Suggerisci(Btn("Chiude al prossimo annullo (3)", () => _server.ImpostaGuasto(new Guasto(TipoGuasto.ChiudeConnessione, SoloTipo: 3, Volte: 1, EseguiComunque: true)), 220),
                Suggerimenti.ChiudeAnnullo)));

        col.Controls.Add(Title("Guasto su misura"));
        col.Controls.Add(Row(Lbl("Risposta"), _tipoGuasto, Lbl("a"), _soloTipo));
        col.Controls.Add(Row(Lbl("mess (per req_status 2)"), _mess));
        col.Controls.Add(Row(Lbl("Ritardo"), _ritardo, Lbl("ms     Per quante richieste"), Suggerisci(_volte, Suggerimenti.Volte), Lbl("(0 = finché non lo togli)")));
        col.Controls.Add(Row(Suggerisci(_eseguiComunque, Suggerimenti.EseguiComunque)));
        col.Controls.Add(Row(
            Suggerisci(Btn("Attiva il guasto", AttivaGuasto, 140), Suggerimenti.AttivaGuasto),
            Suggerisci(Btn("Togli il guasto", () => _server.ImpostaGuasto(Guasto.Nessuno), 140), Suggerimenti.TogliGuasto)));

        col.Controls.Add(Title("Cosa fa Giano (dal codice: timeout 3 s, AutomatedPaymentWindowVM)"));
        col.Controls.Add(Note(
            "• Pagamento (1) senza risposta, chiuso, HTTP 500 o JSON rotto: «Errore» subito dopo (3 s col timeout); resta solo «Annulla».\r\n" +
            "• Pagamento (1) con req_status 2 e mess diverso da 105: Giano non ha l'id, prova a leggere lo stato 5 volte (1 s di pausa) e dopo circa 5 s mostra «Errore».\r\n" +
            "• Pagamento (1) con mess 105: «In coda...», Giano riprova ogni secondo.\r\n" +
            "• Stato (2): ogni errore fa ritentare, fino a 5 volte di fila con 1 s di pausa; al quinto «Errore» (circa 20 s se la VNE non risponde, circa 5 s se risponde con un errore). Un errore isolato non si vede.\r\n" +
            "• «Restituisci» quando la VNE non risponde o chiude la connessione (pagamenti in sospeso 5 o annullo 3): «Errore» e la finestra resta bloccata, anche «Annulla» non fa niente; si esce solo chiudendo Giano. È un difetto di Giano (HandlePartialPaymentReturn non rimette isBusy a false).\r\n" +
            "• Caduta a metà pagamento: «Errore» dopo circa 20 s. Con «Annulla» Giano annulla «accettando il parziale», quindi i soldi restano nella VNE (partial), se nel frattempo è tornata su.\r\n" +
            "• «La VNE esegue comunque la richiesta»: per esempio il pagamento esiste sulla VNE ma Giano non ne sa l'id. Al pagamento dopo, Giano annulla i pagamenti in sospeso (5 e 3) prima di chiederne uno nuovo.", 680));

        pagina.Controls.Add(col);
        return pagina;
    }

    private void AttivaGuasto()
    {
        var tipo = ((Voce<TipoGuasto>)_tipoGuasto.SelectedItem!).Valore;
        var soloTipo = ((Voce<int?>)_soloTipo.SelectedItem!).Valore;
        int mess = ((Voce<int>)_mess.SelectedItem!).Valore;
        _server.ImpostaGuasto(new Guasto(tipo, soloTipo, mess, (int)_ritardo.Value, (int)_volte.Value, _eseguiComunque.Checked));
    }

    private void AggiornaGuasto()
    {
        var g = _server.Guasto;
        if (g.Attivo)
        {
            string resto = g.Volte > 0 ? $" (ne restano {_server.VolteRimaste})" : string.Empty;
            _guastoAttuale.Text = $"Guasto attivo: {g.Descrizione()}{resto}";
            _guastoAttuale.ForeColor = Color.Firebrick;
        }
        else
        {
            _guastoAttuale.Text = "Nessun guasto: la VNE risponde normalmente";
            _guastoAttuale.ForeColor = Color.SeaGreen;
        }
    }

    // ================================================================= storico

    private readonly ListView _storico = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        GridLines = true,
        HideSelection = false
    };

    private string _firmaStorico = string.Empty;

    private TabPage CreaSchedaStorico()
    {
        var pagina = new TabPage("Storico");
        _storico.Columns.Add("N.", 60);
        _storico.Columns.Add("Ora", 75);
        _storico.Columns.Add("Operatore", 110);
        _storico.Columns.Add("Importo", 85, HorizontalAlignment.Right);
        _storico.Columns.Add("Inserito", 85, HorizontalAlignment.Right);
        _storico.Columns.Add("Resto/reso", 85, HorizontalAlignment.Right);
        _storico.Columns.Add("Stato", 100);
        _storico.Columns.Add("Come si è chiuso", 600);
        pagina.Controls.Add(_storico);
        return pagina;
    }

    private void AggiornaStorico()
    {
        var pagamenti = _cassa.Storico;
        string firma = string.Join(";", pagamenti.TakeLast(3).Select(p => $"{p.Id}/{p.Stato}/{p.Fase}/{p.Inserito}/{p.Resto}")) + $"#{pagamenti.Count}";
        if (firma == _firmaStorico) return;
        _firmaStorico = firma;

        _storico.BeginUpdate();
        try
        {
            _storico.Items.Clear();
            foreach (var p in pagamenti.Reverse())
            {
                var item = new ListViewItem(p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
                item.SubItems.Add(p.Creato.ToString("HH:mm:ss"));
                item.SubItems.Add(p.Operatore ?? string.Empty);
                item.SubItems.Add(Euro.Testo(p.Importo));
                item.SubItems.Add(Euro.Testo(p.Inserito));
                item.SubItems.Add(p.Stato == StatoPagamento.Pending ? string.Empty : Euro.Testo(p.Resto));
                item.SubItems.Add(p.Stato.Codice());
                item.SubItems.Add(p.Stato == StatoPagamento.Pending ? $"in corso ({p.Fase})" : p.Note);
                item.ForeColor = p.Stato switch
                {
                    StatoPagamento.Completed => Color.DarkGreen,
                    StatoPagamento.NotCompleted => Color.Firebrick,
                    StatoPagamento.Returned when p.Resto < p.RestoDovuto => Color.Firebrick,
                    StatoPagamento.Pending => Color.DarkOrange,
                    _ => Color.DimGray,
                };
                _storico.Items.Add(item);
            }
        }
        finally
        {
            _storico.EndUpdate();
        }
    }

    // ================================================================= aiuto

    private TabPage CreaSchedaAiuto()
    {
        var pagina = new TabPage("Aiuto");
        var testo = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.White,
            Font = new Font("Segoe UI", 9.5F),
            Text =
                "PayBoxMock finge di essere la cassa automatica VNE «Pay Box»: Giano le parla in REST, POST con JSON.\r\n\r\n" +
                "1. LA PORTA 80\r\n" +
                "Giano chiama sempre http://<IP>/selfcashapi/ sulla porta 80 (443 con https), e la porta non si cambia. " +
                "Il simulatore ascolta con http.sys sul prefisso " + ServerVne.PrefissoPredefinito + ", che convive con IIS: " +
                "il «+» vince sull'«*» di IIS solo per quel percorso.\r\n" +
                "Windows lo permette solo a chi ha la prenotazione dell'indirizzo, da fare una volta sola. Due strade:\r\n" +
                "  • «Prenotazione ▾» → «Registra l'indirizzo» (o lo stesso pulsante nell'avviso giallo): Windows chiede i permessi " +
                "di amministratore, PayBoxMock lancia netsh e riavvia il server. La prenotazione resta anche dopo il riavvio del PC.\r\n" +
                "  • a mano, da un PowerShell aperto come amministratore:\r\n" +
                "    " + PrenotazioneIndirizzo.ComandoAggiungi(ServerVne.PrefissoPredefinito) + "\r\n" +
                "Per toglierla: «Prenotazione ▾» → «Togli la prenotazione», o a mano " + PrenotazioneIndirizzo.ComandoTogli(ServerVne.PrefissoPredefinito) + ".\r\n" +
                "Fatta la prenotazione, PayBoxMock non ha bisogno di girare da amministratore.\r\n" +
                "Il prefisso " + ServerVne.PrefissoSenzaPrenotazione + " non chiede prenotazioni (Windows lo riserva a tutti), " +
                "ma va bene solo per un client di prova: Giano il percorso non lo cambia.\r\n\r\n" +
                "2. GIANO\r\n" +
                "Hardware → Pay Box: IP 127.0.0.1 (o l'IP di questo PC, se Giano gira altrove), https spento. " +
                "La VNE deve essere «in uso». Per la prova: Hardware → Pay Box → «Test VNE Automatic Cash», richiesta della versione.\r\n" +
                "Da un altro PC serve anche la porta 80 aperta nel firewall di Windows (se IIS c'è, di solito lo è già).\r\n\r\n" +
                "3. UN PAGAMENTO\r\n" +
                "Giano manda la richiesta 1 con l'importo; qui compare «Pagamento n. ...». Il cliente sei tu: banconote, monete, " +
                "importo libero o «Importo giusto». Giano chiede lo stato (2) ogni mezzo secondo e chiude la sua finestra quando " +
                "legge completed. I casi e come ottenerli sono nella scheda «Erogatore e risposte», i guasti nella scheda «Guasti».\r\n\r\n" +
                "4. FILE\r\n" +
                "Impostazioni e giacenze: " + Impostazioni.Percorso + " (salvate alla chiusura).\r\n" +
                "Log del traffico: " + Core.Registro.RegistroSuFile.CartellaPredefinita + ", un file al giorno.\r\n" +
                "Il protocollo, ricavato dal codice di Giano, con cosa è certo e cosa è dedotto: doc/protocollo-vne.md nel repository.\r\n"
        };
        pagina.Controls.Add(testo);
        return pagina;
    }
}
