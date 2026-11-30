using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace PayBoxMock.Prova;

/// <summary>
/// Una riga di ClienteGiano: "OK &lt;ms&gt; &lt;json&gt;" (la risposta come la legge Giano) o
/// "EX &lt;ms&gt; &lt;eccezione&gt;: &lt;messaggio&gt;".
/// </summary>
internal sealed record Risultato(bool Ok, long Ms, string Testo, string Comando)
{
    public static Risultato Leggi(string riga, string comando)
    {
        var parti = riga.Split(' ', 3);
        bool ok = parti[0] == "OK";
        long ms = parti.Length > 1 && long.TryParse(parti[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : -1;
        return new Risultato(ok, ms, parti.Length > 2 ? parti[2] : string.Empty, comando);
    }

    public JsonNode? Json => Ok && Testo.StartsWith('{') ? JsonNode.Parse(Testo) : null;

    /// <summary>Un campo della risposta di Giano, come testo (null se manca).</summary>
    public string? Campo(string percorso)
    {
        JsonNode? n = Json;
        foreach (string parte in percorso.Split('.'))
        {
            if (n is null) return null;
            n = n[parte];
        }
        return n?.ToString();
    }

    public double? Numero(string percorso) =>
        double.TryParse(Campo(percorso), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;

    public override string ToString() => $"{(Ok ? "OK" : "EX")} {Ms} ms {Testo}";
}

/// <summary>
/// ClienteGiano.exe tenuto aperto per tutto il collaudo: un solo processo, quindi le connessioni HTTP
/// restano aperte fra una richiesta e l'altra come in Giano.
/// </summary>
internal sealed class ClienteGianoProcesso : IDisposable
{
    private readonly Process _processo;
    private readonly BlockingCollection<string> _righe = new();
    private readonly List<string> _log = new();

    public ClienteGianoProcesso(string eseguibile, string url, string operatore)
    {
        var psi = new ProcessStartInfo(eseguibile)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--url");
        psi.ArgumentList.Add(url);
        psi.ArgumentList.Add("--opname");
        psi.ArgumentList.Add(operatore);
        psi.ArgumentList.Add("--log");

        _processo = Process.Start(psi) ?? throw new InvalidOperationException($"Avvio non riuscito: {eseguibile}");
        _processo.OutputDataReceived += (_, e) => { if (e.Data != null) _righe.Add(e.Data); };
        _processo.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.Add(e.Data); };
        _processo.BeginOutputReadLine();
        _processo.BeginErrorReadLine();
    }

    /// <summary>Le righe che il codice di Giano ha scritto nel suo log ("ACP, ...").</summary>
    public IReadOnlyList<string> LogGiano
    {
        get { lock (_log) return _log.ToList(); }
    }

    public Risultato Invia(string comando, int attesaMassimaMs = 60_000)
    {
        _processo.StandardInput.WriteLine(comando);
        _processo.StandardInput.Flush();
        if (!_righe.TryTake(out string? riga, attesaMassimaMs))
            throw new TimeoutException($"ClienteGiano non ha risposto a «{comando}» in {attesaMassimaMs} ms");
        return Risultato.Leggi(riga, comando);
    }

    public void Dispose()
    {
        try
        {
            if (!_processo.HasExited)
            {
                _processo.StandardInput.WriteLine("esci");
                _processo.StandardInput.Flush();
                if (!_processo.WaitForExit(3000)) _processo.Kill();
            }
        }
        catch (Exception)
        {
            // gia' chiuso
        }
        _processo.Dispose();
    }

    /// <summary>
    /// Trova ClienteGiano.exe compilato (Debug o Release, il piu' recente); se manca prova a compilarlo.
    /// </summary>
    public static string? Trova(string radice, Action<string> scrivi)
    {
        string? Cerca()
        {
            var candidati = new[] { "Debug", "Release" }
                .Select(c => Path.Combine(radice, "test", "ClienteGiano", "bin", c, "net47", "ClienteGiano.exe"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToList();
            return candidati.FirstOrDefault();
        }

        string? trovato = Cerca();
        if (trovato != null) return trovato;

        string progetto = Path.Combine(radice, "test", "ClienteGiano", "ClienteGiano.csproj");
        scrivi($"ClienteGiano.exe non c'è: lo compilo ({progetto})");
        var psi = new ProcessStartInfo("dotnet") { UseShellExecute = false };
        psi.ArgumentList.Add("build");
        psi.ArgumentList.Add(progetto);
        psi.ArgumentList.Add("-nologo");
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("q");
        using var p = Process.Start(psi);
        p?.WaitForExit();
        return Cerca();
    }
}
