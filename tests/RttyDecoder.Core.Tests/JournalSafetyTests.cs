using System.Text;
using RttyDecoder.Core.Fldigi;
using RttyDecoder.Core.Logging;

namespace RttyDecoder.Core.Tests;

/// <summary>Jurnalele nu arunca niciodata: o eroare de disc nu ajunge la firul portului sau al serverului.</summary>
public class JournalSafetyTests
{
    private sealed class FullDisk : TextWriter
    {
        public int Calls;
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) { Calls++; throw new IOException("There is not enough space on the disk."); }
        public override void Write(string? value) { Calls++; throw new IOException("There is not enough space on the disk."); }
        public override void WriteLine(string? value) { Calls++; throw new IOException("There is not enough space on the disk."); }
    }

    [Fact]
    public void JurnalulCatPeDiscPlin()
    {
        var disk = new FullDisk();
        var j = new CatJournal(disk);
        j.Header("x");
        j.Exchange(DateTime.UtcNow, "TX1", null, true, null);
        j.Note("y");
        j.Dispose();
        Assert.Equal(1, disk.Calls);   // dupa prima eroare jurnalul se opreste
    }

    [Fact]
    public void JurnalulFldigiPeDiscPlin()
    {
        var j = new FldigiJournal(new FullDisk());
        j.Header("x");
        j.Exchange(new FldigiExchange(DateTime.UtcNow, "c", "main.tx", "", "-", true, false));
        j.Dispose();
    }

    [Fact]
    public void SafeTextWriterTineMinteEroarea()
    {
        var w = new SafeTextWriter(new FullDisk());
        w.WriteLine("a");
        Assert.IsType<IOException>(w.Error);
    }
}
