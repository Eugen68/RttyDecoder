using System.Text;
using RttyDecoder.Core.Baudot;
using RttyDecoder.Core.Dsp;
using Xunit.Abstractions;
using static RttyDecoder.Core.Tests.Synthetic;

namespace RttyDecoder.Core.Tests;

/// <summary>Decodorul pe caracter intreg (ML) si votul ML + Chebyshev + Matched Filter.</summary>
public class MlCharDecoderTests
{
    private readonly ITestOutputHelper _out;

    public MlCharDecoderTests(ITestOutputHelper output) => _out = output;

    private static string DecodeMl(short[] pcm, int sampleRate = Fs, double markHz = MarkHz, bool reverse = false)
    {
        var ml = new MlCharDecoder(sampleRate, markHz, reverse);
        var rx = new BaudotCodec();
        var sb = new StringBuilder();
        ml.CharDecoded = (code, _) =>
        {
            char c = rx.Decode(code);
            if (c != '\0') sb.Append(c);
        };
        for (int pos = 0; pos < pcm.Length; pos += 3840) ml.Process(pcm.AsSpan(pos, Math.Min(3840, pcm.Length - pos)));
        return sb.ToString();
    }

    private static string Receive(RttyDecoderType decoder, short[] pcm)
    {
        using var rx = new RttyReceiver();
        rx.ApplySettings(new RttySettings { Decoder = decoder });
        var sb = new StringBuilder();
        rx.TextReceived += t => sb.Append(t);
        rx.Start();
        rx.Process48k(pcm, pcm.Length, waitForDecoder: true);
        rx.Flush();
        rx.Stop();
        return sb.ToString();
    }

    [Theory]
    [InlineData(48000)]
    [InlineData(8000)]
    public void SemnalCuratTotTextul(int sampleRate)
    {
        string text = DecodeMl(Generate(Text, new Options { SampleRate = sampleRate }), sampleRate);
        Assert.Equal(Normalize(Text), Normalize(text));
    }

    [Fact]
    public void Reverse()
    {
        string text = DecodeMl(Generate(Text, new Options { SnrDb = 10, SpaceBelow = true }), reverse: true);
        Assert.True(Cer(Text, text) < 0.01, text);
    }

    [Fact]
    public void ZgomotulNuScrieNimic()
    {
        int total = 0;
        for (int seed = 1; seed <= 3; seed++) total += DecodeMl(Noise(60, seed)).Trim().Length;
        Assert.True(total <= 2, $"{total} caractere pe 3 minute de zgomot");
    }

    /// <summary>
    /// Fading Rayleigh pe fiecare ton: ML tine ritmul caracterelor prin golurile de semnal, unde
    /// Chebyshev isi pierde ceasul de bit.
    /// </summary>
    [Theory]
    [InlineData(10.0, 0.5)]
    [InlineData(6.0, 0.3)]
    public void FadingMaiBineCaChebyshev(double snr, double fadingHz)
    {
        string text = Text + Text + Text;
        double ml = 0, ch = 0;
        for (int seed = 1; seed <= 3; seed++)
        {
            var pcm = Generate(text, new Options { SnrDb = snr, FadingHz = fadingHz, Seed = seed });
            ml += Cer(text, DecodeMl(pcm)) / 3;
            ch += Cer(text, DecodeClassic(pcm, false)) / 3;
        }
        _out.WriteLine($"SNR {snr} dB, fading {fadingHz} Hz: ML {ml:P2}, Chebyshev {ch:P2}");
        Assert.True(ml < ch, $"ML {ml:P2} >= Chebyshev {ch:P2}");
    }

    [Fact]
    public void PauzeDeTastareNuStricaTextul()
    {
        string text = Text + Text;
        var pcm = Generate(text, new Options { SnrDb = 10, TypingPauses = true, BurstPauses = true, Seed = 3 });
        double cer = Cer(text, DecodeMl(pcm));
        Assert.True(cer < 0.03, $"CER {cer:P2}");
    }

    [Theory]
    [InlineData(RttyDecoderType.ML)]
    [InlineData(RttyDecoderType.Vot)]
    public void ReceptorulScrieTextul(RttyDecoderType decoder)
    {
        string text = Receive(decoder, Generate(Text, new Options { SnrDb = 10, Seed = 2 }));
        double cer = Cer(Text, text);
        Assert.True(cer < 0.02, $"{decoder}: CER {cer:P2} ({text})");
    }

    [Theory]
    [InlineData(RttyDecoderType.ML)]
    [InlineData(RttyDecoderType.Vot)]
    public void ReceptorulTacePeZgomot(RttyDecoderType decoder)
    {
        string text = Receive(decoder, Noise(60, 5));
        Assert.True(text.Trim().Length <= 1, $"{decoder}: '{text}'");
    }

    /// <summary>Votul nu strica ce citeste ML si corecteaza unde ambele clasice citesc altceva.</summary>
    [Fact]
    public void VotulCelPutinCaML()
    {
        string text = Text + Text;
        double ml = 0, vot = 0;
        for (int seed = 1; seed <= 3; seed++)
        {
            var pcm = Generate(text, new Options { SnrDb = 8, FadingHz = 0.5, Seed = seed });
            ml += Cer(text, Receive(RttyDecoderType.ML, pcm)) / 3;
            vot += Cer(text, Receive(RttyDecoderType.Vot, pcm)) / 3;
        }
        _out.WriteLine($"ML {ml:P2}, Vot {vot:P2}");
        Assert.True(vot <= ml + 0.002, $"Vot {vot:P2} > ML {ml:P2}");
    }
}
