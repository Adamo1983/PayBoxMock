using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using PayBoxMock.Core.Motore;
using PayBoxMock.Core.Protocollo;
using static PayBoxMock.UiKit;

namespace PayBoxMock;

/// <summary>La scheda delle giacenze: hopper, cassetti del riciclatore, stacker.</summary>
public sealed partial class MainForm
{
    private readonly DataGridView _gridMonete = Griglia(590, 8);
    private readonly DataGridView _gridCassetti = Griglia(500, 4);
    private readonly DataGridView _gridStacker = Griglia(250, 7);
    private readonly Label _totaliGiacenze = Note(string.Empty, 700);
    private bool _caricandoGriglie;

    private static readonly string[] AllarmiMoneta = { "ok", "basso", "vuoto", "non riciclata" };
    private static readonly string[] AllarmiCassetto = { "ok", "basso", "vuoto" };

    private static DataGridView Griglia(int larghezza, int righe) => new()
    {
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        AllowUserToOrderColumns = false,
        RowHeadersVisible = false,
        MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        ColumnHeadersHeight = 26,
        BackgroundColor = SystemColors.Window,
        BorderStyle = BorderStyle.FixedSingle,
        ScrollBars = ScrollBars.None,
        Width = larghezza,
        Height = 26 + righe * 23 + 3,
        Margin = new Padding(3, 2, 3, 6),
    };

    private static DataGridViewTextBoxColumn Testo(string nome, string titolo, bool solaLettura = false, int peso = 100) => new()
    {
        Name = nome,
        HeaderText = titolo,
        ReadOnly = solaLettura,
        FillWeight = peso,
        SortMode = DataGridViewColumnSortMode.NotSortable,
        DefaultCellStyle = solaLettura ? new DataGridViewCellStyle { BackColor = Color.WhiteSmoke } : new DataGridViewCellStyle(),
    };

    private static DataGridViewCheckBoxColumn Spunta(string nome, string titolo) => new()
    {
        Name = nome,
        HeaderText = titolo,
        FillWeight = 80,
        SortMode = DataGridViewColumnSortMode.NotSortable,
    };

    private TabPage CreaSchedaGiacenze()
    {
        var pagina = new TabPage("Giacenze");
        var col = Column();

        // ---- monete
        _gridMonete.Columns.AddRange(
            Testo("Moneta", "Moneta", solaLettura: true, peso: 80),
            Testo("Quantita", "Nell'hopper"),
            Testo("Minimo", "Min", peso: 60),
            Testo("Massimo", "Max", peso: 60),
            Spunta("Accettata", "Accettata"),
            Spunta("Riciclata", "Riciclata"),
            Testo("Allarme", "Allarme", solaLettura: true, peso: 90),
            Testo("Stacker", "Nello stacker", peso: 90));
        foreach (int v in Euro.Monete) _gridMonete.Rows.Add(Euro.Taglio(v));
        PreparaGriglia(_gridMonete, SalvaMoneta);

        // ---- cassetti
        var taglio = new DataGridViewComboBoxColumn
        {
            Name = "Taglio",
            HeaderText = "Taglio",
            FlatStyle = FlatStyle.Flat,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        };
        taglio.Items.AddRange(Euro.Banconote.Select(x => (object)Euro.Taglio(x)).ToArray());
        _gridCassetti.Columns.AddRange(
            Testo("Cassetto", "Cassetto", solaLettura: true, peso: 70),
            taglio,
            Testo("Quantita", "Quantità"),
            Testo("Minimo", "Min", peso: 60),
            Testo("Massimo", "Max", peso: 60),
            Testo("Allarme", "Allarme", solaLettura: true, peso: 80));
        for (int i = 1; i <= Giacenze.NumeroCassetti; i++) _gridCassetti.Rows.Add(i.ToString(CultureInfo.InvariantCulture));
        PreparaGriglia(_gridCassetti, SalvaCassetto);

        // ---- stacker delle banconote
        _gridStacker.Columns.AddRange(
            Testo("Taglio", "Banconota", solaLettura: true),
            Testo("Quantita", "Nello stacker"));
        foreach (int v in Euro.Banconote) _gridStacker.Rows.Add(Euro.Taglio(v));
        PreparaGriglia(_gridStacker, SalvaStacker);

        col.Controls.Add(Title("Monete: hopper (danno il resto se riciclate) e stacker (no)"));
        col.Controls.Add(_gridMonete);
        col.Controls.Add(Title("Banconote: cassetti del riciclatore (danno il resto)"));
        col.Controls.Add(_gridCassetti);
        col.Controls.Add(Title("Banconote nello stacker (non danno resto)"));
        col.Controls.Add(_gridStacker);
        col.Controls.Add(_totaliGiacenze);

        col.Controls.Add(Row(
            Suggerisci(Btn("Piena", () => _cassa.ModificaGiacenze(g =>
            {
                var piena = Giacenze.Piena();
                g.Monete = piena.Monete;
                g.Cassetti = piena.Cassetti;
            }, "Giacenze: hopper e cassetti riempiti (Piena)"), 90), Suggerimenti.Piena),
            Suggerisci(Btn("Vuota (niente resto)", () => _cassa.ModificaGiacenze(g => g.Svuota(), "Giacenze: hopper e cassetti vuoti, niente resto"), 150),
                Suggerimenti.Vuota),
            Suggerisci(Btn("Poche monete (3,89 €)", () => _cassa.ModificaGiacenze(g => g.PocheMonete(), "Giacenze: una moneta per taglio, cassetti vuoti (3,89 € di resto)"), 155),
                Suggerimenti.PocheMonete),
            Suggerisci(Btn("Svuota gli stacker", () => _cassa.ModificaGiacenze(g => g.SvuotaStacker(), "Giacenze: stacker svuotati (incasso ritirato)"), 140),
                Suggerimenti.SvuotaStacker)));

        col.Controls.Add(Note(
            "Il resto e le restituzioni escono solo dall'hopper (monete con «Riciclata») e dai cassetti del riciclatore. " +
            "Una moneta va nell'hopper se è riciclata e c'è posto (sotto il Max), altrimenti nello stacker; una moneta non " +
            "«Accettata» viene resa subito. Una banconota va nel primo cassetto del suo taglio con posto, altrimenti nello " +
            "stacker. Per esempio, con le giacenze «Vuota» una banconota da 100 € finisce nello stacker e non si può rendere: " +
            "è il caso di «Restituisci» con monete insufficienti. Le quantità si cambiano anche a mano (doppio clic sulla cella). " +
            "Giano le legge con la richiesta 20 (finestra «Test VNE Automatic Cash»).", 700));

        pagina.Controls.Add(col);
        return pagina;
    }

