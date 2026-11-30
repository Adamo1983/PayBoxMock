using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PayBoxMock.Core.Protocollo;

/// <summary>
/// Lettura tollerante delle richieste. Giano scrive il JSON a mano (AutomaticCashProtocol): gli spazi
/// variano, l'id della richiesta 2 arriva senza virgolette e quello della 3 con le virgolette, e le
/// richieste 32, 90 e 91 hanno la virgola in fondo all'oggetto. Si accetta tutto questo.
/// </summary>
public static class Json
{
    private static readonly JsonDocumentOptions Opzioni = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>Il corpo come oggetto JSON, o null con il motivo.</summary>
    public static JsonObject? Leggi(string corpo, out string? errore)
    {
        try
        {
            var nodo = JsonNode.Parse(corpo, null, Opzioni);
            if (nodo is JsonObject oggetto)
            {
                // Forza la lettura di tutte le proprieta': con chiavi doppie l'errore esce qui.
                _ = oggetto.Count;
                errore = null;
                return oggetto;
            }

            errore = nodo is null ? "corpo vuoto" : "il corpo non e' un oggetto JSON";
            return null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            errore = ex.Message;
            return null;
        }
    }

    /// <summary>Un intero, anche se scritto come stringa ("17") o con i decimali (17.0).</summary>
    public static int? Intero(JsonNode? nodo)
    {
        long? l = Lungo(nodo);
        return l is >= int.MinValue and <= int.MaxValue ? (int)l.Value : null;
    }

    /// <summary>Come <see cref="Intero"/>, a 64 bit: per gli id.</summary>
    public static long? Lungo(JsonNode? nodo)
    {
        if (nodo is not JsonValue v) return null;

        if (v.TryGetValue<long>(out long l)) return l;

        if (v.TryGetValue<double>(out double d) && Math.Abs(d - Math.Round(d)) < 1e-9 && Math.Abs(d) < 9e15)
            return (long)Math.Round(d);

        if (v.TryGetValue<string>(out string? s) && long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long p))
            return p;

        return null;
    }

    /// <summary>Un testo; un numero diventa il suo testo.</summary>
    public static string? Testo(JsonNode? nodo)
    {
        if (nodo is null) return null;
        if (nodo is JsonValue v && v.TryGetValue<string>(out string? s)) return s;
        return nodo.ToJsonString();
    }

    /// <summary>Il JSON compatto di una risposta. L'encoder di default scrive \uXXXX fuori dall'ASCII:
    /// Giano rilegge la risposta con Encoding.ASCII, quindi deve restare ASCII.</summary>
    public static string Scrivi(JsonObject risposta) => risposta.ToJsonString();
}
