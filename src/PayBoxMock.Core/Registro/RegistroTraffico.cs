using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PayBoxMock.Core.Registro;

/// <summary>Tipo di riga, dal punto di vista della VNE simulata.</summary>
public enum TipoRiga
{
    /// <summary>RX: richiesta ricevuta da Giano.</summary>
    Rx,

    /// <summary>TX: risposta mandata a Giano.</summary>
    Tx,

    /// <summary>Nota: il cliente, la macchina, la finestra.</summary>
    Info,

    Ok,
    Errore,
}

/// <summary>Una riga del traffico. TipoRichiesta e' il "tipo" JSON, quando la riga ne riguarda uno.</summary>
public sealed record RigaTraffico(DateTime Ora, TipoRiga Tipo, string Testo, int? TipoRichiesta)
{
    public string Prefisso => Tipo switch
    {
        TipoRiga.Rx => "RX <",
        TipoRiga.Tx => "TX >",
        TipoRiga.Ok => "  + ",
        TipoRiga.Errore => "ERR!",
        _ => "  i ",
    };

    public override string ToString() => $"{Ora:HH:mm:ss.fff} {Prefisso} {Testo}";

    public string RigaFile() => $"{Ora:yyyy-MM-dd HH:mm:ss.fff} {Prefisso} {Testo}";
}

/// <summary>
/// Registro del traffico condiviso fra il pannello in basso, la finestra del log e il file (come nel
/// banco di prova di pagAmico): tutti leggono da qui, quindi mostrano le stesse righe.
/// </summary>
public sealed class RegistroTraffico
{
    private readonly List<RigaTraffico> _righe = new();
    private readonly object _gate = new();

    /// <summary>Righe tenute in memoria; le piu' vecchie si scartano (il file le ha tutte).</summary>
    public int Capienza { get; set; } = 5000;

    public event EventHandler<RigaTraffico>? RigaAggiunta;
    public event EventHandler? Svuotato;

    public IReadOnlyList<RigaTraffico> Fotografia()
    {
        lock (_gate) return _righe.ToList();
    }

    public int Conteggio
    {
        get { lock (_gate) return _righe.Count; }
    }

    public RigaTraffico Aggiungi(TipoRiga tipo, string testo, int? tipoRichiesta = null)
    {
        var riga = new RigaTraffico(DateTime.Now, tipo, testo ?? string.Empty, tipoRichiesta);
        lock (_gate)
        {
            _righe.Add(riga);
            if (_righe.Count > Capienza) _righe.RemoveRange(0, _righe.Count - Capienza);
        }
        RigaAggiunta?.Invoke(this, riga);
        return riga;
    }

    public void Svuota()
    {
        lock (_gate) _righe.Clear();
        Svuotato?.Invoke(this, EventArgs.Empty);
    }

    public string TestoSemplice(Func<RigaTraffico, bool>? filtro = null)
    {
        var sb = new StringBuilder();
        foreach (var r in Fotografia().Where(r => filtro?.Invoke(r) ?? true))
            sb.AppendLine(r.RigaFile());
        return sb.ToString();
    }
}
