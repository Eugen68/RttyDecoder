using System.Text;
using RttyDecoder.Core.Baudot;
using RttyDecoder.Core.DeepRtty;
using static RttyDecoder.Core.Tests.Synthetic;

namespace RttyDecoder.Core.Tests;

/// <summary>DeepRTTY Rapid / Normal / Precis: acelasi text, confirmat mai repede cu pas mai mic.</summary>
public class DeepRttyLatencyTests : IClassFixture<DeepRttyModelFixture>
{
    private readonly DeepRttyModel _model;
    public DeepRttyLatencyTests(DeepRttyModelFixture fixture) => _model = fixture.Model;

    private (string Text, double MedianLatency) Decode(short[] pcm, DeepRttyLatency latency)
    {
        var fe = new RttyFrontEnd(48000);
        var stream = new DeepRttyStream(_model.Run, DeepRttyConst.HopFor(latency));
        var rx = new BaudotCodec();
        var sb = new StringBuilder();
        var lat = new List<double>();
        const int block = 3840;
        var buf = new short[block];
        var output = new float[block / 15 + 2];
        for (int pos = 0; pos < pcm.Length;)
        {
            int n = Math.Min(block, pcm.Length - pos);
            Array.Copy(pcm, pos, buf, 0, n);
            pos += n;
            int m = fe.Process(buf, n, MarkHz + 85, false, output, 0);
            foreach (var t in stream.Push(output, m))
            {
                lat.Add((stream.Total - t.Sample) / (double)DeepRttyConst.SampleRate);
                char c = rx.Decode(t.Index);
                if (c != '\0') sb.Append(c);
            }
        }
        foreach (var t in stream.Preview())
        {
            char c = rx.Decode(t.Index);
            if (c != '\0') sb.Append(c);
        }
        lat.Sort();
        return (sb.ToString(), lat[lat.Count / 2]);
    }

    [Fact]
    public void ShorterHopConfirmsSoonerWithTheSameText()
    {
        string text = Synthetic.Text + Synthetic.Text;
        var pcm = Generate(text, new Options { SnrDb = 0, Seed = 7 });
        var normal = Decode(pcm, DeepRttyLatency.Normal);
        var rapid = Decode(pcm, DeepRttyLatency.Rapid);
        Assert.True(Cer(text, normal.Text) < 0.01, normal.Text);
        Assert.True(Cer(text, rapid.Text) < 0.01, rapid.Text);
        // masurat cu modelul din decembrie 2026: ~3,5 s / ~6,5 s
        Assert.True(rapid.MedianLatency < normal.MedianLatency * 0.75, $"{rapid.MedianLatency} vs {normal.MedianLatency}");
        Assert.True(rapid.MedianLatency < 5, rapid.MedianLatency.ToString());
        Assert.True(normal.MedianLatency < 8, normal.MedianLatency.ToString());
    }

    [Fact]
    public void TurboConfirmsInAboutASecondWithTheSameText()
    {
        string text = Synthetic.Text + Synthetic.Text;
        var pcm = Generate(text, new Options { SnrDb = 0, Seed = 7 });
        var turbo = Decode(pcm, DeepRttyLatency.Turbo);
        Assert.True(Cer(text, turbo.Text) < 0.01, turbo.Text);
        // masurat: ~1,3 s (pas 0,5 s), fata de ~3,5 s la Rapid
        Assert.True(turbo.MedianLatency < 2, turbo.MedianLatency.ToString());
        Assert.Equal(DeepRttyConst.HopFor(0.5), DeepRttyConst.HopFor(DeepRttyLatency.Turbo));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(2.0)]
    [InlineData(3.0)]
    [InlineData(4.0)]
    public void HopIsOnTheOutputFrameGrid(double seconds)
    {
        int hop = DeepRttyConst.HopFor(seconds);
        Assert.Equal(0, hop % DeepRttyConst.OutputHopLength);
        Assert.InRange(hop / (double)DeepRttyConst.SampleRate, seconds - 0.02, seconds + 0.02);
    }

    [Fact]
    public void HopIsLimitedByTheWindowOverlap()
    {
        // fereastra de 6 s: suprapunerea fara margini trebuie sa cuprinda doua caractere (~4,6 s maxim)
        Assert.Equal(DeepRttyConst.MaxHop, DeepRttyConst.HopFor(8.0));
        Assert.InRange(DeepRttyConst.MaxHop / (double)DeepRttyConst.SampleRate, 4.5, 4.7);
        Assert.True(DeepRttyConst.Window - DeepRttyConst.MaxHop - 2 * DeepRttyConst.EdgeGuard >= 2 * DeepRttyConst.CharacterSamples);
        // setarea veche "Precis" = Normal
        Assert.Equal(DeepRttyConst.HopFor(DeepRttyLatency.Normal), DeepRttyConst.HopFor(DeepRttyLatency.Precis));
    }

    [Fact]
    public void InvalidHopIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DeepRttyStream(_model.Run, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DeepRttyStream(_model.Run, DeepRttyConst.MaxHop + DeepRttyConst.OutputHopLength));
    }
}
