using System;
using System.Windows.Forms;

namespace PayBoxMock;

internal static class Program
{
    /// <summary>
    /// Argomenti (facoltativi):
    ///   --prefisso &lt;prefisso&gt;   ascolta su questo prefisso invece di quello delle impostazioni
    ///   --non-avviare           non mettere in ascolto il server all'apertura
    /// </summary>
    [STAThread]
    private static void Main(string[] args)
    {
        string? prefisso = null;
        bool? avvia = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--prefisso" && i + 1 < args.Length)
                prefisso = args[++i];
            else if (args[i] == "--non-avviare")
                avvia = false;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(prefisso, avvia));
    }
}
