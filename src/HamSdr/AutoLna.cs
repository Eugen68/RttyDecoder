// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.
// Preluat din CWKey-YO9VA (scris de YO9VA), relicentiat MIT de autor.

namespace HamSdr;

/// <summary>
/// LNA automat pentru SDRplay: cate trepte de LNA se adauga (<see cref="Extra"/>) peste cea aleasa de mana pe banda:
/// <list type="bullet">
/// <item>in sus: <see cref="EventsToStep"/> suprasarcini in <see cref="Window"/>, sau o suprasarcina mai lunga de
/// <see cref="Persist"/>; apoi se asteapta <see cref="Hold"/> inainte de alta treapta;</item>
/// <item>in jos: nicio suprasarcina timp de <see cref="Quiet"/>, cate o treapta, pana la valoarea aleasa de mana.</item>
/// </list>
/// Nu atinge receptorul: cine o foloseste aplica LNA-ul nou cand <see cref="Update"/> intoarce adevarat.
/// </summary>
public sealed class AutoLna
{
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(60);
    public int EventsToStep { get; init; } = 3;
    public TimeSpan Persist { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan Hold { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan Quiet { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Trepte adaugate acum peste valoarea aleasa de mana (0 = niciuna).</summary>
    public int Extra { get; private set; }

    private readonly Queue<DateTime> _events = new();
    private long _lastCount = -1;
    private DateTime _lastStep = DateTime.MinValue, _lastEvent = DateTime.MinValue, _overSince = DateTime.MinValue;

    /// <summary>Se reia de la capat (LNA schimbat de mana, alta banda, receptor redeschis).</summary>
    public void Reset()
    {
        Extra = 0;
        _events.Clear();
        _lastStep = DateTime.MinValue;
        _overSince = DateTime.MinValue;
    }

    /// <param name="now">Acum (UTC).</param>
    /// <param name="overloadCount">Cate suprasarcini a semnalat receptorul pana acum (creste mereu).</param>
    /// <param name="overloadedNow">Receptorul e in suprasarcina acum.</param>
    /// <param name="baseLna">LNA ales de mana pentru banda.</param>
    /// <param name="maxLna">Cel mai mare LNA posibil pe acest receptor si frecventa.</param>
    /// <returns>Adevarat daca <see cref="Extra"/> s-a schimbat.</returns>
    public bool Update(DateTime now, long overloadCount, bool overloadedNow, int baseLna, int maxLna)
    {
        if (_lastCount < 0 || overloadCount < _lastCount) _lastCount = overloadCount;   // primul apel sau contor resetat
        for (long i = _lastCount; i < overloadCount; i++) _events.Enqueue(now);
        if (overloadCount > _lastCount) _lastEvent = now;
        _lastCount = overloadCount;
        while (_events.Count > 0 && now - _events.Peek() > Window) _events.Dequeue();

        if (overloadedNow) { if (_overSince == DateTime.MinValue) _overSince = now; _lastEvent = now; }
        else _overSince = DateTime.MinValue;

        // nu peste maxim (si daca maximul a scazut, de exemplu pe alta banda)
        int room = Math.Max(0, maxLna - baseLna);
        if (Extra > room) { Extra = room; _lastStep = now; return true; }

        bool tooMuch = _events.Count >= EventsToStep || (_overSince != DateTime.MinValue && now - _overSince >= Persist);
        if (tooMuch && Extra < room && now - _lastStep >= Hold)
        {
            Extra++;
            _lastStep = now;
            _events.Clear();
            _overSince = DateTime.MinValue;
            return true;
        }
        if (Extra > 0 && !overloadedNow && now - _lastEvent >= Quiet && now - _lastStep >= Quiet)
        {
            Extra--;
            _lastStep = now;
            return true;
        }
        return false;
    }
}
