using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
#if GIANO
using Neo.AutomatedPaymentMachines.VneAutomaticCash;
using Neo.AutomatedPaymentMachines.VneAutomaticCash.Common;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
#endif

namespace ClienteGiano
{
    /// <summary>
    /// Manda alla VNE (o a PayBoxMock) le richieste che manda Giano, chiamando AutomaticCashProtocol di
    /// Giano: stessi JSON, stesso HttpWebRequest, stessa lettura delle risposte (Newtonsoft dynamic) e
    /// quindi le stesse eccezioni quando una risposta non va bene.
    ///
    ///   ClienteGiano.exe [--url http://127.0.0.1/selfcashapi/] [--timeout 3000] [--opname Asporto]
    ///                    [--limite-connessioni 2] [--log] [comando; comando; ...]
    ///
    /// Senza comandi sulla riga li legge da stdin, uno per riga (cosi' lo usa il collaudo). Per ogni
    /// comando scrive una riga:
    ///   OK &lt;ms&gt; &lt;risposta letta da Giano, in JSON&gt;
    ///   EX &lt;ms&gt; &lt;eccezione&gt;: &lt;messaggio&gt;
    /// </summary>
    internal static class Program
    {
        private const string Comandi =
            "Comandi (l'operatore e' quello di --opname):\n" +
            "  versione                 richiesta 82\n" +
            "  pagamento <euro>         richiesta 1, come VneAutomaticCashDevice.RequestNewPayment (refundable 0)\n" +
            "  stato <id>               richiesta 2\n" +
            "  stato-giano <id>         richiesta 2 con i 5 tentativi di VneAutomaticCashDevice.PollPendingPayment\n" +
            "  annulla <id> <1|2>       richiesta 3 (1 accetta il parziale, 2 restituisci)\n" +
            "  sospesi                  richiesta 5\n" +
            "  cassa                    richiesta 20\n" +
            "  refill-inizio            richiesta 30 (acceptAll 1, come Giano)\n" +
            "  refill-fine              richiesta 31\n" +
            "  login [nome]             richiesta 40\n" +
            "  logout [nome]            richiesta 41\n" +
            "  prelievo <euro>          richiesta 10, che Giano non usa\n" +
            "  grezzo <json>            il JSON cosi' com'e', risposta grezza\n" +
            "  attesa <ms>              pausa\n" +
            "  esci";

        private static int Main(string[] args)
        {
#if !GIANO
            Console.Error.WriteLine("ClienteGiano e' stato compilato senza GianoITA: ricompilare con -p:GianoDir=<cartella di GianoITA>.");
            return 2;
#else
            string url = "http://127.0.0.1/selfcashapi/";
            int timeout = 3000;
            string operatore = "Asporto";
            var comandiDaRiga = new StringBuilder();

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--url" when i + 1 < args.Length: url = args[++i]; break;
                    case "--timeout" when i + 1 < args.Length: timeout = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                    case "--opname" when i + 1 < args.Length: operatore = args[++i]; break;
                    case "--limite-connessioni" when i + 1 < args.Length: ServicePointManager.DefaultConnectionLimit = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                    case "--log": Neo.Helper.Logger.Attivo = true; break;
                    case "--help":
                    case "-h":
                    case "/?":
                        Console.WriteLine(Comandi);
                        return 0;
                    default: comandiDaRiga.Append(args[i]).Append(' '); break;
                }
            }

            AutomaticCashProtocol acp;
            RestClient rest;
            string endpoint;
            try
            {
                (acp, rest, endpoint) = Collega(url, timeout);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"URL non valido: {url} ({ex.Message}). Esempio: http://127.0.0.1/selfcashapi/");
                return 2;
            }

            Console.Error.WriteLine($"ClienteGiano: {url} (timeout {timeout} ms, limite connessioni {ServicePointManager.DefaultConnectionLimit}, opName \"{operatore}\")");

            if (comandiDaRiga.Length > 0)
            {
                foreach (string c in comandiDaRiga.ToString().Split(';'))
                {
                    if (!Esegui(c.Trim(), acp, rest, endpoint, operatore)) break;
                }
                return 0;
            }

            string riga;
            while ((riga = Console.In.ReadLine()) != null)
            {
                if (!Esegui(riga.Trim(), acp, rest, endpoint, operatore)) break;
            }
            return 0;
#endif
        }

