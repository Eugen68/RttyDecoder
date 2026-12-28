// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.
// Preluat din CWKey-YO9VA (partea HPSDR / TRX-duo scrisa de YO9VA), relicentiat MIT de autor.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace HamSdr;

/// <summary>Un receptor HPSDR care a raspuns la cautare, cu protocolul in care a raspuns (1 sau 2).</summary>
public sealed record HpsdrDevice(IPAddress Address, string Mac, int CodeVersion, int BoardId, string Kind, bool Busy, int Protocol = 1)
{
    /// <summary>"TRX-duo / Red Pitaya 192.168.1.100", "Hermes 192.168.1.20 (P2)"...</summary>
    public string Name => Protocol == 2 ? $"{Kind} {Address} (P2)" : $"{Kind} {Address}";
}

/// <summary>
/// IQ de la un receptor HPSDR prin retea: TRX-duo si Red Pitaya cu aplicatiile lui Pavel Demin / fventuri
/// ("SDR receiver compatible with HPSDR"), dar si alte placi openHPSDR. Doar receptie: un receptor (RX1, ADC 1) la 48,
/// 96, 192 sau 384 kHz, acordat de program ca RSP-ul; bitul MOX / PTT nu se aprinde niciodata.
/// <para>
/// Protocolul 1 ("Metis"): UDP pe portul 1024. Cautarea (EF FE 02), setarile in pachete EP2 (EF FE 01 02, doua blocuri de
/// 512 octeti cu C0...C4), pornirea IQ (EF FE 04 01), apoi vin pachetele EP6 (EF FE 01 06, doua blocuri de 512 octeti cu
/// cate 63 de esantioane I/Q pe 24 de biti). Setarile se repeta la 50 ms.
/// </para>
/// <para>
/// Protocolul 2 (openHPSDR "nou", aplicatia "SDR receiver compatible with HPSDR Protocol 2" a TRX-duo): cautarea pe 1024
/// (60 de octeti, octetul 4 = 2), pachetul general pe 1024, DDC (pornire si rata) pe 1025, prioritate mare (pornire si
/// frecventa ca cuvant de faza la 122,88 MHz) pe 1027; IQ-ul vine de pe portul 1035, cate 238 de esantioane pe 24 de
/// biti. Receptorul se opreste dupa 1 s fara comenzi: se repeta la 50 ms. Se foloseste protocolul in care raspunde.
/// </para>
/// </summary>
public sealed class HpsdrIqSource : ITunableIqSource
{
    public const int Port = 1024;
    /// <summary>Perechi I/Q intr-un bloc de 512 octeti cu un singur receptor (8 octeti: I 24 biti, Q 24 biti, microfon 16 biti).</summary>
    public const int SamplesPerFrame = 63;
    /// <summary>Fara IQ de atata timp se trimite din nou pornirea (aplicatia de pe placa poate fi fost repornita).</summary>
    public const int RestartAfterMs = 2000;
    /// <summary>Protocolul 2: porturile placii (comenzi generale, DDC, prioritate mare, IQ-ul DDC 0).</summary>
    public const int P2General = 1024, P2Ddc = 1025, P2HighPriority = 1027, P2Iq0 = 1035;
    /// <summary>Protocolul 2: frecventa se da ca cuvant de faza pentru un ceas de 122,88 MHz.</summary>
    public const double P2Clock = 122_880_000;

    private int _protocol = 1;
    private readonly string _host;
    private readonly int _rateCode;
    private readonly object _sendLock = new();
    private Socket? _sock;
    private IPEndPoint? _dev;
    private Thread? _rx;
    private volatile bool _stop;
    private uint _txSeq;
    private long _center;
    private long _p2Slow;
    private readonly float[] _buf = new float[2 * 256];
    private long _overloads;
    private volatile bool _overloaded;

