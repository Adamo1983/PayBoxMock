using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PayBoxMock;

/// <summary>Helper per costruire la UI a codice, senza file designer (come nel banco di pagAmico).</summary>
internal static class UiKit
{
    public static readonly Font Mono = new("Consolas", 9F);

    private static readonly Lazy<Icon?> _icona = new(() =>
    {
        using var flusso = typeof(UiKit).Assembly.GetManifestResourceStream("PayBoxMock.ico");
        return flusso == null ? null : new Icon(flusso);
    });

    /// <summary>L'icona dell'applicazione, per le finestre (null se la risorsa manca).</summary>
    public static Icon? Icona => _icona.Value;

    public static FlowLayoutPanel Row(params Control[] controls)
    {
        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0, 2, 0, 2)
        };
        foreach (var c in controls)
        {
            c.Margin = new Padding(3, 4, 6, 4);
            panel.Controls.Add(c);
        }
        return panel;
    }

    public static FlowLayoutPanel Column() => new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        AutoScroll = true,
        WrapContents = false,
        Padding = new Padding(8)
    };

    public static Label Lbl(string text) => new()
    {
        Text = text,
        AutoSize = true,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(0, 4, 0, 0)
    };

    /// <summary>Testo lungo che va a capo entro la larghezza data.</summary>
    public static Label Note(string text, int width = 560) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(width, 0),
        ForeColor = Color.DimGray,
        Padding = new Padding(0, 2, 0, 2)
    };

    public static Label Title(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(SystemFonts.DefaultFont.FontFamily, 10F, FontStyle.Bold),
        Margin = new Padding(3, 12, 3, 2)
    };

    public static TextBox Txt(string value = "", int width = 120) => new() { Text = value, Width = width };

    public static NumericUpDown Num(decimal value, decimal min, decimal max, int decimals = 0, int width = 90)
    {
        var n = new NumericUpDown
        {
            Minimum = min,
            Maximum = max,
            DecimalPlaces = decimals,
            Width = width,
            Increment = decimals > 0 ? 0.10m : 1m,
            ThousandsSeparator = decimals > 0
        };
        n.Value = Math.Clamp(value, min, max);
        return n;
    }

    public static CheckBox Chk(string text, bool isChecked = false) => new()
    {
        Text = text,
        AutoSize = true,
        Checked = isChecked,
        Padding = new Padding(0, 3, 0, 0)
    };

    public static Button Btn(string text, Func<Task> action, int width = 155)
    {
        var b = new Button { Text = text, Width = width, Height = 27 };
        b.Click += async (_, _) =>
        {
            b.Enabled = false;
            try { await action(); }
            finally { b.Enabled = true; }
        };
        return b;
    }

    public static Button Btn(string text, Action action, int width = 155)
    {
        var b = new Button { Text = text, Width = width, Height = 27 };
        b.Click += (_, _) => action();
        return b;
    }
}
