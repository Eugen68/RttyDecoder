// HamSdr - IQ de la receptoare SDR pentru skimmere.
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenta MIT.
// Preluat din CWKey-YO9VA (partea SDRplay scrisa de YO9VA), relicentiat MIT de autor.

using System.Reflection;
using System.Runtime.InteropServices;

namespace HamSdr;

/// <summary>
/// Legatura cu SDRplay API 3.x (sdrplay_api.dll / libsdrplay_api.so), instalat cu SDRuno sau separat. Biblioteca
/// nu e inclusa in program: se incarca doar daca exista. Structurile API sunt declarate camp cu camp ca in
/// header-ele oficiale (sdrplay_api.h, _dev.h, _tuner.h, _control.h, _rx_channel.h, la fel de la 3.07 la 3.15,
/// x64): compilatorul calculeaza pozitiile, testele le compara cu cele din header-e.
/// </summary>
internal static unsafe class SdrPlayApi
{
    private const string Lib = "sdrplay_api";

    static SdrPlayApi()
    {
        // pe Windows API-ul nu e in PATH: se cauta in folderul lui
        NativeLibrary.SetDllImportResolver(typeof(SdrPlayApi).Assembly, Resolve);
    }

    private static IntPtr Resolve(string name, Assembly asm, DllImportSearchPath? path)
    {
        if (name != Lib) return IntPtr.Zero;
        foreach (var p in Candidates())
            if (NativeLibrary.TryLoad(p, out var h)) return h;
        return IntPtr.Zero;
    }

