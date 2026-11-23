using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentIcons.Common;

namespace HanautaSketch.ViewModels;

/// <summary>
/// ツールバーの再生位置の移動（曲頭・前後の小節・曲末）とループ、液晶風インジケータの位置表示。
/// 「現在位置」は再生中なら再生ヘッド、停止中なら再生開始位置。移動は再生開始位置を書き換える（再生中ならそこから再生し直す）。
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>小節頭からこの tick 以内で「小節の始めへ」を押したら、前の小節頭へ戻る（停止中）</summary>
    private const int PreviousBarThresholdTicks = 10;

    /// <summary>再生中は位置が進み続けるので、この秒数ぶんを小節頭の近くとみなす</summary>
    private const double PreviousBarThresholdSeconds = 0.3;

    /// <summary>ループで戻る位置（tick）。ループポイントの指定はまだないので曲頭に固定</summary>
    private readonly int _loopPoint = 0;

    /// <summary>ループ再生するか。曲の終わり（最後の音を含む小節の終わり）まで来たらループポイントから再生し直す</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoopIcon))]
    private bool _isLoopEnabled;

    public Icon LoopIcon => IsLoopEnabled ? Icon.ArrowRepeatAll : Icon.ArrowRepeatAllOff;

    /// <summary>インジケータの小節（1 始まり）</summary>
    [ObservableProperty]
    private string _positionBar = "1";

    /// <summary>インジケータの拍（1 始まり）</summary>
    [ObservableProperty]
    private string _positionBeat = "1";

    /// <summary>インジケータの拍の中の tick</summary>
    [ObservableProperty]
    private string _positionTick = "000";

    [ObservableProperty]
    private string _bpmDisplay = "120.0";

    [ObservableProperty]
    private string _meterDisplay = "4/4";

    [ObservableProperty]
    private string _keyDisplay = "C Major";

    /// <summary>現在位置（tick）。再生中は再生ヘッド、停止中は再生開始位置</summary>
    public int CurrentTick => IsPlaying && PlayheadTick >= 0 ? (int)PlayheadTick : PlayStartTick;

    partial void OnPlayheadTickChanged(double value) => RefreshIndicator();

    [RelayCommand]
    private void GoToStart() => MoveTo(0);

    /// <summary>今の小節の頭へ。小節頭のすぐ近くなら前の小節の頭へ</summary>
    [RelayCommand]
    private void GoToPreviousBar()
    {
        var conductor = Song.Conductor;
        var tick = CurrentTick;
        var barStart = conductor.BarStartAt(tick);
        var threshold = IsPlaying
            ? Math.Max(PreviousBarThresholdTicks,
                conductor.SecondsToTick(conductor.TickToSeconds(barStart) + PreviousBarThresholdSeconds) - barStart)
            : PreviousBarThresholdTicks;
        var bar = conductor.BarAt(tick);
        MoveTo(tick - barStart <= threshold && bar > 0 ? conductor.BarToTick(bar - 1) : barStart);
    }

    [RelayCommand]
    private void GoToNextBar()
    {
        var conductor = Song.Conductor;
        MoveTo(conductor.BarToTick(conductor.BarAt(CurrentTick) + 1));
    }

    [RelayCommand]
    private void GoToEnd() => MoveTo(Song.EndBarTick());

    /// <summary>再生開始位置を動かす。録音中は動かさない</summary>
    private void MoveTo(int tick)
    {
        if (IsRecording) return;
        tick = Math.Max(0, tick);
        // 再生中は同じ開始位置でも、そこから再生し直す
        if (tick == PlayStartTick && IsPlaying) StartPlayback();
        PlayStartTick = tick;
    }

    /// <summary>
    /// ループ中に曲の終わりを過ぎたら、ループポイントから再生し直す。再生し直したら true。
    /// </summary>
    private bool TryLoop(double positionTick, bool engineStopped)
    {
        if (!IsLoopEnabled || IsRecording || _audio is null) return false;
        var end = Song.EndBarTick();
        if (end <= _loopPoint) return false;
        if (!engineStopped && positionTick < end) return false;

        _audio.Engine.Play(Song, _loopPoint);
        PlayheadTick = _loopPoint;
        return true;
    }

    /// <summary>インジケータの表示を現在位置に合わせる</summary>
    private void RefreshIndicator()
    {
        var conductor = Song.Conductor;
        var tick = Math.Max(0, CurrentTick);
        var bar = conductor.BarAt(tick);
        var inBar = tick - conductor.BarToTick(bar);
        PositionBar = (bar + 1).ToString(CultureInfo.InvariantCulture);
        PositionBeat = (inBar / conductor.Ppq + 1).ToString(CultureInfo.InvariantCulture);
        PositionTick = (inBar % conductor.Ppq).ToString("000", CultureInfo.InvariantCulture);

        var bpm = conductor.BpmAt(tick);
        var beats = conductor.BeatsPerBarAt(tick);
        var key = conductor.KeyAt(tick);
        BpmDisplay = bpm.ToString("0.0", CultureInfo.InvariantCulture);
        MeterDisplay = $"{beats}/4";
        KeyDisplay = $"{key.GetPitchName(key.Tonic)} {key.Mode}";

        // 再生中に区間が変わったら、ポップアップの値も合わせる
        if (key.Tonic != Tonic || key.Mode != Mode || bpm != _shownBpm || beats != _shownBeatsPerBar)
            SyncConductorValues();
    }
}
