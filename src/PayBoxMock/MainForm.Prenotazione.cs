using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using PayBoxMock.Core.Registro;
using PayBoxMock.Core.Server;

namespace PayBoxMock;

/// <summary>
/// La prenotazione dell'indirizzo dalla finestra: «Registra l'indirizzo» lancia netsh da amministratore (con la
/// richiesta del Controllo dell'account utente), poi riavvia il server; «Togli la prenotazione» la toglie.
/// </summary>
public sealed partial class MainForm
{
    private Button _btnRegistraAvviso = null!;
    private bool _prenotazioneInCorso;

    private Button CreaPulsantePrenotazione()
    {
        var menu = new ContextMenuStrip { ShowItemToolTips = true };
        menu.Items.Add("Registra l'indirizzo (chiede i permessi di amministratore)", null, async (_, _) => await RegistraIndirizzoAsync())
            .ToolTipText = Righe(Suggerimenti.MenuRegistra);
        menu.Items.Add("Togli la prenotazione (chiede i permessi di amministratore)", null, async (_, _) => await TogliPrenotazioneAsync())
            .ToolTipText = Righe(Suggerimenti.MenuTogli);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Mostra chi ha la prenotazione di questo indirizzo", null, (_, _) => MostraPrenotazione())
            .ToolTipText = Righe(Suggerimenti.MenuMostra);
        menu.Items.Add("Copia il comando da lanciare a mano", null, (_, _) => MostraComandoUrlacl())
            .ToolTipText = Righe(Suggerimenti.MenuCopia);

        var b = new Button { Text = "Prenotazione ▾", Width = 120, Height = 27 };
        b.Click += (_, _) => menu.Show(b, new Point(0, b.Height));
        return b;
    }

