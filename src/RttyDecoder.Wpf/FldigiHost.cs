using System.Windows.Threading;
using RttyDecoder.Core;
using RttyDecoder.Core.Fldigi;

namespace RttyDecoder.Wpf;

/// <summary>
/// Ce face RttyDecoder cand N1MM il comanda ca pe fldigi. Citirile vin din ce stie deja modulul; schimbarile si
/// emisia trec pe firul UI, ca de la butoane (LIVE, STOP, NORM/REV, AFC, SQL).
/// </summary>
public sealed class FldigiHost : IFldigiHost
{
    private readonly RttyDecoderViewModel _vm;
    private readonly Dispatcher _ui;

    public FldigiHost(RttyDecoderViewModel vm, Dispatcher ui)
    {
        _vm = vm;
        _ui = ui;
    }

    private double Half => _vm.Reverse ? -RttySettings.ShiftHz / 2 : RttySettings.ShiftHz / 2;

    public int CarrierHz => (int)Math.Round(_vm.MarkFrequencyHz + Half);
    public void SetCarrier(int hz) => _ui.BeginInvoke(() => _vm.MarkFrequencyHz = Math.Clamp(hz - Half, 200, 3800));

    public bool Reverse => _vm.Reverse;
    public void SetReverse(bool on) => _ui.BeginInvoke(() => { if (_vm.Reverse != on) _vm.ReverseCommand.Execute(null); });

    public bool Afc => _vm.Tracking != RttyTracking.Off;
    public void SetAfc(bool on) => _ui.BeginInvoke(() =>
    {
        if (on && _vm.Tracking == RttyTracking.Off) _vm.Tracking = RttyTracking.Afc;
        else if (!on) _vm.Tracking = RttyTracking.Off;
    });

    public bool Squelch => _vm.Squelch;
    public void SetSquelch(bool on) => _ui.BeginInvoke(() => _vm.Squelch = on);

    public double DialHz => _vm.RigDialHz;

    // pornirea ceruta dar inca neajunsa pe firul UI: N1MM citeste starea imediat dupa main.tx
    private volatile bool _starting;

    // LIVE pornit sau caractere inca in coada
    public bool IsTransmitting => _starting || _vm.LiveMode || _vm.Tx.IsTransmitting;

    public void StartTx()
    {
        _starting = true;
        _ui.BeginInvoke(() =>
        {
            _starting = false;
            if (!_vm.LiveMode) _vm.LiveMode = true;   // fara statie in RTTY ramane oprit (mesaj in bara de jos)
        });
    }

    public void SendTx(string text) => _ui.BeginInvoke(() =>
    {
        if (!_vm.LiveMode) _vm.LiveMode = true;
        foreach (char c in text) _vm.SendLiveChar(c);
    });

    // LIVE oprit: ce e deja in coada iese, apoi emisia se opreste
    public void EndTxWhenSent() => _ui.BeginInvoke(() => _vm.LiveMode = false);

    public void StopTx()
    {
        _starting = false;
        _ui.BeginInvoke(() => _vm.StopTx());
    }
}