    /// <param name="rate">Rata dorita (se ia cea mai apropiata dintre 48, 96, 192 si 384 kHz).</param>
    /// <param name="centerHz">Centrul benzii IQ (Hz).</param>
    /// <param name="host">Adresa placii; gol = se cauta in retea.</param>
    /// <param name="preferredProtocol">0 = cel in care raspunde placa, 1 sau 2 (alege si aplicatia pornita pe TRX-duo).</param>
    public HpsdrIqSource(int rate, long centerHz, string host = "", int preferredProtocol = 0)
    {
        _rateCode = RateCode(rate);
        _center = centerHz;
        _host = (host ?? "").Trim();
        PreferredProtocol = preferredProtocol is 1 or 2 ? preferredProtocol : 0;
    }

    public event Action<float[], int, int>? Iq;
    public event Action<string>? Log;

    /// <summary>Protocolul dorit: 0 = cel in care raspunde placa, 1 sau 2.</summary>
    public int PreferredProtocol { get; }

    /// <summary>Protocolul folosit (1 sau 2) dupa <see cref="Start"/>.</summary>
    public int Protocol => _protocol;

    public string Name { get; private set; } = "HPSDR";

    /// <summary>48, 96, 192 sau 384 kHz; in protocolul 2 cel mult 192 kHz (aplicatia TRX-duo nu merge mai sus).</summary>
    public int SampleRate => 48000 << (_protocol == 2 ? Math.Min(_rateCode, 2) : _rateCode);

    public long CenterHz => Interlocked.Read(ref _center);

    /// <summary>Placa gasita (null inainte de <see cref="Start"/>).</summary>
    public HpsdrDevice? Device { get; private set; }

    /// <summary>Pachete IQ pierdute (numere de secventa sarite).</summary>
    public long Lost { get; private set; }

    /// <summary>De cate ori a semnalat placa convertorul saturat.</summary>
    public long Overloads => Interlocked.Read(ref _overloads);

    /// <summary>Convertorul saturat in ultimul pachet.</summary>
    public bool Overloaded => _overloaded;

    // ------------------------------------------------------------------ protocolul (pur, verificat in teste)

    /// <summary>48 kHz -> 0, 96 -> 1, 192 -> 2, 384 -> 3 (cea mai apropiata, niciodata peste 384 kHz).</summary>
    public static int RateCode(int rate) => rate >= 288000 ? 3 : rate >= 144000 ? 2 : rate >= 72000 ? 1 : 0;

    /// <summary>Configurarea (C0 = 0): rata, un receptor, duplex. Niciodata MOX.</summary>
    public static byte[] ConfigWord(int rateCode) => [0x00, (byte)(rateCode & 3), 0x00, 0x00, 0x04];

    /// <summary>Frecventa RX1 in Hz (C0 = 0x04). Niciodata MOX.</summary>
    public static byte[] Rx1FreqWord(long hz)
    {
        uint f = (uint)Math.Clamp(hz, 0, uint.MaxValue);
        return [0x04, (byte)(f >> 24), (byte)(f >> 16), (byte)(f >> 8), (byte)f];
    }

    /// <summary>Pachet EP2 (1032 octeti) cu doua cuvinte de comanda; esantioanele audio / TX raman zero.</summary>
    public static byte[] Ep2Packet(uint seq, byte[] cc1, byte[] cc2)
    {
        var p = new byte[1032];
        p[0] = 0xEF; p[1] = 0xFE; p[2] = 0x01; p[3] = 0x02;
        p[4] = (byte)(seq >> 24); p[5] = (byte)(seq >> 16); p[6] = (byte)(seq >> 8); p[7] = (byte)seq;
        for (int f = 0; f < 2; f++)
        {
            int o = 8 + 512 * f;
            p[o] = p[o + 1] = p[o + 2] = 0x7F;
            var cc = f == 0 ? cc1 : cc2;
            for (int k = 0; k < 5; k++) p[o + 3 + k] = cc[k];
            p[o + 3] &= 0xFE;   // MOX mereu stins: programul nu emite niciodata prin SDR
        }
        return p;
    }

