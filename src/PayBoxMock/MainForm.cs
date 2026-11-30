using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using PayBoxMock.Core.Motore;
using PayBoxMock.Core.Protocollo;
using PayBoxMock.Core.Registro;
using PayBoxMock.Core.Server;
using static PayBoxMock.UiKit;

namespace PayBoxMock;

/// <summary>
/// La finestra del simulatore. A sinistra il cliente davanti alla VNE (banconote, monete, annullo);
/// a destra giacenze, erogatore, guasti, storico e aiuto; in basso il traffico con Giano.
/// Il motore e' <see cref="CassaVne"/>, il server <see cref="ServerVne"/>: qui ci sono solo i comandi
/// dell'operatore e la vista.
/// </summary>
public sealed partial class MainForm : Form
{
    private readonly Impostazioni _impostazioni;
    private readonly CassaVne _cassa;
    private readonly ServerVne _server;
    private readonly RegistroTraffico _traffico = new();
    private readonly RegistroSuFile _file = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 200 };
    private readonly string? _prefissoDaRiga;
    private readonly bool _avviaAllApertura;
    private FinestraTraffico? _finestraTraffico;
    private InfoScambio? _ultimoScambio;
    private int _aggiornamentoInCoda;

    // ----------------------------------------------------------------- barra del server
    private readonly Label _statoServer = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 10F, FontStyle.Bold),
        Padding = new Padding(0, 4, 0, 0)
    };

    private readonly Label _ultimaRichiesta = Lbl("Nessuna richiesta da Giano finora");
    private readonly TextBox _prefisso = Txt("", 380);
    private Button _btnAvvia = null!;
    private Button _btnFerma = null!;

    // ----------------------------------------------------------------- avviso (avvio non riuscito)
    private readonly Panel _avviso = new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Color.LemonChiffon,
        Padding = new Padding(10, 6, 10, 6),
        Visible = false
    };

    private readonly Label _avvisoTesto = new()
    {
        AutoSize = true,
        MaximumSize = new Size(1150, 0),
        Font = new Font("Segoe UI", 9.5F)
    };

    private string? _avvisoComando;
    private Button _btnCopiaComando = null!;

    // ----------------------------------------------------------------- traffico
    private readonly RichTextBox _log = new()
    {
        Dock = DockStyle.Fill,
        Font = Mono,
        ReadOnly = true,
        BackColor = Color.White,
        DetectUrls = false,
        WordWrap = true
    };

    private readonly CheckBox _registraSuFile = Chk("registra su file", true);
    private readonly CheckBox _dettagliHttp = Chk("dettagli HTTP", false);
    private readonly CheckBox _nascondiRoutine = Chk("nascondi stato (2) e versione (82)", false);

    public MainForm(string? prefissoDaRiga, bool? avviaDaRiga)
    {
        _impostazioni = Impostazioni.Carica();
        _prefissoDaRiga = string.IsNullOrWhiteSpace(prefissoDaRiga) ? null : prefissoDaRiga.Trim();
        _avviaAllApertura = avviaDaRiga ?? _impostazioni.AvvioAutomatico;

        _cassa = new CassaVne(_impostazioni.Giacenze, _impostazioni.ProssimoId)
        {
            Versione = _impostazioni.Versione,
            TempoErogazioneMs = _impostazioni.TempoErogazioneMs,
            LimiteErogazione = _impostazioni.LimitaErogazione ? _impostazioni.LimiteErogazione : null,
        };
        _server = new ServerVne(_cassa, _traffico) { DettagliHttp = _impostazioni.DettagliHttp };

        Text = "PayBoxMock - simulatore della cassa automatica VNE «Pay Box»";
        if (Icona != null) Icon = Icona;
        Width = 1300;
        Height = 940;
        MinimumSize = new Size(1050, 720);
        StartPosition = FormStartPosition.CenterScreen;

        _prefisso.Text = _prefissoDaRiga ?? _impostazioni.Prefisso;
        _registraSuFile.Checked = _impostazioni.RegistraSuFile;
        _dettagliHttp.Checked = _impostazioni.DettagliHttp;
        _nascondiRoutine.Checked = _impostazioni.NascondiRoutine;

        // Parte alta: il cliente a sinistra, le schede a destra.
        var sopra = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        sopra.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 505));
        sopra.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sopra.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        sopra.Controls.Add(CreaPannelloCliente(), 0, 0);

        var schede = new TabControl { Dock = DockStyle.Fill };
        schede.TabPages.Add(CreaSchedaGiacenze());
        schede.TabPages.Add(CreaSchedaErogatore());
        schede.TabPages.Add(CreaSchedaGuasti());
        schede.TabPages.Add(CreaSchedaStorico());
        schede.TabPages.Add(CreaSchedaAiuto());
        sopra.Controls.Add(schede, 1, 0);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        split.Panel1.Controls.Add(sopra);
        split.Panel2.Controls.Add(_log);
        split.Panel2.Controls.Add(CreaIntestazioneLog());

        Controls.Add(split);
        Controls.Add(CreaAvviso());
        Controls.Add(CreaBarraServer());

        // Il log su file segue il registro dall'inizio: anche le righe dell'avvio.
        _file.Attivo = _registraSuFile.Checked;
        _file.Aggancia(_traffico);

        _traffico.RigaAggiunta += (_, riga) => MostraRiga(riga);
        _traffico.Svuotato += (_, _) => SuUi(RicostruisciLog);
        _cassa.Nota += (_, testo) => _traffico.Aggiungi(TipoRiga.Info, testo);
        _cassa.Cambiato += (_, _) => RichiediAggiornamento();
        _server.StatoCambiato += (_, _) => SuUi(AggiornaServer);
        _server.ScambioConcluso += (_, s) => Volatile.Write(ref _ultimoScambio, s);

        _timer.Tick += (_, _) =>
        {
            _cassa.Avanza();
            AggiornaUltimaRichiesta();
        };

        Load += (_, _) =>
        {
            int voluto = split.Height - 200;
            if (voluto > split.Panel1MinSize) split.SplitterDistance = voluto;

            AggiornaTutto();
            _timer.Start();

            _traffico.Aggiungi(TipoRiga.Info, $"PayBoxMock {typeof(MainForm).Assembly.GetName().Version?.ToString(3)} avviato. " +
                                              $"Impostazioni: {Impostazioni.Percorso}. Log: {_file.FileCorrente}");
            if (_avviaAllApertura)
                AvviaServer(salvaPrefisso: false);
            else
                AggiornaServer();
        };

        FormClosing += (_, _) => Chiusura();
    }

    // ================================================================= barra del server

    private Control CreaBarraServer()
    {
        _btnAvvia = Btn("Avvia", () => AvviaServer(salvaPrefisso: true), 80);
        _btnFerma = Btn("Ferma", FermaServer, 80);

        var amministratore = Btn("Riavvia come amministratore", RiavviaComeAmministratore, 190);
        amministratore.Visible = !IsAmministratore();

        var colonna = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            Padding = new Padding(6, 4, 6, 2)
        };
        colonna.Controls.Add(Row(_statoServer, _ultimaRichiesta));
        colonna.Controls.Add(Row(
            Lbl("Prefisso"), _prefisso, _btnAvvia, _btnFerma,
            Btn("Prefisso per Giano", () => _prefisso.Text = ServerVne.PrefissoPredefinito, 135),
            Btn("Prefisso di prova", () => _prefisso.Text = ServerVne.PrefissoSenzaPrenotazione, 125),
            Btn("Comando urlacl", MostraComandoUrlacl, 120),
            amministratore));
        return colonna;
    }

    private Control CreaAvviso()
    {
        _btnCopiaComando = Btn("Copia il comando", () =>
        {
            if (_avvisoComando != null) Clipboard.SetText(_avvisoComando);
        }, 140);

        var amministratore = Btn("Riavvia come amministratore", RiavviaComeAmministratore, 190);
        amministratore.Visible = !IsAmministratore();

        var colonna = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill };
        colonna.Controls.Add(_avvisoTesto);
        colonna.Controls.Add(Row(_btnCopiaComando, amministratore,
            Btn("Prefisso di prova", () =>
            {
                _prefisso.Text = ServerVne.PrefissoSenzaPrenotazione;
                AvviaServer(salvaPrefisso: false);
            }, 125),
            Btn("Chiudi l'avviso", () => _avviso.Visible = false, 110)));
        _avviso.Controls.Add(colonna);
        return _avviso;
    }

    private void MostraAvviso(string testo, string? comando)
    {
        _avvisoTesto.Text = testo;
        _avvisoComando = comando;
        _btnCopiaComando.Visible = comando != null;
        _avviso.Visible = true;
    }

    private void AvviaServer(bool salvaPrefisso)
    {
        string prefisso = _prefisso.Text.Trim();
        try
        {
            _server.Avvia(prefisso);
            _avviso.Visible = false;
            if (salvaPrefisso) _impostazioni.Prefisso = prefisso;

            if (prefisso.Contains("Temporary_Listen_Addresses", StringComparison.OrdinalIgnoreCase))
                _traffico.Aggiungi(TipoRiga.Info, "Prefisso di prova: risponde a un client di prova, non a Giano, che chiama sempre /selfcashapi/");
        }
        catch (ErroreAvvioServer ex)
        {
            _traffico.Aggiungi(TipoRiga.Errore, ex.Message.Replace("\r\n", " ").Replace("    ", " "));
            MostraAvviso(ex.Message, ex.ComandoUrlacl);
        }

        AggiornaServer();
    }

    private void FermaServer()
    {
        _server.Ferma();
        AggiornaServer();
    }

    private void AggiornaServer()
    {
        var guasto = _server.Guasto;
        string testoGuasto = guasto.Attivo ? $"   ·   GUASTO: {guasto.Descrizione()}" : string.Empty;

        if (_server.InAscolto)
        {
            _statoServer.Text = $"●  In ascolto su {_server.Prefisso}{testoGuasto}";
            _statoServer.ForeColor = guasto.Attivo ? Color.DarkOrange : Color.SeaGreen;
        }
        else
        {
            _statoServer.Text = $"●  Server fermo{testoGuasto}";
            _statoServer.ForeColor = Color.Firebrick;
        }

        _btnAvvia.Enabled = !_server.InAscolto;
        _btnFerma.Enabled = _server.InAscolto;
        AggiornaGuasto();
    }

    private void AggiornaUltimaRichiesta()
    {
        var s = Volatile.Read(ref _ultimoScambio);
        if (s == null) return;

        double secondi = (DateTime.Now - s.Ora).TotalSeconds;
        string fa = secondi < 60 ? $"{secondi:0.0} s fa" : $"{(int)(secondi / 60)} min fa";
        string tipo = s.TipoRichiesta is int t ? $"tipo {t} ({CodiciVne.NomeRichiesta(t)})" : s.Metodo;
        string esito = s.StatoHttp == 0 ? "senza risposta" : $"HTTP {s.StatoHttp} in {s.Millisecondi} ms";
        _ultimaRichiesta.Text = $"   Ultima richiesta: {s.Ora:HH:mm:ss} da {s.Client}, {tipo}, {esito}  ·  {fa}";
    }

    private void MostraComandoUrlacl()
    {
        string prefisso = _prefisso.Text.Trim();
        string comando = ServerVne.ComandoUrlacl(prefisso);
        Clipboard.SetText(comando);
        MessageBox.Show(this,
            "Comando copiato negli appunti. Va lanciato una volta sola, in un prompt aperto come amministratore:\r\n\r\n" +
            $"{comando}\r\n\r\n" +
            $"Per vedere le prenotazioni:  netsh http show urlacl\r\n" +
            $"Per toglierla:  netsh http delete urlacl url={prefisso}",
            "Prenotazione dell'indirizzo (urlacl)", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static bool IsAmministratore()
    {
        using var identita = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identita).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private void RiavviaComeAmministratore()
    {
        string? eseguibile = Environment.ProcessPath;
        if (eseguibile == null) return;

        try
        {
            // Prima si chiude il server, cosi' la nuova istanza trova il prefisso libero.
            _server.Ferma();
            Process.Start(new ProcessStartInfo(eseguibile, $"--prefisso \"{_prefisso.Text.Trim()}\"")
            {
                UseShellExecute = true,
                Verb = "runas"
            });
            Close();
        }
        catch (Win32Exception ex)
        {
            _traffico.Aggiungi(TipoRiga.Errore, $"Riavvio come amministratore non riuscito: {ex.Message}");
            AvviaServer(salvaPrefisso: false);
        }
    }

    // ================================================================= traffico

    private Control CreaIntestazioneLog()
    {
        _registraSuFile.CheckedChanged += (_, _) => _file.Attivo = _registraSuFile.Checked;
        _dettagliHttp.CheckedChanged += (_, _) => _server.DettagliHttp = _dettagliHttp.Checked;
        _nascondiRoutine.CheckedChanged += (_, _) => RicostruisciLog();

        var riga = Row(
            Lbl("Traffico con Giano"),
            Btn("Finestra log", ApriFinestraTraffico, 100),
            Btn("Pulisci", () => _traffico.Svuota(), 70),
            Btn("Copia tutto", () =>
            {
                string testo = _traffico.TestoSemplice();
                if (testo.Length > 0) Clipboard.SetText(testo);
            }, 90),
            Btn("Cartella log", ApriCartellaLog, 95),
            _registraSuFile, _dettagliHttp, _nascondiRoutine);
        riga.Dock = DockStyle.Top;
        return riga;
    }

    private void MostraRiga(RigaTraffico riga)
    {
        if (_log.IsDisposed || !_log.IsHandleCreated) return;
        if (_log.InvokeRequired)
        {
            try { _log.BeginInvoke(() => MostraRiga(riga)); }
            catch (InvalidOperationException) { /* finestra in chiusura */ }
            return;
        }

        if (_nascondiRoutine.Checked && AspettoRighe.IsRoutine(riga)) return;

        // Giano chiede lo stato ogni mezzo secondo: oltre una certa misura si riparte dalle ultime righe.
        if (_log.TextLength > 1_500_000)
        {
            RicostruisciLog();
            return;
        }

        AspettoRighe.Aggiungi(_log, riga);
        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    private void RicostruisciLog()
    {
        _log.Clear();
        foreach (var r in _traffico.Fotografia().TakeLast(1500).Where(r => !(_nascondiRoutine.Checked && AspettoRighe.IsRoutine(r))))
            AspettoRighe.Aggiungi(_log, r);
        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    private void ApriFinestraTraffico()
    {
        if (_finestraTraffico is { IsDisposed: false })
        {
            _finestraTraffico.Activate();
            return;
        }

        _finestraTraffico = new FinestraTraffico(_traffico, _file.Cartella) { Left = Left + 40, Top = Top + 40 };
        _finestraTraffico.FormClosed += (_, _) => _finestraTraffico = null;
        _finestraTraffico.Show(this);
    }

    private void ApriCartellaLog()
    {
        try
        {
            Directory.CreateDirectory(_file.Cartella);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_file.Cartella}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _traffico.Aggiungi(TipoRiga.Errore, ex.Message);
        }
    }

    // ================================================================= aggiornamento della vista

    /// <summary>Il motore cambia da thread diversi: si accodano le richieste in un solo giro sulla UI.</summary>
    private void RichiediAggiornamento()
    {
        if (Interlocked.Exchange(ref _aggiornamentoInCoda, 1) == 1) return;
        SuUi(() =>
        {
            Interlocked.Exchange(ref _aggiornamentoInCoda, 0);
            AggiornaTutto();
        });
    }

    private void AggiornaTutto()
    {
        AggiornaCliente();
        AggiornaGiacenze();
        AggiornaErogatore();
        AggiornaStorico();
    }

    private void SuUi(Action azione)
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
        {
            Interlocked.Exchange(ref _aggiornamentoInCoda, 0);
            return;
        }

        if (InvokeRequired)
        {
            try { BeginInvoke(azione); }
            catch (InvalidOperationException) { /* finestra in chiusura */ }
        }
        else
        {
            azione();
        }
    }

    // ================================================================= chiusura

    private void Chiusura()
    {
        _timer.Stop();

        _impostazioni.Versione = _cassa.Versione;
        _impostazioni.TempoErogazioneMs = _cassa.TempoErogazioneMs;
        _impostazioni.LimitaErogazione = _cassa.LimiteErogazione != null;
        _impostazioni.LimiteErogazione = _cassa.LimiteErogazione ?? _impostazioni.LimiteErogazione;
        _impostazioni.ProssimoId = _cassa.ProssimoId;
        _impostazioni.Giacenze = _cassa.Giacenze;
        _impostazioni.RegistraSuFile = _registraSuFile.Checked;
        _impostazioni.DettagliHttp = _dettagliHttp.Checked;
        _impostazioni.NascondiRoutine = _nascondiRoutine.Checked;
        _impostazioni.Salva();

        _server.Dispose();
        _file.Dispose();
    }
}
