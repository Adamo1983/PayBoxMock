using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace PayBoxMock;

/// <summary>Come e' andato un comando netsh lanciato da amministratore.</summary>
internal enum EsitoNetsh
{
    Riuscito,
    Fallito,

    /// <summary>L'utente ha risposto No alla richiesta del Controllo dell'account utente.</summary>
    Annullato,
}

/// <summary>La prenotazione trovata da "netsh http show urlacl" (Utente null se non si legge).</summary>
internal sealed record PrenotazioneTrovata(bool Esiste, string? Utente, string Testo);

/// <summary>
/// La prenotazione dell'indirizzo per http.sys: netsh http add / delete urlacl. Per aggiungerla o toglierla si
/// chiede a Windows di lanciare netsh come amministratore (Verb "runas"): compare la richiesta del Controllo
/// dell'account utente e la conferma Adamo. Fatta una volta, la prenotazione resta anche dopo il riavvio del PC e
/// PayBoxMock gira da utente normale. Leggerla (show) non chiede permessi.
/// </summary>
internal static class PrenotazioneIndirizzo
{
    /// <summary>
    /// L'utente di questa sessione, come lo vuole netsh: DOMINIO\nome. Non "Everyone": su Windows in italiano il
    /// gruppo ha un altro nome, e comunque basta l'utente che usa PayBoxMock.
    /// </summary>
    public static string Utente
    {
        get
        {
            using var identita = WindowsIdentity.GetCurrent();
            return identita.Name;
        }
    }

    public static string ArgomentiAggiungi(string prefisso) => $"http add urlacl url={prefisso} user=\"{Utente}\"";

    public static string ArgomentiTogli(string prefisso) => $"http delete urlacl url={prefisso}";

    /// <summary>Il comando da lanciare a mano (va bene sia in PowerShell sia nel prompt dei comandi).</summary>
    public static string ComandoAggiungi(string prefisso) => "netsh " + ArgomentiAggiungi(prefisso);

    public static string ComandoTogli(string prefisso) => "netsh " + ArgomentiTogli(prefisso);

    /// <summary>
    /// Argomenti di cmd.exe per sostituire una prenotazione che c'e' gia' per un altro utente: toglie e rimette con
    /// una sola richiesta dei permessi. Con /s cmd toglie solo le virgolette esterne, quelle del nome restano.
    /// </summary>
    public static string ArgomentiSostituisci(string prefisso) =>
        $"/s /c \"netsh {ArgomentiTogli(prefisso)} >nul 2>&1 & netsh {ArgomentiAggiungi(prefisso)}\"";

    private static readonly Lazy<Encoding> CodificaConsole = new(() =>
    {
        try
        {
            // netsh scrive nella codifica OEM della console (850 su Windows in italiano).
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch (Exception)
        {
            return Encoding.UTF8;
        }
    });

    /// <summary>netsh http show urlacl url=prefisso: chi ha la prenotazione, senza chiedere permessi.</summary>
    public static PrenotazioneTrovata Leggi(string prefisso)
    {
        string testo;
        try
        {
            var psi = new ProcessStartInfo("netsh", $"http show urlacl url={prefisso}")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = CodificaConsole.Value,
                StandardErrorEncoding = CodificaConsole.Value,
            };
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("netsh non avviato");
            testo = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(10_000);
        }
        catch (Exception ex)
        {
            return new PrenotazioneTrovata(false, null, $"netsh non avviato: {ex.Message}");
        }

        var righe = testo.Split('\n').Select(r => r.Trim()).Where(r => r.Length > 0 && !r.All(c => c == '-')).ToList();
        string riassunto = string.Join(" · ", righe);
        int i = righe.FindIndex(r => r.Contains(prefisso, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return new PrenotazioneTrovata(false, null, riassunto);

        // Dopo la riga dell'URL viene "Utente: DOMINIO\nome" ("User:" su Windows in inglese): si prende la prima
        // con i due punti e la barra rovesciata.
        string? utente = righe
            .Skip(i + 1)
            .Take(3)
            .Where(r => r.Contains(':') && r.Contains('\\'))
            .Select(r => r[(r.IndexOf(':') + 1)..].Trim())
            .FirstOrDefault();
        return new PrenotazioneTrovata(true, utente, riassunto);
    }

    /// <summary>
    /// Lancia un comando da amministratore: Windows mostra la richiesta dei permessi davanti alla finestra
    /// (finestra). Si aspetta la fine su un altro thread, cosi' la finestra resta viva.
    /// </summary>
    public static Task<(EsitoNetsh Esito, int Codice)> EseguiDaAmministratoreAsync(string eseguibile, string argomenti, IntPtr finestra) =>
        Task.Run(() =>
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(eseguibile, argomenti)
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    ErrorDialogParentHandle = finestra,
                });
                if (p == null) return (EsitoNetsh.Fallito, -1);
                p.WaitForExit();
                return (p.ExitCode == 0 ? EsitoNetsh.Riuscito : EsitoNetsh.Fallito, p.ExitCode);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                // ERROR_CANCELLED: No alla richiesta del Controllo dell'account utente.
                return (EsitoNetsh.Annullato, ex.NativeErrorCode);
            }
            catch (Win32Exception ex)
            {
                return (EsitoNetsh.Fallito, ex.NativeErrorCode);
            }
        });
}
