using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using PayBoxMock.Core.Motore;
using static PayBoxMock.UiKit;

namespace PayBoxMock;

/// <summary>Il pannello di sinistra: il cliente davanti alla VNE.</summary>
public sealed partial class MainForm
{
    private const int LarghezzaCliente = 470;

    private readonly Label _titoloPagamento = new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 12F, FontStyle.Bold),
        Margin = new Padding(3, 2, 3, 4)
    };

    private readonly Label _daPagare = Importo();
    private readonly Label _inserito = Importo();
    private readonly Label _mancante = Importo();
    private readonly Label _restoDato = Importo();

    private readonly Label _bannerStato = new()
    {
        AutoSize = false,
        Width = LarghezzaCliente,
        Height = 44,
        TextAlign = ContentAlignment.MiddleCenter,
        Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(3, 4, 3, 2)
    };

    private readonly Label _infoMacchina = Note(string.Empty, LarghezzaCliente);
    private readonly List<Button> _pulsantiContanti = new();
    private readonly NumericUpDown _importoLibero = Num(10m, 0.01m, 9999.99m, 2, 90);
    private readonly ToolTip _suggerimenti = new() { AutoPopDelay = 15000 };
    private Button _btnInserisciImporto = null!;
    private Button _btnImportoGiusto = null!;
    private Button _btnClienteAnnulla = null!;
    private Button _btnParziale = null!;

    private static Label Importo() => new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", 13F, FontStyle.Bold),
        Margin = new Padding(3, 0, 8, 0),
        Text = "—"
    };

    private Control CreaPannelloCliente()
    {
        var col = Column();
        col.Padding = new Padding(6, 2, 6, 6);
        col.Controls.Add(_titoloPagamento);

        // Due coppie per riga: Da pagare / Inserito, Mancante / Resto.
        var tabella = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Margin = new Padding(3, 0, 3, 0) };
        tabella.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        tabella.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        tabella.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        tabella.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AggiungiCoppia(tabella, "Da pagare", _daPagare);
        AggiungiCoppia(tabella, "Inserito", _inserito);
        AggiungiCoppia(tabella, "Mancante", _mancante);
        AggiungiCoppia(tabella, "Resto/reso", _restoDato);
        col.Controls.Add(tabella);
        col.Controls.Add(_bannerStato);

        col.Controls.Add(Title("Banconote"));
        col.Controls.Add(FilaPulsanti(Euro.Banconote, Color.Honeydew, 60));
        col.Controls.Add(Title("Monete"));
        col.Controls.Add(FilaPulsanti(Euro.Monete, Color.LemonChiffon, 52));

        _btnInserisciImporto = Btn("Inserisci", () => _cassa.InserisciImporto(Euro.DaEuro(_importoLibero.Value)), 75);
        _btnImportoGiusto = Btn("Importo giusto", () => _cassa.InserisciMancante(), 115);
        col.Controls.Add(Row(Lbl("Importo libero €"), _importoLibero, _btnInserisciImporto, _btnImportoGiusto));

        _btnClienteAnnulla = Btn("Il cliente annulla", () => _cassa.ClienteAnnulla(), 140);
        _btnParziale = Btn("Chiudi come «partial»", () => _cassa.ChiudiComeParziale(), 160);
        _suggerimenti.SetToolTip(_btnClienteAnnulla,
            "Il cliente annulla dallo schermo della VNE: senza soldi il pagamento diventa deleted,\r\n" +
            "altrimenti la VNE restituisce quello che può (returned).");
        _suggerimenti.SetToolTip(_btnParziale,
            "La VNE chiude il pagamento tenendo i soldi inseriti (partial),\r\n" +
            "come dopo l'«Annulla» di Giano, che accetta il parziale.");
        _suggerimenti.SetToolTip(_btnImportoGiusto, "Il cliente mette esattamente quello che manca.");
        col.Controls.Add(Row(_btnClienteAnnulla, _btnParziale));

        col.Controls.Add(Title("La macchina"));
        col.Controls.Add(_infoMacchina);
        return col;
    }

    private static void AggiungiCoppia(TableLayoutPanel tabella, string etichetta, Label valore)
    {
        var l = Lbl(etichetta);
        l.Padding = new Padding(0, 6, 0, 0);
        tabella.Controls.Add(l);
        tabella.Controls.Add(valore);
    }

    private FlowLayoutPanel FilaPulsanti(int[] tagli, Color colore, int larghezza)
    {
        var fila = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            MaximumSize = new Size(LarghezzaCliente + 10, 0),
            Margin = new Padding(0, 0, 0, 2)
        };

        foreach (int taglio in tagli)
        {
            int valore = taglio;
            var b = new Button
            {
                // "10 cent" non entra in un pulsante stretto: per i centesimi basta "10 c".
                Text = valore >= 100 ? Euro.Taglio(valore) : $"{valore} c",
                Width = larghezza,
                Height = 34,
                BackColor = colore,
                Margin = new Padding(3),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                UseVisualStyleBackColor = false
            };
            b.Click += (_, _) => _cassa.Inserisci(valore);
            _pulsantiContanti.Add(b);
            fila.Controls.Add(b);
        }

        return fila;
    }

    private void AggiornaCliente()
    {
        var p = _cassa.Ultimo;
        bool inRefill = _cassa.InRefill;
        bool attesaContanti = p is { Stato: StatoPagamento.Pending, Fase: FasePagamento.AttesaContanti };

        if (p == null)
        {
            _titoloPagamento.Text = "Nessun pagamento finora";
            _daPagare.Text = _inserito.Text = _mancante.Text = _restoDato.Text = "—";
            Banner("In attesa di una richiesta di pagamento da Giano", Color.Gainsboro);
        }
        else
        {
            string chi = string.IsNullOrEmpty(p.Operatore) ? string.Empty : $" · «{p.Operatore}»";
            _titoloPagamento.Text = (p.Stato == StatoPagamento.Pending ? "Pagamento" : "Ultimo pagamento") + $" n. {p.Id}{chi}";
            _daPagare.Text = Euro.Testo(p.Importo);
            _inserito.Text = Euro.Testo(p.Inserito);
            _mancante.Text = p.Stato == StatoPagamento.Pending && p.Mancante > 0 ? Euro.Testo(p.Mancante) : "—";
            _restoDato.Text = p.Fase switch
            {
                FasePagamento.ErogazioneResto or FasePagamento.Restituzione => $"{Euro.Testo(p.RestoDovuto)}...",
                _ when p.Stato != StatoPagamento.Pending && p.RestoDovuto > 0 && p.Resto == p.RestoDovuto => Euro.Testo(p.Resto),
                _ when p.Stato != StatoPagamento.Pending && p.RestoDovuto > 0 => $"{Euro.Testo(p.Resto)} su {Euro.Testo(p.RestoDovuto)}",
                _ => "—",
            };
            MostraStato(p);
        }

        foreach (var b in _pulsantiContanti) b.Enabled = attesaContanti || inRefill;
        _btnInserisciImporto.Enabled = attesaContanti || inRefill;
        _btnImportoGiusto.Enabled = attesaContanti && !inRefill;
        _btnClienteAnnulla.Enabled = attesaContanti && !inRefill;
        _btnParziale.Enabled = attesaContanti && !inRefill;

        var g = _cassa.Giacenze;
        int? limite = _cassa.LimiteErogazione;
        string operatore = _cassa.Operatore ?? "nessuno";
        string refill = inRefill
            ? $"IN CORSO: banconote e monete caricano la macchina (caricati {Euro.Testo(_cassa.TotaleRefill)})"
            : "spento";
        string erogatore = limite is int l ? $", ma l'erogatore dà al massimo {Euro.Testo(l)}" : string.Empty;
        _infoMacchina.Text =
            $"Operatore collegato (login): {operatore}\r\n" +
            $"Refill: {refill}\r\n" +
            $"Contanti per il resto: {Euro.Testo(g.TotalePerResto)}{erogatore}\r\n" +
            $"Prossimo id: {_cassa.ProssimoId}";
        _infoMacchina.ForeColor = inRefill ? Color.DarkOrange : Color.DimGray;
    }

    private void MostraStato(Pagamento p)
    {
        switch (p.Stato)
        {
            case StatoPagamento.Pending when p.Fase == FasePagamento.ErogazioneResto:
                Banner($"pending: la VNE dà il resto di {Euro.Testo(p.RestoDovuto)}", Color.Gold);
                break;
            case StatoPagamento.Pending when p.Fase == FasePagamento.Restituzione:
                Banner($"pending: la VNE restituisce {Euro.Testo(p.RestoDovuto)}", Color.Orange);
                break;
            case StatoPagamento.Pending:
                Banner($"pending: in attesa dei contanti, mancano {Euro.Testo(p.Mancante)}", Color.Khaki);
                break;
            case StatoPagamento.Completed:
                Banner(p.Resto > 0 ? $"completed: pagato, resto {Euro.Testo(p.Resto)}" : "completed: pagato giusto", Color.LightGreen);
                break;
            case StatoPagamento.NotCompleted:
                Banner($"notCompleted: resto non disponibile, mancano {Euro.Testo(p.RestoDovuto - p.Resto)}", Color.LightCoral);
                break;
            case StatoPagamento.Returned when p.Resto < p.RestoDovuto:
                Banner($"returned: resi solo {Euro.Testo(p.Resto)} su {Euro.Testo(p.RestoDovuto)}", Color.LightCoral);
                break;
            case StatoPagamento.Returned:
                Banner($"returned: annullato, resi {Euro.Testo(p.Resto)}", Color.Wheat);
                break;
            case StatoPagamento.Partial:
                Banner($"partial: annullato, la VNE tiene {Euro.Testo(p.Inserito)}", Color.Gainsboro);
                break;
            case StatoPagamento.Deleted:
                Banner("deleted: annullato senza soldi", Color.Gainsboro);
                break;
        }
    }

    private void Banner(string testo, Color colore)
    {
        _bannerStato.Text = testo;
        _bannerStato.BackColor = colore;
    }
}
