using System;
using System.IO;
using System.Text;

namespace PayBoxMock.Core.Registro;

/// <summary>
/// Scrive su file tutte le righe del traffico: un file al giorno, in append, apribile mentre viene
/// scritto. Cartella di default: %LOCALAPPDATA%\PayBoxMock\logs.
/// </summary>
public sealed class RegistroSuFile : IDisposable
{
    private readonly object _gate = new();
    private readonly string _prefisso;
    private StreamWriter? _writer;
    private DateTime _dataAperta = DateTime.MinValue;
    private RegistroTraffico? _registro;

    public RegistroSuFile(string? cartella = null, string prefisso = "payboxmock")
    {
        Cartella = string.IsNullOrWhiteSpace(cartella) ? CartellaPredefinita : cartella!;
        _prefisso = prefisso;
    }

    public static string CartellaPredefinita => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PayBoxMock", "logs");

    public string Cartella { get; }

    public string FileCorrente => Path.Combine(Cartella, $"{_prefisso}-{DateTime.Now:yyyy-MM-dd}.log");

    /// <summary>Se false le righe si scartano senza toccare il file.</summary>
    public bool Attivo { get; set; } = true;

    /// <summary>Ultimo errore di scrittura (il log su file non deve mai fermare il simulatore).</summary>
    public string? UltimoErrore { get; private set; }

    public void Aggancia(RegistroTraffico registro)
    {
        Sgancia();
        _registro = registro;
        _registro.RigaAggiunta += OnRiga;
    }

    public void Sgancia()
    {
        if (_registro != null) _registro.RigaAggiunta -= OnRiga;
        _registro = null;
    }

    private void OnRiga(object? sender, RigaTraffico riga) => Scrivi(riga.RigaFile());

    public void Scrivi(string riga)
    {
        if (!Attivo) return;
        lock (_gate)
        {
            try
            {
                var oggi = DateTime.Now.Date;
                if (_writer == null || oggi != _dataAperta)
                {
                    _writer?.Dispose();
                    Directory.CreateDirectory(Cartella);
                    var stream = new FileStream(FileCorrente, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                    _dataAperta = oggi;
                }
                _writer.WriteLine(riga);
                UltimoErrore = null;
            }
            catch (Exception ex)
            {
                UltimoErrore = ex.Message;
                _writer?.Dispose();
                _writer = null;
            }
        }
    }

    public void Dispose()
    {
        Sgancia();
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}
