using HamCallsign;
using HamRig;
using RttyDecoder.Core.DeepRtty;

namespace RttyDecoder.Wpf.Skimmer;

/// <summary>Skimmer-ul legat de decodorul principal: aceeasi statie, aceleasi indicative, acelasi model DeepRTTY.</summary>
public sealed class DecoderSkimmerHost(RttyDecoderViewModel decoder) : ISkimmerHost
{
    public RigState RigState => decoder.RigState;
    public double? DecoderMarkRfHz => decoder.DecoderMarkRfHz;
    public CallsignMatch? Recognize(string word) => decoder.RecognizeWord(word);
    public ContestCallState ContestStateOf(string call) => decoder.ContestStateOf(call);
    public bool QsyTo(long markRfHz, string? call) => decoder.QsyToMarkRf(markRfHz, call);
    public long? SetVfoB(long markRfHz) => decoder.SetVfoBToMarkRf(markRfHz);
    public Task<DeepRttyModel?> GetDeepModelAsync() => decoder.Receiver.GetDeepModelAsync();
    public void OpenQrz(Callsign call) => decoder.OpenQrz(call);
    public string MyCall => decoder.MyCall;

    public bool TakeWord(string word, CallsignMatch? call)
    {
        // fara fereastra Contest deschisa: doar indicativul (in clipboard, ca la click in terminal)
        if (call != null) { decoder.SelectCallsign(call.Callsign); return true; }
        if (!decoder.CanGrabWord(word)) return false;
        decoder.SelectWord(word);
        return true;
    }
}
