using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace NexusRemote.Client.Controls;

public class TerminalEmulatorControl : Control
{
    public static readonly StyledProperty<AnsiTerminalBuffer?> BufferProperty =
        AvaloniaProperty.Register<TerminalEmulatorControl, AnsiTerminalBuffer?>(nameof(Buffer));

    public AnsiTerminalBuffer? Buffer
    {
        get => GetValue(BufferProperty);
        set => SetValue(BufferProperty, value);
    }

    private readonly Typeface _typeface = new("Cascadia Code, Consolas, Courier New, monospace");
    private readonly double _fontSize = 13;
    private double _charWidth = 7.8;
    private double _charHeight = 17;

    private int _scrollOffset = 0; // line scroll offset
    private bool _cursorBlinkVisible = true;
    private readonly DispatcherTimer _cursorTimer;

    // Selection tracking
    private (int Row, int Col) _selectionStart;
    private (int Row, int Col) _selectionEnd;
    private bool _isSelecting = false;

    public bool HasSelection =>
        _selectionStart.Row != _selectionEnd.Row || _selectionStart.Col != _selectionEnd.Col;

    public event Action<string>? InputReceived;
    public event Action<int, int>? TerminalResized;

    static TerminalEmulatorControl()
    {
        FocusableProperty.OverrideDefaultValue<TerminalEmulatorControl>(true);
    }

