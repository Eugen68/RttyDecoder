using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RttyDecoder.Core.Skimmer;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Textul unei statii din lista skimmer-ului, cu evidentieri: rapoartele (599, 5NN, 579...) galben ingrosat,
/// indicativul statiei verde, indicativul propriu alb pe rosu (te cheama cineva), unul care seamana cu el (YO9UA,
/// YO9VAE in loc de YO9VA: DX-ul la limita) negru pe portocaliu. Aparitiile noi ale lor clipesc de 3 ori.
/// </summary>
public sealed class SkimmerTextBlock : TextBlock
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(string), typeof(SkimmerTextBlock), new PropertyMetadata("", (d, _) => ((SkimmerTextBlock)d).Rebuild()));

    public static readonly DependencyProperty CallProperty = DependencyProperty.Register(
        nameof(Call), typeof(string), typeof(SkimmerTextBlock), new PropertyMetadata("", (d, _) => ((SkimmerTextBlock)d).Rebuild()));

    public static readonly DependencyProperty MyCallProperty = DependencyProperty.Register(
        nameof(MyCall), typeof(string), typeof(SkimmerTextBlock), new PropertyMetadata("", (d, _) => ((SkimmerTextBlock)d).Rebuild()));

    /// <summary>Textul decodat (un rand).</summary>
    public string Source { get => (string)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>Indicativul statiei.</summary>
    public string Call { get => (string)GetValue(CallProperty); set => SetValue(CallProperty, value); }

    /// <summary>Indicativul propriu.</summary>
    public string MyCall { get => (string)GetValue(MyCallProperty); set => SetValue(MyCallProperty, value); }

    public SkimmerTextBlock() { TextTrimming = TextTrimming.None; TextWrapping = TextWrapping.NoWrap; }

    /// <summary>Felul unui cuvant din text.</summary>
    public enum Kind { Plain, Report, Call, MyCall, NearMyCall }

    /// <summary>Bucatile textului cu felul lor (spatiile raman in bucatile simple).</summary>
    public static IEnumerable<(string Text, Kind Kind)> Split(string text, string call, string myCall)
    {
        int i = 0, plain = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i])) { i++; continue; }
            int start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i])) i++;
            string word = text[start..i].ToUpperInvariant();
            var kind = myCall.Length > 0 && word == myCall.ToUpperInvariant() ? Kind.MyCall
                : call.Length > 0 && word == call.ToUpperInvariant() ? Kind.Call
                : SkimmerRow.IsReport(word) ? Kind.Report
                : CallLikeness.Near(word, myCall) ? Kind.NearMyCall : Kind.Plain;
            if (kind == Kind.Plain) continue;
            if (start > plain) yield return (text[plain..start], Kind.Plain);
            yield return (text[start..i], kind);
            plain = i;
        }
        if (plain < text.Length) yield return (text[plain..], Kind.Plain);
    }

    // cate aparitii ale indicativului propriu (exact sau asemanator) erau in text la ultima refacere, pe randul cui:
    // doar cele de dupa ele clipesc (textul creste mereu la coada; un rand nou / reciclat nu clipeste ce avea deja)
    private int _mine;
    private string _mineCall = "";

    private void Rebuild()
    {
        Inlines.Clear();
        var parts = Split(Source ?? "", Call ?? "", MyCall ?? "").ToList();
        int total = parts.Count(p => p.Kind is Kind.MyCall or Kind.NearMyCall);
        int blinkFrom = Call == _mineCall && total > _mine ? _mine : total;
        _mine = total;
        _mineCall = Call ?? "";
        int index = 0;
        foreach (var (part, kind) in parts)
        {
            var run = new Run(part);
            switch (kind)
            {
                case Kind.Report: run.Foreground = ReportBrush; run.FontWeight = FontWeights.Bold; break;
                case Kind.Call: run.Foreground = CallBrush; run.FontWeight = FontWeights.Bold; break;
                case Kind.MyCall:
                case Kind.NearMyCall:
                    run.Foreground = kind == Kind.MyCall ? Brushes.White : Brushes.Black;
                    run.FontWeight = FontWeights.Bold;
                    var back = kind == Kind.MyCall ? MyCallColor : NearMyCallColor;
                    if (index++ >= blinkFrom) run.Background = Blink(back);
                    else run.Background = kind == Kind.MyCall ? MyCallBack : NearMyCallBack;
                    break;
            }
            Inlines.Add(run);
        }
    }

    /// <summary>Fundal care clipeste de 3 ori (stins - aprins), apoi ramane aprins.</summary>
    private static Brush Blink(Color color)
    {
        var brush = new SolidColorBrush(color);
        var anim = new ColorAnimation(Color.FromArgb(0x20, color.R, color.G, color.B), TimeSpan.FromMilliseconds(220))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(3),
            FillBehavior = FillBehavior.Stop,
        };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
        return brush;
    }

    private static readonly Brush ReportBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x66)));
    private static readonly Brush CallBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x69, 0xF0, 0xAE)));
    private static readonly Color MyCallColor = Color.FromRgb(0xC6, 0x28, 0x28);
    private static readonly Color NearMyCallColor = Color.FromRgb(0xFF, 0x98, 0x00);
    private static readonly Brush MyCallBack = Freeze(new SolidColorBrush(MyCallColor));
    private static readonly Brush NearMyCallBack = Freeze(new SolidColorBrush(NearMyCallColor));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }
}