#if GIANO
        /// <summary>
        /// Giano costruisce la RestClient con l'IP e senza porta; il percorso "selfcashapi/" e' un campo
        /// privato di AutomaticCashProtocol. Per parlare al prefisso di prova
        /// (/Temporary_Listen_Addresses/selfcashapi/) lo si cambia per riflessione: e' l'unica differenza
        /// da Giano, e c'e' solo se l'URL non finisce in /selfcashapi/ alla radice.
        /// </summary>
        private static (AutomaticCashProtocol, RestClient, string) Collega(string url, int timeout)
        {
            var uri = new Uri(url);
            var ip = IPAddress.Parse(uri.Host);
            int? porta = uri.IsDefaultPort ? (int?)null : uri.Port;
            bool https = uri.Scheme == Uri.UriSchemeHttps;
            string endpoint = uri.AbsolutePath.TrimStart('/');
            if (!endpoint.EndsWith("/", StringComparison.Ordinal)) endpoint += "/";

            var rest = new RestClient(ip, porta, https, timeout);
            var acp = new AutomaticCashProtocol(rest);

            if (endpoint != "selfcashapi/")
            {
                var campo = typeof(AutomaticCashProtocol).GetField("restEndPoint", BindingFlags.NonPublic | BindingFlags.Instance);
                if (campo == null) throw new InvalidOperationException("campo restEndPoint non trovato in AutomaticCashProtocol");
                campo.SetValue(acp, endpoint);
            }

            return (acp, rest, endpoint);
        }

        private static bool Esegui(string riga, AutomaticCashProtocol acp, RestClient rest, string endpoint, string operatore)
        {
            if (riga.Length == 0 || riga.StartsWith("#", StringComparison.Ordinal)) return true;

            string[] parti = riga.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            string comando = parti[0].ToLowerInvariant();
            string argomento = parti.Length > 1 ? parti[1].Trim() : string.Empty;
            string[] argomenti = argomento.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            if (comando == "esci") return false;

            var cronometro = Stopwatch.StartNew();
            try
            {
                object risposta;
                switch (comando)
                {
                    case "versione":
                        risposta = acp.GetMachineVersion();
                        break;
                    case "pagamento":
                        risposta = acp.SendPaymentRequest(Euro(argomenti[0]), operatore, false);
                        break;
                    case "stato":
                        risposta = acp.PollPendingPayment(argomenti[0], operatore);
                        break;
                    case "stato-giano":
                        risposta = StatoComeGiano(acp, argomenti[0], operatore);
                        break;
                    case "annulla":
                        risposta = acp.CancelPendingPayment(argomenti[0], (PaymentCancellationMode)int.Parse(argomenti[1], CultureInfo.InvariantCulture), operatore);
                        break;
                    case "sospesi":
                        risposta = acp.GetPendingPayments(operatore);
                        break;
                    case "cassa":
                        risposta = acp.GetCashStatus(operatore);
                        break;
                    case "refill-inizio":
                        risposta = acp.StartRefill(acceptAll: true, operatore);
                        break;
                    case "refill-fine":
                        risposta = acp.ExitRefill(operatore);
                        break;
                    case "login":
                        risposta = acp.Login(argomento.Length > 0 ? argomento : operatore);
                        break;
                    case "logout":
                        risposta = acp.Logout(argomento.Length > 0 ? argomento : operatore);
                        break;
                    case "prelievo":
                        risposta = acp.SendWithdrawalRequest(Euro(argomenti[0]), operatore);
                        break;
                    case "grezzo":
                        byte[] dati = rest.SendRequest(endpoint, HttpWebRequestMethod.Post, string.Empty, Encoding.ASCII.GetBytes(argomento));
                        Console.WriteLine($"OK {cronometro.ElapsedMilliseconds} {Encoding.ASCII.GetString(dati).Trim()}");
                        return true;
                    case "attesa":
                        Thread.Sleep(int.Parse(argomenti[0], CultureInfo.InvariantCulture));
                        Console.WriteLine($"OK {cronometro.ElapsedMilliseconds} {{}}");
                        return true;
                    default:
                        Console.WriteLine($"EX 0 ComandoSconosciuto: {comando}");
                        return true;
                }

                string json = JsonConvert.SerializeObject(risposta, Formatting.None, new StringEnumConverter());
                Console.WriteLine($"OK {cronometro.ElapsedMilliseconds} {json}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"EX {cronometro.ElapsedMilliseconds} {Descrivi(ex)}");
            }
            return true;
        }

        /// <summary>
        /// Come VneAutomaticCashDevice.PollPendingPayment (non compilabile qui: dipende da tutto Giano):
        /// fino a 5 tentativi con 1 s di pausa dopo ogni errore; dopo il quinto, CommunicationsError.
        /// </summary>
        private static object StatoComeGiano(AutomaticCashProtocol acp, string id, string operatore)
        {
            int tentativi = 0;
            string ultimoErrore = null;
            int attempt = 5;
            while (attempt-- > 0)
            {
                tentativi++;
                try
                {
                    var risposta = acp.PollPendingPayment(id, operatore);
                    return new { Tentativi = tentativi, Risposta = risposta };
                }
                catch (Exception ex)
                {
                    ultimoErrore = Descrivi(ex);
                    Thread.Sleep(1000);
                }
            }
            return new { Tentativi = tentativi, Esito = "CommunicationsError", UltimoErrore = ultimoErrore };
        }

        private static double Euro(string testo) => double.Parse(testo.Replace(',', '.'), CultureInfo.InvariantCulture);

        private static string Descrivi(Exception ex)
        {
            string dettaglio = string.Empty;
            if (ex is WebException we)
            {
                dettaglio = $"[{we.Status}";
                if (we.Response is HttpWebResponse r)
                {
                    dettaglio += $"/{(int)r.StatusCode}";
                    // Giano non la chiude mai (l'eccezione esce prima): qui la si lascia aperta come in Giano.
                }
                dettaglio += "]";
            }
            string messaggio = ex.Message.Replace("\r", " ").Replace("\n", " ");
            return $"{ex.GetType().Name}{dettaglio}: {messaggio}";
        }
#endif
    }
}
