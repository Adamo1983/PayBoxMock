using System;

namespace Neo.Helper
{
    /// <summary>
    /// Al posto del Logger di Giano (Neo/Helper/Logger.cs), che AutomaticCashProtocol usa per le righe
    /// "ACP, ...": qui le righe vanno su stderr, solo con --log.
    /// </summary>
    internal static class Logger
    {
        public static bool Attivo { get; set; }

        public static void Log(string riga)
        {
            if (Attivo) Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss.fff} [Giano] {riga}");
        }
    }
}
