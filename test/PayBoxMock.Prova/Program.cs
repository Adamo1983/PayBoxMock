using System;
using System.IO;
using System.Linq;
using System.Text;
using PayBoxMock.Core.Motore;
using PayBoxMock.Core.Registro;
using PayBoxMock.Core.Server;

namespace PayBoxMock.Prova;

/// <summary>
/// Collaudo di PayBoxMock con il codice del protocollo di Giano.
///
///   dotnet run --project test/PayBoxMock.Prova [-- --verboso] [--prefisso P] [--cliente ClienteGiano.exe]
///
/// Il server ascolta sul prefisso di prova (http://+:80/Temporary_Listen_Addresses/selfcashapi/, che
/// Windows riserva a tutti), il cliente davanti alla VNE lo fa questo programma chiamando il motore, le
/// richieste le manda ClienteGiano.exe: .NET Framework 4.7 e AutomaticCashProtocol di Giano.
/// Uscita 0 se tutte le verifiche passano.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        string prefisso = ServerVne.PrefissoSenzaPrenotazione;
        string? cliente = null;
        bool verboso = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--prefisso" && i + 1 < args.Length) prefisso = args[++i];
            else if (args[i] == "--cliente" && i + 1 < args.Length) cliente = args[++i];
            else if (args[i] == "--verboso") verboso = true;
        }

        string? radice = TrovaRadice();
        if (radice == null && cliente == null)
        {
            Console.WriteLine("Non trovo la cartella del repository (PayBoxMock.slnx): indicare --cliente <ClienteGiano.exe>.");
            return 2;
        }

        cliente ??= ClienteGianoProcesso.Trova(radice!, Console.WriteLine);
        if (cliente == null || !File.Exists(cliente))
        {
            Console.WriteLine("ClienteGiano.exe non trovato e non compilabile: serve GianoITA accanto (vedi test/ClienteGiano/ClienteGiano.csproj).");
            return 2;
        }

        var registro = new RegistroTraffico { Capienza = 100_000 };
        if (verboso) registro.RigaAggiunta += (_, r) => Console.WriteLine($"        | {r}");

        var cassa = new CassaVne(Giacenze.Piena(), 1) { TempoErogazioneMs = Collaudo.TempoErogazioneMs };
        cassa.Nota += (_, testo) => registro.Aggiungi(TipoRiga.Info, testo);

        using var server = new ServerVne(cassa, registro) { DettagliHttp = true, TrattieniPerSecondi = 5 };
        try
        {
            server.Avvia(prefisso);
        }
        catch (ErroreAvvioServer ex)
        {
            Console.WriteLine(ex.Message);
            return 2;
        }

        string url = UrlPerIlClient(prefisso);
        Console.WriteLine($"PayBoxMock: collaudo con il codice di Giano");
        Console.WriteLine($"  server:  {prefisso}");
        Console.WriteLine($"  client:  {cliente}");
        Console.WriteLine($"  url:     {url}");

        var collaudo = new Collaudo(cassa, server, cliente, url);
        collaudo.Esegui();

        string fileLog = Path.Combine(AppContext.BaseDirectory, $"collaudo-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        File.WriteAllText(fileLog, registro.TestoSemplice());
        Console.WriteLine($"Traffico completo: {fileLog}");

        return collaudo.Falliti == 0 ? 0 : 1;
    }

    /// <summary>http://+:80/x/ → http://127.0.0.1/x/ (la porta 80 non si scrive, come fa Giano).</summary>
    private static string UrlPerIlClient(string prefisso)
    {
        var uri = new Uri(prefisso.Replace("://+", "://127.0.0.1").Replace("://*", "://127.0.0.1"));
        string porta = uri.IsDefaultPort ? string.Empty : $":{uri.Port}";
        return $"{uri.Scheme}://{uri.Host}{porta}{uri.AbsolutePath}";
    }

    private static string? TrovaRadice()
    {
        var cartella = new DirectoryInfo(AppContext.BaseDirectory);
        while (cartella != null)
        {
            if (cartella.GetFiles("PayBoxMock.slnx").Any()) return cartella.FullName;
            cartella = cartella.Parent;
        }
        return null;
    }
}
