using CommunityToolkit.Mvvm.ComponentModel;
using HanautaSketch.Engine.Core;

namespace HanautaSketch.ViewModels;

/// <summary>
/// テンポ・拍子・キーの変化（Conductor）の編集。
/// ツールバーのテンポ・拍子・キーは、現在位置（<see cref="CurrentTick"/>）で効いている変更点の値を表示・編集する。変更はすべて Undo できる。
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>ツールバーの表示を Conductor から合わせている最中か（このときの変更通知では編集しない）</summary>
    private bool _syncingConductor;

    [ObservableProperty]
    private int _tonic;

    [ObservableProperty]
    private Mode _mode;

    /// <summary>Conductor が変わったときに増やす。ピアノロールが描き直す</summary>
    [ObservableProperty]
    private int _conductorRevision;

    /// <summary>ポップアップに最後に知らせたテンポ・拍子（再生中に区間が変わったかの判定に使う）</summary>
    private double _shownBpm = double.NaN;
    private int _shownBeatsPerBar = -1;

    /// <summary>テンポのドラッグ中に、ドラッグ開始時に効いていたテンポの変更点</summary>
    private TempoChange? _tempoDrag;

    /// <summary>現在位置のテンポ。現在位置で効いている変更点を書き換える</summary>
    public double Bpm
    {
        get => Song.Conductor.BpmAt(CurrentTick);
        set
        {
            var conductor = Song.Conductor;
            var current = conductor.Tempos.Last(t => t.Tick <= Math.Max(0, CurrentTick));
            value = Math.Clamp(value, Conductor.MinBpm, Conductor.MaxBpm);
            if (Math.Abs(current.Bpm - value) < 0.001) return;
            EditConductor(() => conductor.SetTempo(current.Tick, value));
        }
    }

    /// <summary>現在位置の拍子（n/4 の n）。現在位置で効いている変更点を書き換える</summary>
    public int BeatsPerBar
    {
        get => Song.Conductor.BeatsPerBarAt(CurrentTick);
        set
        {
            var conductor = Song.Conductor;
            var bar = conductor.BarAt(Math.Max(0, CurrentTick));
            var current = conductor.Meters.Last(m => m.Bar <= bar);
            value = Math.Clamp(value, Conductor.MinBeatsPerBar, Conductor.MaxBeatsPerBar);
            if (current.BeatsPerBar == value) return;
            EditConductor(() => conductor.SetMeter(current.Bar, value));
        }
    }

    /// <summary>テンポのドラッグを始める。ドラッグ全体を1つの Undo 操作にまとめる</summary>
    public void BeginTempoDrag()
    {
        _tempoDrag = Song.Conductor.Tempos.Last(t => t.Tick <= Math.Max(0, CurrentTick));
        OnEditStarted();
    }

    /// <summary>ドラッグ開始時のテンポに delta を足した値にする（整数に丸める）</summary>
    public void UpdateTempoDrag(double delta)
    {
        if (_tempoDrag is not { } start) return;
        var bpm = Math.Clamp(Math.Round(start.Bpm + delta), Conductor.MinBpm, Conductor.MaxBpm);
        if (Math.Abs(Song.Conductor.BpmAt(start.Tick) - bpm) < 0.001) return;
        Song.Conductor.SetTempo(start.Tick, bpm);
        ConductorRevision++;
        SyncConductorDisplay();
    }

    public void EndTempoDrag()
    {
        if (_tempoDrag is null) return;
        _tempoDrag = null;
        OnEditCompleted();
        MarkDirty();
        RegenerateSmartTracks();
    }

    /// <summary>現在位置のキーの変更点を書き換える</summary>
    partial void OnTonicChanged(int value) => EditKeyAtCurrent();

    partial void OnModeChanged(Mode value) => EditKeyAtCurrent();

    private void EditKeyAtCurrent()
    {
        if (_syncingConductor) return;

        var conductor = Song.Conductor;
        var current = conductor.Keys.Last(k => k.Tick <= Math.Max(0, CurrentTick));
        var key = new Key(Tonic, Mode);
        if (current.Key == key) return;
        EditConductor(() => conductor.SetKey(current.Tick, key));
    }

    /// <summary>
    /// ツールバー（インジケータとポップアップ）の表示を、現在位置で効いている値に合わせる。
    /// </summary>
    private void SyncConductorDisplay()
    {
        SyncConductorValues();
        RefreshIndicator();
    }

    /// <summary>ポップアップで編集する値（テンポ・拍子・キー）を現在位置に合わせる</summary>
    private void SyncConductorValues()
    {
        _syncingConductor = true;
        try
        {
            var conductor = Song.Conductor;
            var key = conductor.KeyAt(CurrentTick);
            Tonic = key.Tonic;
            Mode = key.Mode;
            _shownBpm = conductor.BpmAt(CurrentTick);
            _shownBeatsPerBar = conductor.BeatsPerBarAt(CurrentTick);
            OnPropertyChanged(nameof(Bpm));
            OnPropertyChanged(nameof(BeatsPerBar));
        }
        finally
        {
            _syncingConductor = false;
        }
    }

    #region 変更点の編集（コンダクターレーンから使う）

    public void SetTempoChange(int tick, double bpm) => EditConductor(() => Song.Conductor.SetTempo(tick, bpm));

    public void SetMeterChange(int bar, int beatsPerBar) =>
        EditConductor(() => Song.Conductor.SetMeter(bar, beatsPerBar));

    public void SetKeyChange(int tick, Key key) => EditConductor(() => Song.Conductor.SetKey(tick, key));

    /// <summary>
    /// 変更点を消す。position は拍子なら小節番号、それ以外は tick。曲頭のものは消せない。
    /// </summary>
    public void RemoveConductorChange(ConductorChangeKind kind, int position) => EditConductor(() =>
    {
        var conductor = Song.Conductor;
        _ = kind switch
        {
            ConductorChangeKind.Tempo => conductor.RemoveTempo(position),
            ConductorChangeKind.Meter => conductor.RemoveMeter(position),
            _ => conductor.RemoveKey(position),
        };
    });

    /// <summary>
    /// 変更点を動かす。移動先に同じ種類の変更点があれば上書きする。曲頭のものは動かせない。
    /// </summary>
    public void MoveConductorChange(ConductorChangeKind kind, int from, int to)
    {
        if (from <= 0 || to <= 0 || from == to) return;

        EditConductor(() =>
        {
            var conductor = Song.Conductor;
            switch (kind)
            {
                case ConductorChangeKind.Tempo:
                    var tempo = conductor.Tempos.First(t => t.Tick == from);
                    conductor.RemoveTempo(from);
                    conductor.SetTempo(to, tempo.Bpm);
                    break;
                case ConductorChangeKind.Meter:
                    var meter = conductor.Meters.First(m => m.Bar == from);
                    conductor.RemoveMeter(from);
                    conductor.SetMeter(to, meter.BeatsPerBar);
                    break;
                default:
                    var key = conductor.Keys.First(k => k.Tick == from);
                    conductor.RemoveKey(from);
                    conductor.SetKey(to, key.Key);
                    break;
            }
        });
    }

    /// <summary>
    /// Conductor への変更を Undo できる1操作にまとめ、表示とスマートトラックを更新する。
    /// </summary>
    private void EditConductor(Action edit)
    {
        OnEditStarted();
        edit();
        OnEditCompleted();
        OnConductorChanged();
    }

    /// <summary>
    /// Conductor が変わったあと（編集・Undo・読み込み・新規作成）に呼ぶ。
    /// </summary>
    private void OnConductorChanged()
    {
        MarkDirty();
        ConductorRevision++;
        SyncConductorDisplay();
        RegenerateSmartTracks();
    }

    #endregion
}
