using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>
/// Textul unei statii din lista skimmer-ului, cu evidentieri: rapoartele (599, 5NN, 579...) galben ingrosat,
/// indicativul statiei verde, indicativul propriu alb pe rosu (te cheama cineva).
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
    public enum Kind { Plain, Report, Call, MyCall }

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
                : SkimmerRow.IsReport(word) ? Kind.Report : Kind.Plain;
            if (kind == Kind.Plain) continue;
            if (start > plain) yield return (text[plain..start], Kind.Plain);
            yield return (text[start..i], kind);
            plain = i;
        }
        if (plain < text.Length) yield return (text[plain..], Kind.Plain);
    }

    private void Rebuild()
    {
        Inlines.Clear();
        foreach (var (part, kind) in Split(Source ?? "", Call ?? "", MyCall ?? ""))
        {
            var run = new Run(part);
            switch (kind)
            {
                case Kind.Report: run.Foreground = ReportBrush; run.FontWeight = FontWeights.Bold; break;
                case Kind.Call: run.Foreground = CallBrush; run.FontWeight = FontWeights.Bold; break;
                case Kind.MyCall: run.Foreground = Brushes.White; run.Background = MyCallBack; run.FontWeight = FontWeights.Bold; break;
            }
            Inlines.Add(run);
        }
    }

    private static readonly Brush ReportBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x66)));
    private static readonly Brush CallBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x69, 0xF0, 0xAE)));
    private static readonly Brush MyCallBack = Freeze(new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28)));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }
}