    /// <summary>Cautarea (EF FE 02 si 60 de zerouri).</summary>
    public static byte[] DiscoveryPacket()
    {
        var p = new byte[63];
        p[0] = 0xEF; p[1] = 0xFE; p[2] = 0x02;
        return p;
    }

    /// <summary>Pornirea (EF FE 04 01: doar IQ) si oprirea (EF FE 04 00).</summary>
    public static byte[] StartStopPacket(bool start)
    {
        var p = new byte[64];
        p[0] = 0xEF; p[1] = 0xFE; p[2] = 0x04; p[3] = (byte)(start ? 0x01 : 0x00);
        return p;
    }

    /// <summary>Raspunsul la cautare (EF FE 02 libera / 03 ocupata, MAC, versiunea, tipul placii); null daca nu e.</summary>
    public static HpsdrDevice? ParseDiscovery(ReadOnlySpan<byte> d, IPAddress from)
    {
        if (d.Length < 11 || d[0] != 0xEF || d[1] != 0xFE || (d[2] != 0x02 && d[2] != 0x03)) return null;
        string mac = string.Join(":", d.Slice(3, 6).ToArray().Select(b => b.ToString("X2")));
        int board = d[10];
        string kind = board switch { 0 => "Metis", 1 => "Hermes", 2 => "Griffin", 4 => "Angelia", 5 => "Orion", 6 => "Hermes Lite", 10 => "Orion II", _ => $"HPSDR ({board})" };
        // aplicatiile lui Pavel Demin pentru Red Pitaya / TRX-duo se prezinta ca Hermes, cu "R_PITAYA" dupa
        if (d.Length >= 19 && Encoding.ASCII.GetString(d.Slice(11, 8)) == "R_PITAYA") kind = "TRX-duo / Red Pitaya";
        return new HpsdrDevice(from, mac, d[9], board, kind, d[2] == 0x03);
    }

    /// <summary>
    /// Un pachet EP6 cu un receptor: 126 de perechi I/Q in <paramref name="dest"/> (I, Q intercalate, +-1). Q se
    /// inverseaza: cu I + jQ cum vin, frecventele ar iesi in oglinda. Intoarce perechile scrise (0 daca pachetul nu e IQ)
    /// si, in <paramref name="overload"/>, daca convertorul era saturat.
    /// </summary>
    public static int ParseEp6(ReadOnlySpan<byte> d, Span<float> dest, out uint seq, out bool overload)
    {
        seq = 0; overload = false;
        if (d.Length < 1032 || d[0] != 0xEF || d[1] != 0xFE || d[2] != 0x01 || d[3] != 0x06) return 0;
        seq = (uint)(d[4] << 24 | d[5] << 16 | d[6] << 8 | d[7]);
        const float k = 1f / 8388608f;
        int n = 0;
        for (int f = 0; f < 2; f++)
        {
            var fr = d.Slice(8 + 512 * f, 512);
            if (fr[0] != 0x7F || fr[1] != 0x7F || fr[2] != 0x7F) continue;
            if ((fr[3] & 0xF8) == 0x00 && (fr[4] & 0x01) != 0) overload = true;   // C0 = 0: C1 bitul 0 = ADC saturat
            for (int s = 0; s < SamplesPerFrame; s++)
            {
                int o = 8 + 8 * s;
                int i = (fr[o] << 24 | fr[o + 1] << 16 | fr[o + 2] << 8) >> 8;
                int q = (fr[o + 3] << 24 | fr[o + 4] << 16 | fr[o + 5] << 8) >> 8;
                dest[2 * n] = i * k;
                dest[2 * n + 1] = -q * k;
                n++;
            }
        }
        return n;
    }

    // ------------------------------------------------------------------ protocolul 2

    /// <summary>Cautarea in protocolul 2: 60 de octeti, octetul 4 = 2 (nu incepe cu EF FE).</summary>
    public static byte[] DiscoveryPacket2() { var p = new byte[60]; p[4] = 0x02; return p; }

