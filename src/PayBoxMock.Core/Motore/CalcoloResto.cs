using System;
using System.Collections.Generic;
using System.Linq;

namespace PayBoxMock.Core.Motore;

/// <summary>
/// Quanti e quali pezzi eroga la macchina per dare un resto (o restituire i soldi inseriti) con le
/// quantita' che ha davvero. Prima si prova l'algoritmo goloso; se non arriva alla cifra si cerca fra
/// tutte le combinazioni: con 1 moneta da 50 cent e 3 da 20, per 60 cent il goloso prende la 50 e si
/// ferma, la ricerca trova le tre da 20. Se la cifra esatta non si puo' comporre, si eroga la cifra
/// piu' alta che si riesce a comporre sotto quella dovuta: e' il caso del "resto non disponibile"
/// (notCompleted) e della restituzione incompleta (returned con rest minore dell'inserito).
/// </summary>
public static class CalcoloResto
{
    /// <param name="disponibili">pezzi riciclabili, taglio in centesimi → quantita'</param>
    /// <param name="obiettivo">cifra da erogare, in centesimi</param>
    /// <param name="erogabile">cifra che si riesce a erogare (uguale all'obiettivo, o meno)</param>
    /// <returns>i pezzi da erogare, taglio → quantita'</returns>
    public static SortedDictionary<int, int> Componi(IEnumerable<(int Valore, int Quantita)> disponibili, int obiettivo, out int erogabile)
    {
        var risultato = new SortedDictionary<int, int>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
        erogabile = 0;
        if (obiettivo <= 0) return risultato;

        var pezzi = disponibili
            .Where(p => p.Valore > 0 && p.Quantita > 0)
            .OrderByDescending(p => p.Valore)
            .ToList();

        long totale = pezzi.Sum(p => (long)p.Valore * p.Quantita);
        int limite = (int)Math.Min(obiettivo, totale);
        if (limite <= 0) return risultato;

        // Prima il goloso, come una cassa vera: con i tagli dell'euro, quando le quantita' bastano, da' il
        // resto col minimo dei pezzi (26,50 € = 20 € + 5 € + 1 € + 50 cent).
        int restante = obiettivo;
        var goloso = new SortedDictionary<int, int>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
        foreach (var (valore, quantita) in pezzi)
        {
            int n = Math.Min(quantita, restante / valore);
            if (n == 0) continue;
            goloso[valore] = n;
            restante -= n * valore;
        }
        if (restante == 0)
        {
            erogabile = obiettivo;
            return goloso;
        }

        // Ogni quantita' diventa pacchetti da 1, 2, 4, ... pezzi: qualunque numero di pezzi di quel taglio
        // e' la somma di pacchetti diversi, e il problema diventa uno zaino 0/1 sulle cifre 0..limite.
        var pacchetti = new List<(int Taglio, int Pezzi)>();
        foreach (var (valore, quantita) in pezzi)
        {
            int restanti = quantita;
            for (int k = 1; restanti > 0; k *= 2)
            {
                int n = Math.Min(k, restanti);
                pacchetti.Add((valore, n));
                restanti -= n;
            }
        }

        // da[c] = pacchetto che per primo ha raggiunto la cifra c (-1: non raggiunta). Le cifre si
        // scorrono dall'alto, quindi c - valore riflette solo i pacchetti precedenti: risalendo la
        // catena ogni pacchetto si usa una volta sola. I tagli grandi vengono prima, quindi a parita'
        // di cifra si preferiscono meno pezzi.
        var da = new int[limite + 1];
        Array.Fill(da, -1);
        da[0] = int.MaxValue;

        for (int i = 0; i < pacchetti.Count; i++)
        {
            long valorePacchetto = (long)pacchetti[i].Taglio * pacchetti[i].Pezzi;
            if (valorePacchetto > limite) continue;
            int v = (int)valorePacchetto;

            for (int c = limite; c >= v; c--)
            {
                if (da[c] == -1 && da[c - v] != -1)
                    da[c] = i;
            }
        }

        int migliore = limite;
        while (migliore > 0 && da[migliore] == -1) migliore--;
        erogabile = migliore;

        for (int c = migliore; c > 0;)
        {
            var (taglio, n) = pacchetti[da[c]];
            risultato[taglio] = risultato.GetValueOrDefault(taglio) + n;
            c -= taglio * n;
        }

        return risultato;
    }
}