    private bool PrefissoValido(string prefisso)
    {
        bool ok = (prefisso.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || prefisso.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                  && prefisso.EndsWith('/') && !prefisso.Contains(' ') && !prefisso.Contains('"');
        if (!ok)
            MessageBox.Show(this, $"Il prefisso «{prefisso}» non va bene: deve essere come {ServerVne.PrefissoPredefinito}, con la barra in fondo.",
                "Prenotazione dell'indirizzo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return ok;
    }

    private async Task RegistraIndirizzoAsync()
    {
        string prefisso = _prefisso.Text.Trim();
        if (_prenotazioneInCorso || !PrefissoValido(prefisso)) return;

        string utente = PrenotazioneIndirizzo.Utente;
        var trovata = PrenotazioneIndirizzo.Leggi(prefisso);
        string eseguibile = "netsh";
        string argomenti = PrenotazioneIndirizzo.ArgomentiAggiungi(prefisso);

        if (trovata.Esiste)
        {
            if (string.Equals(trovata.Utente, utente, StringComparison.OrdinalIgnoreCase))
            {
                _traffico.Aggiungi(TipoRiga.Ok, $"La prenotazione di {prefisso} per «{utente}» c'è già");
                AvviaServer(salvaPrefisso: true);
                return;
            }

            var risposta = MessageBox.Show(this,
                $"L'indirizzo {prefisso} è già prenotato per «{trovata.Utente ?? "un altro utente"}».\r\n\r\n" +
                $"Lo prenoto per «{utente}» al suo posto? Windows chiederà i permessi di amministratore.",
                "Prenotazione dell'indirizzo", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (risposta != DialogResult.Yes) return;

            eseguibile = "cmd.exe";
            argomenti = PrenotazioneIndirizzo.ArgomentiSostituisci(prefisso);
        }

        _prenotazioneInCorso = true;
        try
        {
            _traffico.Aggiungi(TipoRiga.Info, $"Chiedo a Windows i permessi di amministratore per: {PrenotazioneIndirizzo.ComandoAggiungi(prefisso)}");
            var (esito, codice) = await PrenotazioneIndirizzo.EseguiDaAmministratoreAsync(eseguibile, argomenti, Handle);

            switch (esito)
            {
                case EsitoNetsh.Riuscito:
                    _traffico.Aggiungi(TipoRiga.Ok, $"Prenotazione fatta: {prefisso} per «{utente}». Resta anche dopo il riavvio del PC.");
                    AvviaServer(salvaPrefisso: true);
                    break;

                case EsitoNetsh.Annullato:
                    _traffico.Aggiungi(TipoRiga.Errore, "Richiesta dei permessi di amministratore annullata: la prenotazione non è stata fatta");
                    MostraAvvisoPrenotazione(prefisso, "Hai annullato la richiesta dei permessi di amministratore: la prenotazione non è stata fatta.");
                    break;

                default:
                    var dopo = PrenotazioneIndirizzo.Leggi(prefisso);
                    _traffico.Aggiungi(TipoRiga.Errore, $"netsh non è riuscito (codice {codice}). netsh http show urlacl: {dopo.Testo}");
                    MostraAvvisoPrenotazione(prefisso, $"netsh non è riuscito a fare la prenotazione (codice {codice}).");
                    break;
            }
        }
        finally
        {
            _prenotazioneInCorso = false;
        }
    }

    private async Task TogliPrenotazioneAsync()
    {
        string prefisso = _prefisso.Text.Trim();
        if (_prenotazioneInCorso || !PrefissoValido(prefisso)) return;

        var trovata = PrenotazioneIndirizzo.Leggi(prefisso);
        if (!trovata.Esiste)
        {
            _traffico.Aggiungi(TipoRiga.Info, $"Nessuna prenotazione per {prefisso}: niente da togliere");
            MessageBox.Show(this, $"Per {prefisso} non c'è nessuna prenotazione.", "Prenotazione dell'indirizzo",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var risposta = MessageBox.Show(this,
            $"Tolgo la prenotazione di {prefisso} (per «{trovata.Utente ?? "?"}»)? Windows chiederà i permessi di amministratore.\r\n\r\n" +
            "Il server, se è in ascolto, continua finché non lo fermi; dal prossimo avvio servirà di nuovo la prenotazione.",
            "Prenotazione dell'indirizzo", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (risposta != DialogResult.Yes) return;

        _prenotazioneInCorso = true;
        try
        {
            _traffico.Aggiungi(TipoRiga.Info, $"Chiedo a Windows i permessi di amministratore per: {PrenotazioneIndirizzo.ComandoTogli(prefisso)}");
            var (esito, codice) = await PrenotazioneIndirizzo.EseguiDaAmministratoreAsync("netsh", PrenotazioneIndirizzo.ArgomentiTogli(prefisso), Handle);
            switch (esito)
            {
                case EsitoNetsh.Riuscito:
                    _traffico.Aggiungi(TipoRiga.Ok, $"Prenotazione tolta: {prefisso}");
                    break;
                case EsitoNetsh.Annullato:
                    _traffico.Aggiungi(TipoRiga.Errore, "Richiesta dei permessi di amministratore annullata: la prenotazione resta");
                    break;
                default:
                    _traffico.Aggiungi(TipoRiga.Errore, $"netsh non è riuscito a togliere la prenotazione (codice {codice}). A mano, da amministratore: {PrenotazioneIndirizzo.ComandoTogli(prefisso)}");
                    break;
            }
        }
        finally
        {
            _prenotazioneInCorso = false;
        }
    }

    private void MostraPrenotazione()
    {
        string prefisso = _prefisso.Text.Trim();
        var trovata = PrenotazioneIndirizzo.Leggi(prefisso);
        string testo = trovata.Esiste
            ? $"{prefisso} è prenotato per «{trovata.Utente ?? "?"}»."
            : $"{prefisso} non è prenotato: per ascoltarci serve «Registra l'indirizzo», o PayBoxMock da amministratore.";
        _traffico.Aggiungi(TipoRiga.Info, $"{testo} (netsh http show urlacl: {trovata.Testo})");
        MessageBox.Show(this, testo, "Prenotazione dell'indirizzo", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void MostraComandoUrlacl()
    {
        string prefisso = _prefisso.Text.Trim();
        string comando = PrenotazioneIndirizzo.ComandoAggiungi(prefisso);
        Clipboard.SetText(comando);
        MessageBox.Show(this,
            "Comando copiato negli appunti. Va lanciato una volta sola, in un PowerShell (o prompt) aperto come amministratore:\r\n\r\n" +
            $"{comando}\r\n\r\n" +
            "È quello che fa «Registra l'indirizzo».\r\n\r\n" +
            $"Per vedere le prenotazioni:  netsh http show urlacl\r\n" +
            $"Per toglierla:  {PrenotazioneIndirizzo.ComandoTogli(prefisso)}",
            "Prenotazione dell'indirizzo (urlacl)", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <summary>L'avviso giallo per la prenotazione mancante: il motivo, il pulsante, il comando a mano.</summary>
    private void MostraAvvisoPrenotazione(string prefisso, string motivo)
    {
        string comando = PrenotazioneIndirizzo.ComandoAggiungi(prefisso);
        MostraAvviso(
            $"{motivo}\r\n" +
            "«Registra l'indirizzo» la fa per te: Windows chiede i permessi di amministratore e la prenotazione resta, " +
            "anche dopo il riavvio del PC. Una volta sola.\r\n" +
            $"Oppure a mano, da un PowerShell aperto come amministratore:   {comando}",
            comando, registra: true);
    }
}
