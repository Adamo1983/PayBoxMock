using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using PayBoxMock.Core.Registro;
using static PayBoxMock.UiKit;

namespace PayBoxMock;

/// <summary>Colori e filtri delle righe del traffico, uguali nel pannello in basso e nella finestra.</summary>
internal static class AspettoRighe
{
    /// <summary>Richiesta di Giano in blu, risposta in nero, come TX/RX nel banco di pagAmico.</summary>
    public static Color Colore(TipoRiga tipo) => tipo switch
    {
        TipoRiga.Rx => Color.MediumBlue,
        TipoRiga.Tx => Color.Black,
        TipoRiga.Ok => Color.SeaGreen,
        TipoRiga.Errore => Color.Firebrick,
        _ => Color.DarkSlateGray,
    };

    /// <summary>Le richieste di routine: lo stato del pagamento (ogni mezzo secondo) e la versione.</summary>
    public static bool IsRoutine(RigaTraffico riga) => riga.TipoRichiesta is 2 or 82;

    public static void Aggiungi(RichTextBox box, RigaTraffico riga)
    {
        box.SelectionStart = box.TextLength;
        box.SelectionColor = Color.Gray;
        box.AppendText($"{riga.Ora:HH:mm:ss.fff} ");
        box.SelectionColor = Colore(riga.Tipo);
        box.AppendText($"{riga.Prefisso} {riga.Testo}{Environment.NewLine}");
        box.SelectionColor = box.ForeColor;
    }
}

/// <summary>
/// Finestra dedicata al traffico (come quella del banco di pagAmico): piu' spazio del pannello in basso,
/// filtri per tipo di riga, ricerca, salvataggio su file e cartella dei log.
/// </summary>
internal sealed class FinestraTraffico : Form
{
    private readonly RegistroTraffico _registro;
    private readonly string _cartellaLog;

    private readonly RichTextBox _vista = new()
    {
        Dock = DockStyle.Fill,
        Font = Mono,
        ReadOnly = true,
        WordWrap = false,
        DetectUrls = false,
        BackColor = Color.White,
        ScrollBars = RichTextBoxScrollBars.Both
    };

    private readonly CheckBox _mostraRx = Chk("RX (Giano)", true);
    private readonly CheckBox _mostraTx = Chk("TX (VNE)", true);
    private readonly CheckBox _mostraNote = Chk("note", true);
    private readonly CheckBox _mostraErrori = Chk("errori", true);
    private readonly CheckBox _nascondiRoutine = Chk("nascondi 2 e 82", false);
    private readonly CheckBox _segui = Chk("segui", true);
    private readonly TextBox _cerca = Txt("", 160);
    private readonly Label _contatore = Lbl("");
    private readonly ToolTip _suggerimenti = new() { AutoPopDelay = 30_000, InitialDelay = 400, ShowAlways = true };