    /// <summary>Raspunsul la cautare in protocolul 2 (60 de octeti: octetul 4 = 2 libera / 3 ocupata, MAC 5-10, placa 11, versiunea 13).</summary>
    public static HpsdrDevice? ParseDiscovery2(ReadOnlySpan<byte> d, IPAddress from)
    {
        if (d.Length < 60 || d[0] != 0 || d[1] != 0 || d[2] != 0 || d[3] != 0 || (d[4] != 0x02 && d[4] != 0x03)) return null;
        string mac = string.Join(":", d.Slice(5, 6).ToArray().Select(b => b.ToString("X2")));
        int board = d[11];
        string kind = board switch { 0 => "Atlas", 1 => "Hermes", 2 => "Hermes II", 3 => "Angelia", 4 => "Orion", 5 => "Orion II", 6 => "Hermes Lite", 10 => "Saturn", _ => $"HPSDR ({board})" };
        // TRX-duo cu aplicatia lui fventuri se prezinta ca Angelia; placile Red Pitaya au MAC-ul 00:26:32
        if (mac.StartsWith("00:26:32", StringComparison.Ordinal)) kind = "TRX-duo / Red Pitaya";
        return new HpsdrDevice(from, mac, d[13], board, kind, d[4] == 0x03, 2);
    }

    /// <summary>Pachetul general (60 de octeti, octetul 4 = 0): deschide sesiunea; panorama larga oprita.</summary>
    public static byte[] General2() => new byte[60];

    /// <summary>DDC (1444 de octeti pe 1025): doar DDC 0, de la ADC 0, la rata data, 24 de biti.</summary>
    public static byte[] Ddc2(int rate)
    {
        var p = new byte[1444];
        p[4] = 2;                                    // convertoarele placii
        p[7] = 0x01;                                 // DDC-uri active: doar DDC 0
        int khz = rate / 1000;
        p[17] = 0; p[18] = (byte)(khz >> 8); p[19] = (byte)khz; p[22] = 24;
        return p;
    }

    /// <summary>Prioritate mare (1444 de octeti pe 1027): pornirea (octetul 4 bitul 0) si frecventa DDC 0 ca cuvant de faza. Niciodata PTT.</summary>
    public static byte[] HighPriority2(bool run, long hz)
    {
        var p = new byte[1444];
        p[4] = (byte)(run ? 0x01 : 0x00);            // bitul 1 (PTT) mereu stins
        uint pw = (uint)Math.Clamp(Math.Round(Math.Max(0, hz) * 4294967296.0 / P2Clock), 0, uint.MaxValue);
        p[9] = (byte)(pw >> 24); p[10] = (byte)(pw >> 16); p[11] = (byte)(pw >> 8); p[12] = (byte)pw;
        return p;
    }

    /// <summary>
    /// IQ-ul protocolului 2 (de pe portul 1035): numarul de secventa, 8 octeti de timp, bitii pe esantion, numarul de
    /// esantioane, apoi I si Q pe 24 de biti. Ca in protocolul 1 spectrul vine rasturnat: Q se inverseaza.
    /// </summary>
    public static int ParseIq2(ReadOnlySpan<byte> d, Span<float> dest, out uint seq)
    {
        seq = 0;
        if (d.Length < 16) return 0;
        seq = (uint)(d[0] << 24 | d[1] << 16 | d[2] << 8 | d[3]);
        int bits = d[12] << 8 | d[13], n = d[14] << 8 | d[15];
        if (bits != 24 || n <= 0 || d.Length < 16 + 6 * n || dest.Length < 2 * n) return 0;
        const float k = 1f / 8388608f;
        for (int s = 0; s < n; s++)
        {
            int o = 16 + 6 * s;
            int i = (d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8) >> 8;
            int q = (d[o + 3] << 24 | d[o + 4] << 16 | d[o + 5] << 8) >> 8;
            dest[2 * s] = i * k;
            dest[2 * s + 1] = -q * k;
        }
        return n;
    }

    // ------------------------------------------------------------------ reteaua

