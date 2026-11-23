using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace HanautaSketch.Views;

/// <summary>
/// ツールバーのインジケータ。テンポの欄は上下ドラッグでテンポを変え、動かさずに離したら編集のポップアップを出す。
/// </summary>
public partial class MainWindow
{
    /// <summary>この距離（px）以上動かしたら、テンポのドラッグとみなす</summary>
    private const double TempoDragThreshold = 4;

    /// <summary>ドラッグでテンポを 1 変えるのに動かす距離（px）</summary>
    private const double PixelsPerBpm = 4;

    private Point? _tempoPressPoint;
    private bool _tempoDragged;

    private void InitializeIndicator()
    {
        // Button は押下を自分で処理するので、先に Tunnel で受け取る
        TempoField.AddHandler(PointerPressedEvent, OnTempoFieldPointerPressed, RoutingStrategies.Tunnel);
        TempoField.AddHandler(PointerMovedEvent, OnTempoFieldPointerMoved, RoutingStrategies.Tunnel);
        TempoField.AddHandler(PointerReleasedEvent, OnTempoFieldPointerEnded, RoutingStrategies.Bubble, handledEventsToo: true);
        TempoField.AddHandler(PointerCaptureLostEvent, OnTempoFieldPointerEnded, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void OnTempoFieldPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(TempoField).Properties.IsLeftButtonPressed) return;
        _tempoPressPoint = e.GetPosition(TempoField);
        _tempoDragged = false;
    }

    private void OnTempoFieldPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_tempoPressPoint is not { } start || ViewModel is not { } vm) return;

        var dy = e.GetPosition(TempoField).Y - start.Y;
        if (!_tempoDragged)
        {
            if (Math.Abs(dy) < TempoDragThreshold) return;
            _tempoDragged = true;
            vm.BeginTempoDrag();
        }
        // 上に動かすと速くする
        vm.UpdateTempoDrag(-dy / PixelsPerBpm);
    }

    private void OnTempoFieldPointerEnded(object? sender, RoutedEventArgs e)
    {
        if (_tempoPressPoint is null) return;
        _tempoPressPoint = null;
        if (_tempoDragged) ViewModel?.EndTempoDrag();
    }

    /// <summary>ドラッグせずに離したら、編集のポップアップを出す（Click は離したときの処理より先に来る）</summary>
    private void OnTempoFieldClick(object? sender, RoutedEventArgs e)
    {
        if (_tempoDragged) return;
        FlyoutBase.ShowAttachedFlyout(TempoField);
    }
}