    public TerminalEmulatorControl()
    {
        ClipToBounds = true;

        // Measure char dimensions
        var ft = new FormattedText("M", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, _fontSize, Brushes.White);
        _charWidth = Math.Max(6, ft.Width);
        _charHeight = Math.Max(12, ft.Height);

        // Blinking cursor timer (500ms)
        _cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _cursorTimer.Tick += (s, e) =>
        {
            _cursorBlinkVisible = !_cursorBlinkVisible;
            InvalidateVisual();
        };
        _cursorTimer.Start();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BufferProperty)
        {
            if (change.OldValue is AnsiTerminalBuffer oldBuf)
            {
                oldBuf.BufferUpdated -= OnBufferUpdated;
            }
            if (change.NewValue is AnsiTerminalBuffer newBuf)
            {
                newBuf.BufferUpdated += OnBufferUpdated;
            }
            InvalidateVisual();
        }
    }

    private void OnBufferUpdated()
    {
        Dispatcher.UIThread.Post(() =>
        {
            // Auto scroll to bottom if user is not actively selecting
            if (Buffer != null && !_isSelecting)
            {
                int totalLines = Buffer.TotalRows;
                int visibleLines = (int)(Bounds.Height / _charHeight);
                _scrollOffset = Math.Max(0, totalLines - visibleLines);
            }
            InvalidateVisual();
        });
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (Bounds.Width > 50 && Bounds.Height > 50)
        {
            int cols = (int)(Bounds.Width / _charWidth);
            int rows = (int)(Bounds.Height / _charHeight);
            TerminalResized?.Invoke(Math.Max(20, cols), Math.Max(5, rows));
        }
    }

    private (int Row, int Col) PointToCell(Point p)
    {
        int row = Math.Max(0, (int)((p.Y - 4) / _charHeight) + _scrollOffset);
        int col = Math.Max(0, (int)((p.X - 8) / _charWidth));
        return (row, col);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();

        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed)
        {
            _selectionStart = PointToCell(point.Position);
            _selectionEnd = _selectionStart;
            _isSelecting = true;
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
        }
        else if (point.Properties.IsRightButtonPressed)
        {
            // Right-click: Copy if selection exists, else Paste!
            if (HasSelection)
            {
                CopySelectionToClipboard();
                ClearSelection();
            }
            else
            {
                PasteFromClipboard();
            }
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_isSelecting)
        {
            var p = e.GetPosition(this);
            _selectionEnd = PointToCell(p);
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_isSelecting)
        {
            _isSelecting = false;
            e.Pointer.Capture(null);
            InvalidateVisual();
            e.Handled = true;
        }
    }

    public void CopySelectionToClipboard()
    {
        if (Buffer == null || !HasSelection) return;
        string text = Buffer.GetSelectedText(
            _selectionStart.Row, _selectionStart.Col,
            _selectionEnd.Row, _selectionEnd.Col);

        if (!string.IsNullOrEmpty(text))
        {
            Services.WindowsClipboard.SetText(text);
        }
    }

    public void PasteFromClipboard()
    {
        string? text = Services.WindowsClipboard.GetText();
        if (!string.IsNullOrEmpty(text))
        {
            InputReceived?.Invoke(text);
        }
    }


    public void ClearSelection()
    {
        _selectionStart = (0, 0);
        _selectionEnd = (0, 0);
        _isSelecting = false;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Buffer == null) return;

        int linesCount = Buffer.TotalRows;
        int visibleLines = (int)(Bounds.Height / _charHeight);
        int maxOffset = Math.Max(0, linesCount - visibleLines);

        int delta = (int)(e.Delta.Y * 3);
        _scrollOffset = Math.Clamp(_scrollOffset - delta, 0, maxOffset);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (!string.IsNullOrEmpty(e.Text))
        {
            if (HasSelection)
            {
                ClearSelection();
            }
            InputReceived?.Invoke(e.Text);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        string? sequence = null;
        var mods = e.KeyModifiers;

        // Handle Ctrl combinations (VS Code Integrated Terminal style)
        if (mods.HasFlag(KeyModifiers.Control))
        {
            switch (e.Key)
            {
                case Key.C:
                    if (HasSelection)
                    {
                        CopySelectionToClipboard();
                        ClearSelection();
                        e.Handled = true;
                        return;
                    }
                    sequence = "\x03"; // SIGINT Break/Cancel
                    break;
                case Key.V:
                    PasteFromClipboard();
                    e.Handled = true;
                    return;
                case Key.Left: sequence = "\x1b[1;5D"; break; // Jump word left
                case Key.Right: sequence = "\x1b[1;5C"; break; // Jump word right
                case Key.Up: sequence = "\x1b[1;5A"; break;
                case Key.Down: sequence = "\x1b[1;5B"; break;
                case Key.Z: sequence = "\x1a"; break; // Suspend
                case Key.D: sequence = "\x04"; break; // EOF
                case Key.L: sequence = "\x0c"; break; // Clear
                case Key.A: sequence = "\x01"; break; // Home line
                case Key.E: sequence = "\x05"; break; // End line
                case Key.U: sequence = "\x15"; break; // Clear line backwards
                case Key.K: sequence = "\x0b"; break; // Clear line forward
                case Key.W: sequence = "\x17"; break; // Delete word
                case Key.R: sequence = "\x12"; break; // Reverse search
            }
        }
        else if (mods.HasFlag(KeyModifiers.Shift))
        {
            switch (e.Key)
            {
                case Key.Up: sequence = "\x1b[1;2A"; break;
                case Key.Down: sequence = "\x1b[1;2B"; break;
                case Key.Right: sequence = "\x1b[1;2C"; break;
                case Key.Left: sequence = "\x1b[1;2D"; break;
            }
        }
        else
        {
            switch (e.Key)
            {
                case Key.Enter: sequence = "\r"; break;
                case Key.Tab: sequence = "\t"; break; // Autocomplete
                case Key.Back: sequence = "\x08"; break;
                case Key.Escape: sequence = "\x1b"; break;
                case Key.Up: sequence = "\x1b[A"; break;
                case Key.Down: sequence = "\x1b[B"; break;
                case Key.Right: sequence = "\x1b[C"; break;
                case Key.Left: sequence = "\x1b[D"; break;
                case Key.Home: sequence = "\x1b[H"; break;
                case Key.End: sequence = "\x1b[F"; break;
                case Key.Delete: sequence = "\x1b[3~"; break;
                case Key.PageUp: sequence = "\x1b[5~"; break;
                case Key.PageDown: sequence = "\x1b[6~"; break;
            }
        }

        if (sequence != null)
        {
            if (HasSelection && (e.Key == Key.Back || e.Key == Key.Enter || e.Key == Key.Left || e.Key == Key.Right))
            {
                ClearSelection();
            }
            InputReceived?.Invoke(sequence);
            e.Handled = true;
        }
    }

    public override void Render(DrawingContext context)
    {
        // 1. Dark Background
        context.FillRectangle(new SolidColorBrush(Color.Parse("#0C0C0C")), new Rect(Bounds.Size));

        if (Buffer == null) return;

        var lines = Buffer.GetLines();
        int visibleRows = (int)(Bounds.Height / _charHeight) + 1;
        int startLine = Math.Clamp(_scrollOffset, 0, Math.Max(0, lines.Count - 1));
        int endLine = Math.Min(lines.Count, startLine + visibleRows);

        // Normalize selection bounds
        var (sStart, sEnd) = (_selectionStart, _selectionEnd);
        if (sStart.Row > sEnd.Row || (sStart.Row == sEnd.Row && sStart.Col > sEnd.Col))
        {
            (sStart, sEnd) = (sEnd, sStart);
        }

        var selBrush = new SolidColorBrush(Color.FromArgb(140, 38, 79, 120)); // VS Code selection blue

        double y = 4;

        for (int r = startLine; r < endLine; r++)
        {
            // Draw selection background on this row if applicable
            if (HasSelection && r >= sStart.Row && r <= sEnd.Row)
            {
                int lineLen = Buffer.GetLineText(r).Length;
                int sc, ec;

                if (sStart.Row == sEnd.Row)
                {
                    sc = sStart.Col;
                    ec = sEnd.Col;
                }
                else if (r == sStart.Row)
                {
                    sc = sStart.Col;
                    ec = Math.Max(sStart.Col + 1, lineLen);
                }
                else if (r == sEnd.Row)
                {
                    sc = 0;
                    ec = sEnd.Col;
                }
                else
                {
                    sc = 0;
                    ec = Math.Max(1, lineLen);
                }

                if (ec > sc)
                {
                    double selX = 8 + (sc * _charWidth);
                    double selW = (ec - sc) * _charWidth;
                    context.FillRectangle(selBrush, new Rect(selX, y, selW, _charHeight));
                }
            }

            // Draw line text segments
            var segments = lines[r];
            double x = 8;

            foreach (var seg in segments)
            {
                if (string.IsNullOrEmpty(seg.Text)) continue;

                var color = Color.TryParse(seg.Color, out var c) ? c : Colors.White;
                var brush = new SolidColorBrush(color);
                var typeface = seg.IsBold
                    ? new Typeface(_typeface.FontFamily, FontStyle.Normal, FontWeight.Bold)
                    : _typeface;

                var ft = new FormattedText(
                    seg.Text,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    _fontSize,
                    brush);

                context.DrawText(ft, new Point(x, y));
                x += ft.Width;
            }

            // Draw cursor on the active cursor line
            if (r == Buffer.CursorRow && Buffer.IsCursorVisible && _cursorBlinkVisible && IsFocused)
            {
                double cursorX = 8 + (Buffer.CursorCol * _charWidth);
                var cursorRect = new Rect(cursorX, y, _charWidth, _charHeight);
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(180, 255, 255, 255)), cursorRect);
            }

            y += _charHeight;
        }
    }
}