    private static string[] Candidates()
    {
        if (OperatingSystem.IsWindows())
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return new[] { "sdrplay_api.dll", Path.Combine(pf, "SDRplay", "API", "x64", "sdrplay_api.dll"), Path.Combine(pf, "SDRplay", "API", "sdrplay_api.dll") };
        }
        if (OperatingSystem.IsMacOS())
            return new[] { "libsdrplay_api.dylib", "/usr/local/lib/libsdrplay_api.dylib", "/usr/local/lib/libsdrplay_api.so.3" };
        return new[] { "libsdrplay_api.so.3", "libsdrplay_api.so", "/usr/local/lib/libsdrplay_api.so.3", "/usr/local/lib/libsdrplay_api.so" };
    }

    // ---------------------------------------------------------------- functii

    [DllImport(Lib)] public static extern int sdrplay_api_Open();
    [DllImport(Lib)] public static extern int sdrplay_api_Close();
    [DllImport(Lib)] public static extern int sdrplay_api_ApiVersion(out float apiVer);
    [DllImport(Lib)] public static extern int sdrplay_api_LockDeviceApi();
    [DllImport(Lib)] public static extern int sdrplay_api_UnlockDeviceApi();
    [DllImport(Lib)] public static extern int sdrplay_api_GetDevices(DeviceT* devices, out uint numDevs, uint maxDevs);
    [DllImport(Lib)] public static extern int sdrplay_api_SelectDevice(DeviceT* device);
    [DllImport(Lib)] public static extern int sdrplay_api_ReleaseDevice(DeviceT* device);
    [DllImport(Lib)] public static extern IntPtr sdrplay_api_GetErrorString(int err);
    [DllImport(Lib)] public static extern int sdrplay_api_GetDeviceParams(IntPtr dev, out IntPtr deviceParams);
    [DllImport(Lib)] public static extern int sdrplay_api_Init(IntPtr dev, CallbackFns* callbacks, IntPtr context);
    [DllImport(Lib)] public static extern int sdrplay_api_Uninit(IntPtr dev);
    [DllImport(Lib)] public static extern int sdrplay_api_Update(IntPtr dev, int tuner, int reason, int reasonExt1);

    public static string Error(int err)
    {
        try { return Marshal.PtrToStringAnsi(sdrplay_api_GetErrorString(err)) ?? $"eroare {err}"; }
        catch { return $"eroare {err}"; }
    }

    public static void Check(int err, string what)
    {
        if (err != 0) throw new InvalidOperationException($"SDRplay {what}: {Error(err)}");
    }

    // ---------------------------------------------------------------- constante

    /// <summary>Versiunea API pentru care sunt scrise structurile.</summary>
    public const float ApiVersion = 3.07f;
    /// <summary>Versiunile cu aceleasi structuri (din header-e): in afara lor se avertizeaza sau se refuza.</summary>
    public const float ApiMin = 3.07f, ApiMaxKnown = 3.15f;

    /// <summary>
    /// API-ul instalat se poate folosi: sub 3.07 sau cu alt numar principal nu (alte structuri); peste 3.15 da,
    /// dar netestat (<paramref name="untested"/>): decide verificarea valorilor citite.
    /// </summary>
    public static bool VersionUsable(float ver, out bool untested)
    {
        double v = Math.Round(ver, 2);
        untested = v > Math.Round(ApiMaxKnown, 2);
        return v >= Math.Round(ApiMin, 2) && v < 4.0;
    }
    public const int TunerA = 1;

    // hwVer
    public const int Rsp1 = 1, Rsp1a = 255, Rsp2 = 2, RspDuo = 3, RspDx = 4, Rsp1b = 6, RspDxR2 = 7;

    // sdrplay_api_ReasonForUpdateT
    public const int UpdateDevFs = 0x1, UpdateDevPpm = 0x2;
    public const int UpdateRsp1aRfNotch = 0x20, UpdateRsp1aDabNotch = 0x40;
    public const int UpdateTunerGr = 0x8000, UpdateTunerFrf = 0x20000, UpdateTunerBwType = 0x40000, UpdateTunerIfType = 0x80000;
    public const int UpdateCtrlDecimation = 0x800000, UpdateCtrlAgc = 0x1000000, UpdateCtrlOverloadMsgAck = 0x4000000;

    // sdrplay_api_EventT
    public const int EventGainChange = 0, EventPowerOverloadChange = 1, EventDeviceRemoved = 2;

    public const int BwType200k = 200;
    public const int IfZero = 0;
    public const int AgcDisable = 0, Agc50Hz = 2;

    // ---------------------------------------------------------------- structuri (x64, ca in header-e)

    /// <summary>sdrplay_api_DeviceT (sdrplay_api.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceT
    {
        public fixed byte SerNo[64];
        public byte hwVer;
        public int tuner;            // sdrplay_api_TunerSelectT
        public int rspDuoMode;       // sdrplay_api_RspDuoModeT
        public byte valid;
        public double rspDuoSampleFreq;
        public IntPtr dev;           // HANDLE
    }

    /// <summary>sdrplay_api_DeviceParamsT (sdrplay_api.h): trei pointeri.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceParamsT
    {
        public DevParamsT* devParams;
        public RxChannelParamsT* rxChannelA;
        public RxChannelParamsT* rxChannelB;
    }

    /// <summary>sdrplay_api_DevParamsT (sdrplay_api_dev.h), pana la parametrii RSP1A (restul nu se foloseste).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DevParamsT
    {
        public double ppm;
        public FsFreqT fsFreq;
        public SyncUpdateT syncUpdate;
        public ResetFlagsT resetFlags;
        public int mode;             // sdrplay_api_TransferModeT
        public uint samplesPerPkt;
        public Rsp1aParamsT rsp1aParams;
    }

    [StructLayout(LayoutKind.Sequential)] public struct FsFreqT { public double fsHz; public byte syncUpdate; public byte reCal; }
    [StructLayout(LayoutKind.Sequential)] public struct SyncUpdateT { public uint sampleNum; public uint period; }
    [StructLayout(LayoutKind.Sequential)] public struct ResetFlagsT { public byte resetGainUpdate; public byte resetRfUpdate; public byte resetFsUpdate; }
    [StructLayout(LayoutKind.Sequential)] public struct Rsp1aParamsT { public byte rfNotchEnable; public byte rfDabNotchEnable; }

    /// <summary>sdrplay_api_RxChannelParamsT (sdrplay_api_rx_channel.h), pana la parametrii de control (restul nu se foloseste).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RxChannelParamsT
    {
        public TunerParamsT tunerParams;
        public ControlParamsT ctrlParams;
    }

    /// <summary>sdrplay_api_TunerParamsT (sdrplay_api_tuner.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TunerParamsT
    {
        public int bwType;           // sdrplay_api_Bw_MHzT
        public int ifType;           // sdrplay_api_If_kHzT
        public int loMode;           // sdrplay_api_LoModeT
        public GainT gain;
        public RfFreqT rfFreq;
        public DcOffsetTunerT dcOffsetTuner;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GainT
    {
        public int gRdB;
        public byte LNAstate;
        public byte syncUpdate;
        public int minGr;            // sdrplay_api_MinGainReductionT
        public GainValuesT gainVals;
    }

    [StructLayout(LayoutKind.Sequential)] public struct GainValuesT { public float curr; public float max; public float min; }
    [StructLayout(LayoutKind.Sequential)] public struct RfFreqT { public double rfHz; public byte syncUpdate; }
    [StructLayout(LayoutKind.Sequential)] public struct DcOffsetTunerT { public byte dcCal; public byte speedUp; public int trackTime; public int refreshRateTime; }

    /// <summary>sdrplay_api_ControlParamsT (sdrplay_api_control.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct ControlParamsT
    {
        public DcOffsetT dcOffset;
        public DecimationT decimation;
        public AgcT agc;
        public int adsbMode;         // sdrplay_api_AdsbModeT
    }

    [StructLayout(LayoutKind.Sequential)] public struct DcOffsetT { public byte DCenable; public byte IQenable; }
    [StructLayout(LayoutKind.Sequential)] public struct DecimationT { public byte enable; public byte decimationFactor; public byte wideBandSignal; }

    [StructLayout(LayoutKind.Sequential)]
    public struct AgcT
    {
        public int enable;           // sdrplay_api_AgcControlT
        public int setPoint_dBfs;
        public ushort attack_ms;
        public ushort decay_ms;
        public ushort decay_delay_ms;
        public ushort decay_threshold_dB;
        public int syncUpdate;
    }

    /// <summary>Numarul de serie (sir C) al unui receptor.</summary>
    public static string SerialOf(DeviceT* d)
    {
        byte* p = d->SerNo;
        int len = 0;
        while (len < 64 && p[len] != 0) len++;
        return System.Text.Encoding.ASCII.GetString(p, len);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CallbackFns
    {
        public IntPtr StreamACbFn, StreamBCbFn, EventCbFn;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void StreamCallback(short* xi, short* xq, IntPtr parameters, uint numSamples, uint reset, IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void EventCallback(int eventId, int tuner, IntPtr parameters, IntPtr context);

    public static string Model(int hwVer) => hwVer switch
    {
        Rsp1 => "RSP1", Rsp1a => "RSP1A", Rsp1b => "RSP1B", Rsp2 => "RSP2", RspDuo => "RSPduo", RspDx => "RSPdx", RspDxR2 => "RSPdx-R2",
        _ => $"RSP (hw {hwVer})",
    };
}