    public FinestraTraffico(RegistroTraffico registro, string cartellaLog)
    {
        _registro = registro;
        _cartellaLog = cartellaLog;

        Text = "PayBoxMock - traffico con Giano";
        if (Icona != null) Icon = Icona;
        Width = 1150;
        Height = 700;
        StartPosition = FormStartPosition.Manual;

        var salva = Btn("Salva con nome...", SalvaConNome, 130);
        var copia = Btn("Copia", Copia, 70);
        var pulisci = Btn("Pulisci", () => _registro.Svuota(), 70);
        var cartella = Btn("Cartella log", ApriCartella, 100);

        var barra = Row(
            Lbl("Mostra:"), _mostraRx, _mostraTx, _mostraNote, _mostraErrori, _nascondiRoutine,
            Lbl("  Cerca:"), _cerca,
            _segui,
            salva, copia, pulisci, cartella,
            _contatore);
        barra.Dock = DockStyle.Top;

        foreach (var (controllo, testo) in new (Control, string)[]
        {
            (_mostraRx, "Le richieste di Giano (RX), in blu."),
            (_mostraTx, "Le risposte della VNE simulata (TX), in nero."),
            (_mostraNote, "Le note: il cliente, la macchina, i cambi di stato del pagamento."),
            (_mostraErrori, "Gli errori e i guasti, in rosso."),
            (_nascondiRoutine, "Nasconde le richieste di stato (2), che Giano manda ogni mezzo secondo durante un pagamento, e di versione (82)."),
            (_cerca, "Mostra solo le righe che contengono questo testo."),
            (_segui, "Scorre in fondo a ogni riga nuova."),
            (salva, "Salva su file le righe mostrate, con i filtri di adesso."),
            (copia, "Copia negli appunti le righe mostrate, con data e ora."),
            (pulisci, "Svuota il traffico in memoria, qui e nel pannello in basso. Il file del giorno resta com'è."),
            (cartella, "Apre la cartella dei file del log, uno al giorno."),
        })
            _suggerimenti.SetToolTip(controllo, MainForm.Righe(testo));

        Controls.Add(_vista);
        Controls.Add(barra);

        foreach (var box in new[] { _mostraRx, _mostraTx, _mostraNote, _mostraErrori, _nascondiRoutine })
            box.CheckedChanged += (_, _) => Ricostruisci();
        _cerca.TextChanged += (_, _) => Ricostruisci();

        _registro.RigaAggiunta += OnRiga;
        _registro.Svuotato += OnSvuotato;
        FormClosed += (_, _) =>
        {
            _registro.RigaAggiunta -= OnRiga;
            _registro.Svuotato -= OnSvuotato;
        };

        Ricostruisci();
    }

    private bool Accetta(RigaTraffico riga)
    {
        bool tipoOk = riga.Tipo switch
        {
            TipoRiga.Rx => _mostraRx.Checked,
            TipoRiga.Tx => _mostraTx.Checked,
            TipoRiga.Errore => _mostraErrori.Checked,
            _ => _mostraNote.Checked,
        };
        if (!tipoOk) return false;
        if (_nascondiRoutine.Checked && AspettoRighe.IsRoutine(riga)) return false;

        string cerca = _cerca.Text.Trim();
        return cerca.Length == 0 || riga.Testo.Contains(cerca, StringComparison.OrdinalIgnoreCase);
    }

    private void OnRiga(object? sender, RigaTraffico riga)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (_vista.InvokeRequired)
        {
            _vista.BeginInvoke(() => OnRiga(sender, riga));
            return;
        }

        if (Accetta(riga))
        {
            AspettoRighe.Aggiungi(_vista, riga);
            if (_segui.Checked)
            {
                _vista.SelectionStart = _vista.TextLength;
                _vista.ScrollToCaret();
            }
        }
        AggiornaContatore();
    }

    private void OnSvuotato(object? sender, EventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (_vista.InvokeRequired)
        {
            _vista.BeginInvoke(() => OnSvuotato(sender, e));
            return;
        }
        Ricostruisci();
    }

    private void Ricostruisci()
    {
        _vista.SuspendLayout();
        _vista.Clear();
        foreach (var riga in _registro.Fotografia().Where(Accetta))
            AspettoRighe.Aggiungi(_vista, riga);
        _vista.ResumeLayout();
        _vista.SelectionStart = _vista.TextLength;
        _vista.ScrollToCaret();
        AggiornaContatore();
    }

    private void AggiornaContatore() => _contatore.Text = $"  {_registro.Conteggio} righe in memoria";

    private void SalvaConNome()
    {
        using var dlg = new SaveFileDialog
        {
            Filter = "File di log|*.log|File di testo|*.txt|Tutti i file|*.*",
            FileName = $"payboxmock-traffico-{DateTime.Now:yyyyMMdd-HHmmss}.log"
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
            File.WriteAllText(dlg.FileName, _registro.TestoSemplice(Accetta));
    }

    private void Copia()
    {
        string testo = _registro.TestoSemplice(Accetta);
        if (testo.Length > 0) Clipboard.SetText(testo);
    }

    private void ApriCartella()
    {
        try
        {
            Directory.CreateDirectory(_cartellaLog);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_cartellaLog}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Cartella log", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
