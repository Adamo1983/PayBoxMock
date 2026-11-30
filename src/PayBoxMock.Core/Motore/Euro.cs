using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PayBoxMock.Core.Motore;

/// <summary>
/// Importi in centesimi, come li scambia la VNE ("importo", "amount", "inserted", "rest" sono interi
/// in centesimi), e loro scrittura in euro per la finestra e per il log.
/// </summary>
public static class Euro
{
    private static readonly CultureInfo Italiano = CultureInfo.GetCultureInfo("it-IT");

    /// <summary>Tagli delle monete in centesimi: sono i campi moneta_1 ... moneta_200 dello stato della cassa.</summary>
    public static readonly int[] Monete = { 1, 2, 5, 10, 20, 50, 100, 200 };

    /// <summary>Tagli delle banconote in centesimi: sono le chiavi di detailNotesStacker.</summary>
    public static readonly int[] Banconote = { 500, 1000, 2000, 5000, 10000, 20000, 50000 };

    /// <summary>Tutti i tagli, dal piu' grande: serve a scomporre un importo nei pezzi del cliente.</summary>
    public static readonly int[] TuttiDalPiuGrande = Banconote.Concat(Monete).OrderByDescending(x => x).ToArray();

    public static bool IsMoneta(int valore) => Array.IndexOf(Monete, valore) >= 0;

    public static bool IsBanconota(int valore) => Array.IndexOf(Banconote, valore) >= 0;

    /// <summary>"1.234,50 €"</summary>
    public static string Testo(int centesimi) => (centesimi / 100m).ToString("#,##0.00", Italiano) + " €";

    /// <summary>Nome breve di un taglio: "20 €", "2 €", "50 cent".</summary>
    public static string Taglio(int centesimi) => centesimi >= 100
        ? (centesimi / 100m).ToString("0.##", Italiano) + " €"
        : centesimi + " cent";

    /// <summary>Euro (anche con i centesimi) in centesimi, arrotondati.</summary>
    public static int DaEuro(decimal euro) => (int)Math.Round(euro * 100m, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Scompone un importo nei pezzi che il cliente infila, dal taglio piu' grande: 23,50 € diventa
    /// 20 € + 2 € + 1 € + 50 cent. Il cliente ha pezzi di ogni taglio, quindi basta l'algoritmo goloso.
    /// </summary>
    public static List<int> Scomponi(int centesimi)
    {
        var pezzi = new List<int>();
        int restante = Math.Max(0, centesimi);
        foreach (int taglio in TuttiDalPiuGrande)
        {
            while (restante >= taglio)
            {
                pezzi.Add(taglio);
                restante -= taglio;
            }
        }
        return pezzi;
    }

    /// <summary>"1 × 20 €, 2 × 2 €" per una composizione taglio → quantita'.</summary>
    public static string Descrivi(IEnumerable<KeyValuePair<int, int>> composizione)
    {
        var parti = composizione
            .Where(x => x.Value > 0)
            .OrderByDescending(x => x.Key)
            .Select(x => $"{x.Value} × {Taglio(x.Key)}")
            .ToList();
        return parti.Count == 0 ? "nessun pezzo" : string.Join(", ", parti);
    }

    /// <summary>Come <see cref="Descrivi(IEnumerable{KeyValuePair{int,int}})"/> per un elenco di pezzi.</summary>
    public static string Descrivi(IEnumerable<int> pezzi) =>
        Descrivi(pezzi.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count()));
}
