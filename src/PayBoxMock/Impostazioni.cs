using System;
using System.IO;
using System.Text.Json;
using PayBoxMock.Core.Motore;
using PayBoxMock.Core.Server;

namespace PayBoxMock;

/// <summary>
/// Le impostazioni e le giacenze, salvate alla chiusura in %LOCALAPPDATA%\PayBoxMock\impostazioni.json:
/// alla riapertura la macchina ha i contanti di prima e gli id ripartono da dove erano arrivati.
/// </summary>
internal sealed class Impostazioni
{
    public string Prefisso { get; set; } = ServerVne.PrefissoPredefinito;
    public bool AvvioAutomatico { get; set; } = true;
    public string Versione { get; set; } = "PayBoxMock 1.0";
    public int TempoErogazioneMs { get; set; } = 1500;
    public bool LimitaErogazione { get; set; }
    public int LimiteErogazione { get; set; }
    public long ProssimoId { get; set; } = 1;
    public bool RegistraSuFile { get; set; } = true;
    public bool DettagliHttp { get; set; }
    public bool NascondiRoutine { get; set; }
    public Giacenze Giacenze { get; set; } = Giacenze.Piena();

    public static string Cartella => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PayBoxMock");

    public static string Percorso => Path.Combine(Cartella, "impostazioni.json");

    // Encoder rilassato: il file si legge a mano ("http://+:80/" invece di "http://+:80/").
    private static readonly JsonSerializerOptions Opzioni = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Impostazioni Carica()
    {
        Impostazioni i;
        try
        {
            i = File.Exists(Percorso)
                ? JsonSerializer.Deserialize<Impostazioni>(File.ReadAllText(Percorso), Opzioni) ?? new Impostazioni()
                : new Impostazioni();
        }
        catch (Exception)
        {
            // File rovinato o di una versione diversa: si riparte dai valori di fabbrica.
            i = new Impostazioni();
        }

        i.Giacenze ??= Giacenze.Piena();
        i.Giacenze.Normalizza();
        if (string.IsNullOrWhiteSpace(i.Prefisso)) i.Prefisso = ServerVne.PrefissoPredefinito;
        if (i.ProssimoId < 1) i.ProssimoId = 1;
        return i;
    }

    /// <summary>Salva; restituisce l'errore, se c'e'.</summary>
    public string? Salva()
    {
        try
        {
            Directory.CreateDirectory(Cartella);
            File.WriteAllText(Percorso, JsonSerializer.Serialize(this, Opzioni));
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