    /// <summary>
    /// Cauta receptoarele HPSDR: la adresa data, sau prin broadcast pe fiecare placa de retea (si pe un cablu direct
    /// PC - TRX-duo, care nu e reteaua "principala" a PC-ului). In ambele protocoale.
    /// </summary>
    public static List<HpsdrDevice> Discover(string host = "", int timeoutMs = 800)
    {
        var found = new List<HpsdrDevice>();
        var targets = new List<(IPAddress Local, IPEndPoint To)>();
        host = (host ?? "").Trim();
        if (host.Length > 0)
        {
            var a = IPAddress.TryParse(host, out var ip) ? ip : Dns.GetHostAddresses(host).First(x => x.AddressFamily == AddressFamily.InterNetwork);
            targets.Add((IPAddress.Any, new IPEndPoint(a, Port)));
        }
        else
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                    byte[] ip = ua.Address.GetAddressBytes(), m = ua.IPv4Mask.GetAddressBytes();
                    if (ip[0] == 169 && ip[1] == 254 && ni.NetworkInterfaceType != NetworkInterfaceType.Ethernet) continue;
                    var bc = new byte[4];
                    for (int i = 0; i < 4; i++) bc[i] = (byte)(ip[i] | ~m[i]);
                    targets.Add((ua.Address, new IPEndPoint(new IPAddress(bc), Port)));
                }
            }
        }
        var socks = new List<Socket>();
        try
        {
            foreach (var (local, to) in targets)
            {
                try
                {
                    var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
                    s.Bind(new IPEndPoint(local, 0));
                    s.SendTo(DiscoveryPacket(), to);
                    s.SendTo(DiscoveryPacket2(), to);   // acelasi port 1024: raspunde cine vorbeste protocolul 2
                    socks.Add(s);
                }
                catch (SocketException) { }
            }
            long until = Environment.TickCount64 + timeoutMs;
            var buf = new byte[2048];
            while (socks.Count > 0 && Environment.TickCount64 < until)
            {
                var ready = new List<Socket>(socks);
                Socket.Select(ready, null, null, (int)Math.Max(1000, (until - Environment.TickCount64) * 1000));
                foreach (var s in ready)
                {
                    EndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                    int n;
                    try { n = s.ReceiveFrom(buf, ref ep); } catch (SocketException) { continue; }
                    var from = ((IPEndPoint)ep).Address;
                    if ((ParseDiscovery(buf.AsSpan(0, n), from) ?? ParseDiscovery2(buf.AsSpan(0, n), from)) is { } d
                        && !found.Exists(x => x.Address.Equals(d.Address)))
                        found.Add(d);
                }
            }
        }
        finally { foreach (var s in socks) s.Dispose(); }
        return found;
    }

    /// <summary>Aplicatia TRX-duo (red-pitaya-notes, placa de 125 MHz) care vorbeste HPSDR protocolul 1, doar receptie.</summary>
    public const string TrxDuoApp = "sdr_receiver_hpsdr_125M";
    /// <summary>Aceeasi pentru protocolul 2 (8 DDC, 48/96/192 kHz).</summary>
    public const string TrxDuoApp2 = "sdr_receiver_hpsdr2_125M";
    private static readonly Dictionary<string, long> AppTried = new();

    /// <summary>
    /// TRX-duo raspunde in HPSDR doar cu aplicatia potrivita pornita, care se alege din pagina lui web: fiecare intrare
    /// din meniu e o adresa (http://adresa/sdr_receiver_hpsdr_125M/) si deschiderea ei o porneste. Daca la adresa data
    /// nu raspunde nimeni, se porneste asa si se asteapta raspunsul (cel mult 15 s). Cel mult o data pe minut pe adresa,
    /// ca reconectarile sa nu o reporneasca mereu.
    /// </summary>
    private List<HpsdrDevice> StartTrxDuoApp()
    {
        var none = new List<HpsdrDevice>();
        if (_host.Length == 0) return none;
        long now = Environment.TickCount64;
        lock (AppTried)
        {
            if (AppTried.TryGetValue(_host, out long last) && now - last < 60000) return none;
            AppTried[_host] = now;
        }
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var r = http.GetAsync($"http://{_host}/{(PreferredProtocol == 2 ? TrxDuoApp2 : TrxDuoApp)}/").GetAwaiter().GetResult();
            if (!r.IsSuccessStatusCode) { Say($"{_host}: pagina aplicatiei HPSDR raspunde {(int)r.StatusCode}"); return none; }
        }
        catch (Exception ex)
        {
            Say($"{_host}: pagina web nu raspunde ({ex.Message})");
            return none;
        }
        string app = PreferredProtocol == 2 ? "SDR receiver compatible with HPSDR Protocol 2" : "SDR receiver compatible with HPSDR";
        Say($"{_host}: am pornit aplicatia \"{app}\" a TRX-duo");
        for (int i = 0; i < 15; i++)
        {
            Thread.Sleep(1000);
            var l = Discover(_host);
            if (l.Count > 0) return l;
        }
        return none;
    }

    public void Start()
    {
        if (_sock != null) return;
        var all = Discover(_host);
        var list = all;
        // un protocol ales, iar TRX-duo raspunde in celalalt: se porneste aplicatia potrivita. Dar dupa o aplicatie de
        // protocol 2 firmware-ul TRX-duo nu mai incarca alta aplicatie pana la repornire (transferul DMA s-ar bloca):
        // din 2 in 1 nu se trece, se ramane pe 2 si se spune
        if (PreferredProtocol is 1 or 2) list = all.FindAll(d => d.Protocol == PreferredProtocol);
        bool p2Running = all.Exists(d => d.Protocol == 2);
        if (list.Count == 0 && !(PreferredProtocol == 1 && p2Running)) list = StartTrxDuoApp();
        if (PreferredProtocol is 1 or 2 && list.Count > 0) list = list.FindAll(d => d.Protocol == PreferredProtocol);
        if (list.Count == 0 && all.Count > 0)
        {
            list = all;
            if (PreferredProtocol == 1 && p2Running)
                Say("TRX-duo are pornita aplicatia de protocol 2: pentru protocolul 1 trebuie oprit si pornit (firmware-ul lui nu " +
                    "schimba aplicatia dupa protocolul 2). Pana atunci se foloseste protocolul 2");
        }
        var dev = list.Find(d => !d.Busy) ?? (list.Count > 0 ? list[0] : null);
        if (dev == null)
            throw new InvalidOperationException(_host.Length > 0
                ? $"niciun receptor HPSDR nu raspunde la {_host}: pe TRX-duo porneste aplicatia \"SDR receiver compatible with HPSDR\""
                : "niciun receptor HPSDR gasit in retea: pe TRX-duo porneste aplicatia \"SDR receiver compatible with HPSDR\", " +
                  "sau scrie adresa lui in Setari > SDR si programul o porneste singur");
        if (dev.Busy) Say($"{dev.Name} e ocupat de alt program: incerc oricum");
        Device = dev;
        Name = dev.Name;
        _protocol = dev.Protocol;
        _dev = new IPEndPoint(dev.Address, Port);
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 4 << 20, ReceiveTimeout = 100 };
        s.Bind(new IPEndPoint(IPAddress.Any, 0));
        _sock = s;
        _stop = false;
        SendSettings();
        SendSettings();
        if (_protocol == 1) Send(StartStopPacket(true));
        _rx = new Thread(Receive) { IsBackground = true, Name = "HPSDR IQ", Priority = ThreadPriority.AboveNormal };
        _rx.Start();
        Say($"HPSDR: {dev.Name}, MAC {dev.Mac}, versiunea {dev.CodeVersion}, protocolul {_protocol}, IQ la {SampleRate / 1000} kHz");
        if (_protocol == 2 && _rateCode > 2) Say("HPSDR protocolul 2: cel mult 192 kHz");
    }

    public void Tune(long hz)
    {
        if (hz <= 0) return;
        Interlocked.Exchange(ref _center, hz);
        if (_sock != null) SendSettings();
    }

    private void SendSettings()
    {
        if (_protocol == 1) { Send(Ep2Packet(_txSeq++, ConfigWord(_rateCode), Rx1FreqWord(CenterHz))); return; }
        // protocolul 2: frecventa si pornirea la fiecare tur; restul (sesiunea, DDC) la jumatate de secunda. Un pachet
        // gol spre portul 1035 deschide firewall-ul Windows pentru IQ-ul care vine de acolo (raspuns la cine i-a scris)
        long now = Environment.TickCount64;
        if (now - _p2Slow >= 500)
        {
            _p2Slow = now;
            Send(General2(), P2General);
            Send(Ddc2(SampleRate), P2Ddc);
            Send(new byte[4], P2Iq0);
        }
        Send(HighPriority2(true, CenterHz), P2HighPriority);
    }

    private void Send(byte[] p, int port = 0)
    {
        lock (_sendLock)
        {
            var s = _sock; var to = _dev;
            if (s == null || to == null) return;
            try { s.SendTo(p, port == 0 ? to : new IPEndPoint(to.Address, port)); } catch (Exception) { }
        }
    }

    private void Receive()
    {
        var buf = new byte[2048];
        long lastSettings = Environment.TickCount64, lastIq = Environment.TickCount64, lastLostSay = 0, lostSaid = 0, lastOvlSay = 0, ovlSaid = 0;
        uint? last = null;
        while (!_stop)
        {
            var s = _sock;
            if (s == null) break;
            int n = 0;
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            try { n = s.ReceiveFrom(buf, ref from); }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut) { }
            catch (Exception) { if (_stop) break; }
            long now = Environment.TickCount64;
            // setarile (centrul, rata) la 50 ms: o repornire a placii le preia
            if (now - lastSettings >= 50) { lastSettings = now; SendSettings(); }
            if (now - lastIq > RestartAfterMs)
            {
                lastIq = now; last = null;
                if (_protocol == 1) Send(StartStopPacket(true)); else { _p2Slow = 0; SendSettings(); }
            }
            if (n <= 0) continue;
            int pairs; uint seq; bool ovl = false;
            if (_protocol == 1) pairs = ParseEp6(buf.AsSpan(0, n), _buf, out seq, out ovl);
            else if (from is IPEndPoint fe && fe.Port == P2Iq0) pairs = ParseIq2(buf.AsSpan(0, n), _buf, out seq);
            else continue;   // starea (1025) si altele: nu trebuie
            if (pairs == 0) continue;
            lastIq = now;
            if (last is uint l && seq != l + 1) Lost += Math.Max(1, (long)(seq - l - 1));
            last = seq;
            _overloaded = ovl;
            if (ovl) Interlocked.Increment(ref _overloads);
            if (Lost != lostSaid && now - lastLostSay > 10_000)
            {
                Say($"HPSDR: {Lost - lostSaid} pachete IQ pierdute (reteaua sau PC-ul nu tin pasul)");
                lostSaid = Lost; lastLostSay = now;
            }
            if (Overloads != ovlSaid && now - lastOvlSay > 10_000)
            {
                Say($"HPSDR: convertor saturat ({Overloads - ovlSaid} ori): semnal prea tare, pune un atenuator");
                ovlSaid = Overloads; lastOvlSay = now;
            }
            try { Iq?.Invoke(_buf, pairs, SampleRate); } catch (Exception) { }
        }
    }

    public void Stop()
    {
        if (_sock == null) return;
        if (_protocol == 1) Send(StartStopPacket(false)); else Send(HighPriority2(false, CenterHz), P2HighPriority);
        _stop = true;
        _rx?.Join(1000);
        _rx = null;
        lock (_sendLock) { _sock?.Dispose(); _sock = null; }
    }

    public void Dispose() => Stop();

    private void Say(string m) { try { Log?.Invoke(m); } catch { } }
}
