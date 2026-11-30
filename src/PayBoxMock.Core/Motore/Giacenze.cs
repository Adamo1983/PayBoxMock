using System;
using System.Collections.Generic;
using System.Linq;

namespace PayBoxMock.Core.Motore;

/// <summary>
/// Un taglio di moneta nell'hopper: i campi moneta_X, moneta_X_alert, moneta_X_min_level,
/// moneta_X_max_level, moneta_X_accept, moneta_X_recycle dello stato della cassa (richiesta 20).
/// </summary>
public sealed class Moneta
{
    public int Valore { get; set; }
    public int Quantita { get; set; }

    /// <summary>min_level: sotto questa quantita' l'allarme e' "basso" (dotazione iniziale).</summary>
    public int Minimo { get; set; }

    /// <summary>max_level: oltre, le monete inserite finiscono nello stacker e non servono piu' per il resto.</summary>
    public int Massimo { get; set; }

    /// <summary>accept: se 0 la gettoniera rifiuta la moneta e la rende subito al cliente.</summary>
    public bool Accettata { get; set; } = true;

    /// <summary>recycle: se 0 la moneta va nello stacker e non si usa per il resto.</summary>
    public bool Riciclata { get; set; } = true;

    public Moneta Copia() => (Moneta)MemberwiseClone();
}

/// <summary>
/// Un cassetto del riciclatore di banconote: banconota_1 ... banconota_4 dello stato della cassa
/// (valore, quantita, alert, min_level, max_level). Le banconote del suo taglio servono per il resto.
/// </summary>
public sealed class Cassetto
{
    public int Valore { get; set; }
    public int Quantita { get; set; }
    public int Minimo { get; set; }
    public int Massimo { get; set; }

    public Cassetto Copia() => (Cassetto)MemberwiseClone();
}

/// <summary>Dove finisce un pezzo inserito.</summary>
public enum DestinoPezzo
{
    Rifiutato,
    Hopper,
    StackerMonete,
    Cassetto,
    StackerBanconote,
}

/// <summary>
/// Le giacenze finte della VNE. Il resto si da' solo con i pezzi "riciclabili": le monete
/// dell'hopper con recycle = 1 e le banconote dei cassetti del riciclatore. Gli stacker (cassa delle
/// monete e delle banconote) raccolgono il resto dei pezzi e non danno resto: e' cosi' che il resto
/// disponibile resta coerente con quello che la finestra mostra.
/// </summary>
public sealed class Giacenze
{
    public const int NumeroCassetti = 4;

    public List<Moneta> Monete { get; set; } = new();
    public List<Cassetto> Cassetti { get; set; } = new();

    /// <summary>detailNotesStacker: banconote nello stacker, taglio in centesimi → quantita'.</summary>
    public SortedDictionary<int, int> StackerBanconote { get; set; } = new();

    /// <summary>Monete nello stacker (non riciclate o hopper pieno), taglio → quantita'.</summary>
    public SortedDictionary<int, int> StackerMonete { get; set; } = new();

    public bool ErroreRiciclatore { get; set; }
    public string MessaggioRiciclatore { get; set; } = "OK";
    public bool ErroreHopper { get; set; }
    public string MessaggioHopper { get; set; } = "OK";

    // ================================================================= preimpostate

    /// <summary>Macchina carica: il resto c'e' quasi sempre.</summary>
    public static Giacenze Piena()
    {
        var g = new Giacenze();
        int[] quantita = { 100, 100, 100, 100, 100, 80, 60, 40 };
        for (int i = 0; i < Euro.Monete.Length; i++)
            g.Monete.Add(new Moneta { Valore = Euro.Monete[i], Quantita = quantita[i], Minimo = 20, Massimo = 400 });

        g.Cassetti.Add(new Cassetto { Valore = 500, Quantita = 30, Minimo = 5, Massimo = 60 });
        g.Cassetti.Add(new Cassetto { Valore = 1000, Quantita = 30, Minimo = 5, Massimo = 60 });
        g.Cassetti.Add(new Cassetto { Valore = 2000, Quantita = 20, Minimo = 5, Massimo = 60 });
        g.Cassetti.Add(new Cassetto { Valore = 5000, Quantita = 10, Minimo = 2, Massimo = 60 });
        g.Normalizza();
        return g;
    }

    /// <summary>Hopper e cassetti vuoti: niente resto, se non con i pezzi che il cliente inserisce.</summary>
    public void Svuota()
    {
        foreach (var m in Monete) m.Quantita = 0;
        foreach (var c in Cassetti) c.Quantita = 0;
    }

    /// <summary>Una moneta per taglio (due da 1 cent), cassetti vuoti: 3,89 € di resto in tutto.</summary>
    public void PocheMonete()
    {
        foreach (var m in Monete) m.Quantita = m.Valore == 1 ? 2 : 1;
        foreach (var c in Cassetti) c.Quantita = 0;
    }

    /// <summary>Svuota gli stacker, come quando si ritira l'incasso.</summary>
    public void SvuotaStacker()
    {
        foreach (int v in StackerBanconote.Keys.ToList()) StackerBanconote[v] = 0;
        foreach (int v in StackerMonete.Keys.ToList()) StackerMonete[v] = 0;
    }