    /// <summary>Altezza giusta per tutte le righe, senza barra di scorrimento (l'altezza delle righe
    /// dipende dal carattere, quindi si rifa' anche quando la griglia viene creata).</summary>
    private static void AdattaAltezza(DataGridView grid)
    {
        int righe = grid.Rows.Cast<DataGridViewRow>().Sum(r => r.Height);
        grid.Height = grid.ColumnHeadersHeight + righe + 3;
    }

    private void PreparaGriglia(DataGridView grid, Action<int> salva)
    {
        AdattaAltezza(grid);
        grid.HandleCreated += (_, _) => AdattaAltezza(grid);
        grid.FontChanged += (_, _) => AdattaAltezza(grid);
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell)
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.CellValueChanged += (_, e) =>
        {
            if (!_caricandoGriglie && e.RowIndex >= 0) salva(e.RowIndex);
        };
        grid.DataError += (_, e) => e.ThrowException = false;
    }

    private static int? Intero(DataGridView grid, int riga, string colonna)
    {
        string? testo = Convert.ToString(grid.Rows[riga].Cells[colonna].Value, CultureInfo.CurrentCulture)?.Trim();
        return int.TryParse(testo, NumberStyles.Integer, CultureInfo.CurrentCulture, out int v) && v >= 0 ? v : null;
    }

    private static bool Spuntata(DataGridView grid, int riga, string colonna) =>
        grid.Rows[riga].Cells[colonna].Value is true;

    private void SalvaMoneta(int riga)
    {
        int? quantita = Intero(_gridMonete, riga, "Quantita");
        int? minimo = Intero(_gridMonete, riga, "Minimo");
        int? massimo = Intero(_gridMonete, riga, "Massimo");
        int? stacker = Intero(_gridMonete, riga, "Stacker");
        if (quantita is null || minimo is null || massimo is null || stacker is null)
        {
            AggiornaGiacenze(forza: true);
            return;
        }

        bool accettata = Spuntata(_gridMonete, riga, "Accettata");
        bool riciclata = Spuntata(_gridMonete, riga, "Riciclata");
        int valore = Euro.Monete[riga];
        _cassa.ModificaGiacenze(g =>
        {
            var m = g.Monete[riga];
            m.Quantita = quantita.Value;
            m.Minimo = minimo.Value;
            m.Massimo = Math.Max(1, massimo.Value);
            m.Accettata = accettata;
            m.Riciclata = riciclata;
            g.StackerMonete[valore] = stacker.Value;
        }, $"Giacenze: moneta da {Euro.Taglio(valore)}: {quantita} nell'hopper (min {minimo}, max {massimo}), " +
           $"{(accettata ? "accettata" : "NON accettata")}, {(riciclata ? "riciclata" : "NON riciclata")}, {stacker} nello stacker");
    }

    private void SalvaCassetto(int riga)
    {
        int? quantita = Intero(_gridCassetti, riga, "Quantita");
        int? minimo = Intero(_gridCassetti, riga, "Minimo");
        int? massimo = Intero(_gridCassetti, riga, "Massimo");
        string? taglio = Convert.ToString(_gridCassetti.Rows[riga].Cells["Taglio"].Value, CultureInfo.CurrentCulture);
        int valore = Euro.Banconote.FirstOrDefault(x => Euro.Taglio(x) == taglio);
        if (quantita is null || minimo is null || massimo is null || valore == 0)
        {
            AggiornaGiacenze(forza: true);
            return;
        }

        _cassa.ModificaGiacenze(g =>
        {
            var c = g.Cassetti[riga];
            c.Valore = valore;
            c.Quantita = quantita.Value;
            c.Minimo = minimo.Value;
            c.Massimo = Math.Max(1, massimo.Value);
        }, $"Giacenze: cassetto {riga + 1} da {Euro.Taglio(valore)}: {quantita} banconote (min {minimo}, max {massimo})");
    }

    private void SalvaStacker(int riga)
    {
        int? quantita = Intero(_gridStacker, riga, "Quantita");
        if (quantita is null)
        {
            AggiornaGiacenze(forza: true);
            return;
        }

        int valore = Euro.Banconote[riga];
        _cassa.ModificaGiacenze(g => g.StackerBanconote[valore] = quantita.Value,
            $"Giacenze: {quantita} banconote da {Euro.Taglio(valore)} nello stacker");
    }

    private void AggiornaGiacenze(bool forza = false)
    {
        // Non si scrive sopra una cella che l'operatore sta modificando.
        if (!forza && (_gridMonete.IsCurrentCellInEditMode || _gridCassetti.IsCurrentCellInEditMode || _gridStacker.IsCurrentCellInEditMode))
            return;

        var g = _cassa.Giacenze;
        _caricandoGriglie = true;
        try
        {
            if (forza)
            {
                _gridMonete.CancelEdit();
                _gridCassetti.CancelEdit();
                _gridStacker.CancelEdit();
            }

            for (int i = 0; i < g.Monete.Count && i < _gridMonete.Rows.Count; i++)
            {
                var m = g.Monete[i];
                var r = _gridMonete.Rows[i];
                Imposta(r.Cells["Quantita"], m.Quantita);
                Imposta(r.Cells["Minimo"], m.Minimo);
                Imposta(r.Cells["Massimo"], m.Massimo);
                Imposta(r.Cells["Accettata"], m.Accettata);
                Imposta(r.Cells["Riciclata"], m.Riciclata);
                Imposta(r.Cells["Allarme"], AllarmiMoneta[GestoreRichieste.AllarmeMoneta(m)]);
                Imposta(r.Cells["Stacker"], g.StackerMonete.GetValueOrDefault(m.Valore));
            }

            for (int i = 0; i < g.Cassetti.Count && i < _gridCassetti.Rows.Count; i++)
            {
                var c = g.Cassetti[i];
                var r = _gridCassetti.Rows[i];
                Imposta(r.Cells["Taglio"], Euro.Taglio(c.Valore));
                Imposta(r.Cells["Quantita"], c.Quantita);
                Imposta(r.Cells["Minimo"], c.Minimo);
                Imposta(r.Cells["Massimo"], c.Massimo);
                Imposta(r.Cells["Allarme"], AllarmiCassetto[GestoreRichieste.AllarmeCassetto(c)]);
            }

            for (int i = 0; i < Euro.Banconote.Length && i < _gridStacker.Rows.Count; i++)
                Imposta(_gridStacker.Rows[i].Cells["Quantita"], g.StackerBanconote.GetValueOrDefault(Euro.Banconote[i]));
        }
        finally
        {
            _caricandoGriglie = false;
        }

        int moneteResto = g.Monete.Where(x => x.Riciclata).Sum(x => x.Valore * x.Quantita);
        int cassetti = g.Cassetti.Sum(x => x.Valore * x.Quantita);
        _totaliGiacenze.Text =
            $"Per il resto: {Euro.Testo(g.TotalePerResto)} (monete riciclate {Euro.Testo(moneteResto)}, cassetti {Euro.Testo(cassetti)}).   " +
            $"Negli stacker: banconote {Euro.Testo(g.TotaleStackerBanconote)}, monete {Euro.Testo(g.TotaleStackerMonete)}.";
        _totaliGiacenze.ForeColor = Color.Black;
    }

    /// <summary>Scrive una cella solo se cambia: evita di far lampeggiare la griglia a ogni moneta.</summary>
    private static void Imposta(DataGridViewCell cella, object valore)
    {
        if (!Equals(cella.Value, valore)) cella.Value = valore;
    }
}
