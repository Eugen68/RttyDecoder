using System.Text;

namespace RttyDecoder.Core.Logging;

/// <summary>
/// Scriitorul jurnalelor: o eroare de disc (plin, fisier blocat, stick scos) nu ajunge la cine scrie in jurnal -
/// de obicei firul unui port sau al unui server, unde ar opri emulatorul/serverul sau ar inchide programul. La
/// prima eroare jurnalul se opreste (<see cref="Error"/>); restul programului merge mai departe.
/// </summary>
public sealed class SafeTextWriter : TextWriter
{
    private readonly TextWriter _inner;
    private volatile bool _failed;

    public SafeTextWriter(TextWriter inner) => _inner = inner;

    public static TextWriter Wrap(TextWriter writer) => writer as SafeTextWriter ?? new SafeTextWriter(writer);

    public override Encoding Encoding => _inner.Encoding;

    /// <summary>Prima eroare de scriere (null = nicio eroare).</summary>
    public Exception? Error { get; private set; }

    private void Try(Action write)
    {
        if (_failed) return;
        try
        {
            write();
        }
        catch (Exception e)
        {
            Error = e;
            _failed = true;
        }
    }

    public override void Write(char value) => Try(() => _inner.Write(value));
    public override void Write(string? value) => Try(() => _inner.Write(value));
    public override void WriteLine(string? value) => Try(() => _inner.WriteLine(value));
    public override void WriteLine() => Try(() => _inner.WriteLine());
    public override void Flush() => Try(_inner.Flush);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _inner.Dispose(); } catch { /* disc plin: ce n-a ajuns pe disc se pierde */ }
        }
        base.Dispose(disposing);
    }
}