    /// <summary>
    /// Rimette a posto quello che arriva dal file delle impostazioni: otto monete nell'ordine
    /// giusto, quattro cassetti, tutti i tagli negli stacker, niente quantita' negative.
    /// </summary>
    public void Normalizza()
    {
        var monete = new List<Moneta>();
        foreach (int v in Euro.Monete)
        {
            var m = Monete.FirstOrDefault(x => x.Valore == v)?.Copia() ?? new Moneta { Valore = v, Minimo = 20, Massimo = 400 };
            m.Quantita = Math.Max(0, m.Quantita);
            m.Minimo = Math.Max(0, m.Minimo);
            m.Massimo = Math.Max(1, m.Massimo);
            monete.Add(m);
        }
        Monete = monete;

        Cassetti = Cassetti.Take(NumeroCassetti).Select(x => x.Copia()).ToList();
        while (Cassetti.Count < NumeroCassetti)
            Cassetti.Add(new Cassetto { Valore = Euro.Banconote[Math.Min(Cassetti.Count, Euro.Banconote.Length - 1)], Minimo = 5, Massimo = 60 });
        foreach (var c in Cassetti)
        {
            if (!Euro.IsBanconota(c.Valore)) c.Valore = 500;
            c.Quantita = Math.Max(0, c.Quantita);
            c.Minimo = Math.Max(0, c.Minimo);
            c.Massimo = Math.Max(1, c.Massimo);
        }

        StackerBanconote = Completa(StackerBanconote, Euro.Banconote);
        StackerMonete = Completa(StackerMonete, Euro.Monete);
        MessaggioRiciclatore ??= "OK";
        MessaggioHopper ??= "OK";
    }

    private static SortedDictionary<int, int> Completa(SortedDictionary<int, int>? origine, int[] tagli)
    {
        var d = new SortedDictionary<int, int>();
        foreach (int v in tagli)
            d[v] = origine != null && origine.TryGetValue(v, out int q) ? Math.Max(0, q) : 0;
        return d;
    }

    public Giacenze Copia() => new()
    {
        Monete = Monete.Select(x => x.Copia()).ToList(),
        Cassetti = Cassetti.Select(x => x.Copia()).ToList(),
        StackerBanconote = new SortedDictionary<int, int>(StackerBanconote),
        StackerMonete = new SortedDictionary<int, int>(StackerMonete),
        ErroreRiciclatore = ErroreRiciclatore,
        MessaggioRiciclatore = MessaggioRiciclatore,
        ErroreHopper = ErroreHopper,
        MessaggioHopper = MessaggioHopper,
    };

    // ================================================================= movimenti

    /// <summary>
    /// Un pezzo entra nella macchina. Moneta: hopper se e' riciclata e c'e' posto, altrimenti stacker;
    /// rifiutata se la gettoniera non la accetta (in refill con acceptAll la accetta comunque).
    /// Banconota: il primo cassetto del suo taglio con posto, altrimenti stacker.
    /// </summary>
    public DestinoPezzo Inserisci(int valore, bool accettaTutto, out int numeroCassetto)
    {
        numeroCassetto = 0;

        if (Euro.IsMoneta(valore))
        {
            var m = Monete.FirstOrDefault(x => x.Valore == valore);
            if (m == null || (!m.Accettata && !accettaTutto))
                return DestinoPezzo.Rifiutato;

            if (m.Riciclata && m.Quantita < m.Massimo)
            {
                m.Quantita++;
                return DestinoPezzo.Hopper;
            }

            StackerMonete[valore] = StackerMonete.GetValueOrDefault(valore) + 1;
            return DestinoPezzo.StackerMonete;
        }

        if (Euro.IsBanconota(valore))
        {
            for (int i = 0; i < Cassetti.Count; i++)
            {
                var c = Cassetti[i];
                if (c.Valore == valore && c.Quantita < c.Massimo)
                {
                    c.Quantita++;
                    numeroCassetto = i + 1;
                    return DestinoPezzo.Cassetto;
                }
            }

            StackerBanconote[valore] = StackerBanconote.GetValueOrDefault(valore) + 1;
            return DestinoPezzo.StackerBanconote;
        }

        return DestinoPezzo.Rifiutato;
    }

    /// <summary>I pezzi con cui la macchina puo' dare il resto, taglio → quantita'.</summary>
    public List<(int Valore, int Quantita)> PezziPerResto()
    {
        var d = new Dictionary<int, int>();
        foreach (var m in Monete.Where(x => x.Riciclata && x.Quantita > 0))
            d[m.Valore] = d.GetValueOrDefault(m.Valore) + m.Quantita;
        foreach (var c in Cassetti.Where(x => x.Quantita > 0))
            d[c.Valore] = d.GetValueOrDefault(c.Valore) + c.Quantita;
        return d.OrderByDescending(x => x.Key).Select(x => (x.Key, x.Value)).ToList();
    }

    /// <summary>Totale che la macchina puo' erogare (resto o restituzione), in centesimi.</summary>
    public int TotalePerResto => PezziPerResto().Sum(x => x.Valore * x.Quantita);

    /// <summary>Totale delle banconote nello stacker: il campo recycler.stacker.</summary>
    public int TotaleStackerBanconote => StackerBanconote.Sum(x => x.Key * x.Value);

    /// <summary>Totale delle monete nello stacker: il campo hopper.stacker.</summary>
    public int TotaleStackerMonete => StackerMonete.Sum(x => x.Key * x.Value);

    /// <summary>Toglie dalla macchina i pezzi erogati (calcolati da <see cref="CalcoloResto"/>).</summary>
    public void Togli(IReadOnlyDictionary<int, int> pezzi)
    {
        foreach (var (valore, quantita) in pezzi)
        {
            int daTogliere = quantita;

            if (Euro.IsMoneta(valore))
            {
                var m = Monete.First(x => x.Valore == valore);
                m.Quantita = Math.Max(0, m.Quantita - daTogliere);
                continue;
            }

            foreach (var c in Cassetti.Where(x => x.Valore == valore))
            {
                int presi = Math.Min(daTogliere, c.Quantita);
                c.Quantita -= presi;
                daTogliere -= presi;
                if (daTogliere == 0) break;
            }
        }
    }
}
