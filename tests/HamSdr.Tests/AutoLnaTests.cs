// Preluat din CWKey-YO9VA (testele scrise de YO9VA), relicentiat MIT de autor.
namespace HamSdr.Tests;

public class AutoLnaTests
{
    private static readonly DateTime T0 = new(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc);
    private static DateTime S(double seconds) => T0.AddSeconds(seconds);

    [Fact]
    public void Trei_suprasarcini_intr_un_minut_urca_o_treapta()
    {
        var a = new AutoLna();
        Assert.False(a.Update(S(0), 0, false, 3, 6));
        Assert.False(a.Update(S(5), 1, false, 3, 6));
        Assert.False(a.Update(S(20), 2, false, 3, 6));
        Assert.True(a.Update(S(40), 3, false, 3, 6));
        Assert.Equal(1, a.Extra);
    }

    [Fact]
    public void Suprasarcinile_rare_nu_conteaza()
    {
        var a = new AutoLna();
        a.Update(S(0), 0, false, 3, 6);
        a.Update(S(1), 1, false, 3, 6);
        a.Update(S(50), 2, false, 3, 6);
        Assert.False(a.Update(S(120), 3, false, 3, 6));   // prima a iesit din minut
        Assert.Equal(0, a.Extra);
    }

    [Fact]
    public void Suprasarcina_lunga_urca_apoi_asteapta()
    {
        var a = new AutoLna();
        a.Update(S(0), 0, false, 2, 6);
        Assert.False(a.Update(S(1), 1, true, 2, 6));
        Assert.True(a.Update(S(3.5), 1, true, 2, 6));    // peste 2 s
        Assert.Equal(1, a.Extra);
        Assert.False(a.Update(S(6), 1, true, 2, 6));     // 10 s de asteptare inainte de alta treapta
        Assert.True(a.Update(S(14), 1, true, 2, 6));
        Assert.Equal(2, a.Extra);
    }

    [Fact]
    public void Nu_peste_maxim()
    {
        var a = new AutoLna();
        a.Update(S(0), 0, false, 6, 6);
        Assert.False(a.Update(S(10), 5, true, 6, 6));
        Assert.Equal(0, a.Extra);
    }

    [Fact]
    public void Dupa_cinci_minute_de_liniste_coboara_cate_o_treapta()
    {
        var a = new AutoLna();
        a.Update(S(0), 0, false, 2, 6);
        a.Update(S(1), 3, false, 2, 6);                   // +1
        a.Update(S(20), 6, false, 2, 6);                  // +2
        Assert.Equal(2, a.Extra);
        Assert.False(a.Update(S(200), 6, false, 2, 6));
        Assert.True(a.Update(S(321), 6, false, 2, 6));    // 5 min de la ultima suprasarcina
        Assert.Equal(1, a.Extra);
        Assert.False(a.Update(S(400), 6, false, 2, 6));   // treapta urmatoare, alte 5 min
        Assert.True(a.Update(S(622), 6, false, 2, 6));
        Assert.Equal(0, a.Extra);
        Assert.False(a.Update(S(2000), 6, false, 2, 6));  // niciodata sub valoarea aleasa de mana
    }

    [Fact]
    public void Reset_revine_la_valoarea_de_mana()
    {
        var a = new AutoLna();
        a.Update(S(0), 0, false, 2, 6);
        a.Update(S(1), 3, false, 2, 6);
        Assert.Equal(1, a.Extra);
        a.Reset();
        Assert.Equal(0, a.Extra);
    }
}
