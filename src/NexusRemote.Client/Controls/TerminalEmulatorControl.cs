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
    private readonly double _fontSize = 13.5;
    private double _charWidth = 8.0;
    private double _charHeight = 18.0;

    private int _scrollOffset = 0;
    private bool _cursorBlinkVisible = true;
    private readonly DispatcherTimer _cursorTimer;
    private DateTime _lastKeyDownSpaceUtc = DateTime.MinValue;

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

        var ft = new FormattedText("M", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _typeface, _fontSize, Brushes.White);
        _charWidth = Math.Max(6, ft.WidthIncludingTrailingWhitespace > 0 ? ft.WidthIncludingTrailingWhitespace : ft.Width);
        _charHeight = Math.Max(14, ft.Height);

        _cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _cursorTimer.Tick += (_, _) =>
        {
            _cursorBlinkVisible = !_cursorBlinkVisible;
            InvalidateVisual();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _cursorTimer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _cursorTimer.Stop();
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
                if (Bounds.Width > 50 && Bounds.Height > 50)
                {
                    var (cols, rows) = GetGridDimensions();
                    newBuf.Resize(cols, rows);
                }
            }
            ClearSelection();
            _scrollOffset = 0;
            ScrollToBottom();
            InvalidateVisual();
        }
    }

    private void ScrollToBottom()
    {
        if (Buffer == null) return;
        int totalLines = Buffer.TotalRows;
        int visibleLines = Math.Max(1, (int)((Bounds.Height - 8) / _charHeight));
        _scrollOffset = Math.Max(0, totalLines - visibleLines);
    }

    private void OnBufferUpdated()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (Buffer != null && !_isSelecting)
            {
                ScrollToBottom();
            }
            InvalidateVisual();
        });
    }

    public (int Cols, int Rows) GetGridDimensions()
    {
        int cols = Bounds.Width > 40 ? (int)((Bounds.Width - 16) / _charWidth) : 120;
        int rows = Bounds.Height > 40 ? (int)((Bounds.Height - 8) / _charHeight) : 30;
        return (Math.Max(20, cols), Math.Max(5, rows));
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (Bounds.Width > 50 && Bounds.Height > 50)
        {
            var (cols, rows) = GetGridDimensions();
            Buffer?.Resize(cols, rows);
            ScrollToBottom();
            TerminalResized?.Invoke(cols, rows);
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
            // Normalize CRLF to CR for PTY interactive shells
            string normalized = text.Replace("\r\n", "\r").Replace("\n", "\r");
            InputReceived?.Invoke(normalized);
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
        int visibleLines = Math.Max(1, (int)((Bounds.Height - 8) / _charHeight));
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
            // Avoid double space if KeyDown already dispatched Key.Space milliseconds ago
            if (e.Text == " " && (DateTime.UtcNow - _lastKeyDownSpaceUtc).TotalMilliseconds < 80)
            {
                e.Handled = true;
                return;
            }

            if (HasSelection)
            {
                ClearSelection();
            }

            _cursorBlinkVisible = true;
            InputReceived?.Invoke(e.Text);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        string? sequence = null;
        var mods = e.KeyModifiers;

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
                    sequence = "\x03"; // SIGINT
                    break;
                case Key.V:
                    PasteFromClipboard();
                    e.Handled = true;
                    return;
                case Key.Space:
                    _lastKeyDownSpaceUtc = DateTime.UtcNow;
                    sequence = "\x00";
                    break;
                case Key.Left: sequence = "\x1b[1;5D"; break;
                case Key.Right: sequence = "\x1b[1;5C"; break;
                case Key.Up: sequence = "\x1b[1;5A"; break;
                case Key.Down: sequence = "\x1b[1;5B"; break;
                case Key.Back: sequence = "\x08"; break;
                case Key.Z: sequence = "\x1a"; break;
                case Key.D: sequence = "\x04"; break;
                case Key.L: sequence = "\x0c"; break;
                case Key.A: sequence = "\x01"; break;
                case Key.E: sequence = "\x05"; break;
                case Key.U: sequence = "\x15"; break;
                case Key.K: sequence = "\x0b"; break;
                case Key.W: sequence = "\x17"; break;
                case Key.R: sequence = "\x12"; break;
            }
        }
        else if (mods.HasFlag(KeyModifiers.Shift))
        {
            switch (e.Key)
            {
                case Key.Space:
                    _lastKeyDownSpaceUtc = DateTime.UtcNow;
                    sequence = " ";
                    break;
                case Key.Up: sequence = "\x1b[1;2A"; break;
                case Key.Down: sequence = "\x1b[1;2B"; break;
                case Key.Right: sequence = "\x1b[1;2C"; break;
                case Key.Left: sequence = "\x1b[1;2D"; break;
                case Key.Tab: sequence = "\x1b[Z"; break;
                case Key.Insert:
                    PasteFromClipboard();
                    e.Handled = true;
                    return;
            }
        }
        else
        {
            switch (e.Key)
            {
                // Explicitly handle Space so TabControl/ScrollViewer/Button never swallow it!
                case Key.Space:
                    _lastKeyDownSpaceUtc = DateTime.UtcNow;
                    sequence = " ";
                    break;
                case Key.Enter: sequence = "\r"; break;
                case Key.Tab: sequence = "\t"; break;
                case Key.Back: sequence = "\x7f"; break; // Standard VT100/ConPTY DEL (works in PowerShell, CMD, Bash, Zsh)
                case Key.Escape: sequence = "\x1b"; break;
                case Key.Up: sequence = "\x1b[A"; break;
                case Key.Down: sequence = "\x1b[B"; break;
                case Key.Right: sequence = "\x1b[C"; break;
                case Key.Left: sequence = "\x1b[D"; break;
                case Key.Home: sequence = "\x1b[H"; break;
                case Key.End: sequence = "\x1b[F"; break;
                case Key.Insert: sequence = "\x1b[2~"; break;
                case Key.Delete: sequence = "\x1b[3~"; break;
                case Key.PageUp: sequence = "\x1b[5~"; break;
                case Key.PageDown: sequence = "\x1b[6~"; break;
                case Key.F1: sequence = "\x1bOP"; break;
                case Key.F2: sequence = "\x1bOQ"; break;
                case Key.F3: sequence = "\x1bOR"; break;
                case Key.F4: sequence = "\x1bOS"; break;
                case Key.F5: sequence = "\x1b[15~"; break;
                case Key.F6: sequence = "\x1b[17~"; break;
                case Key.F7: sequence = "\x1b[18~"; break;
                case Key.F8: sequence = "\x1b[19~"; break;
                case Key.F9: sequence = "\x1b[20~"; break;
                case Key.F10: sequence = "\x1b[21~"; break;
                case Key.F11: sequence = "\x1b[23~"; break;
                case Key.F12: sequence = "\x1b[24~"; break;
            }
        }

        if (sequence != null)
        {
            if (HasSelection)
            {
                ClearSelection();
            }
            _cursorBlinkVisible = true;
            InputReceived?.Invoke(sequence);
            e.Handled = true;
        }
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(Color.Parse("#0A0E17")), new Rect(Bounds.Size));

        if (Buffer == null) return;

        var lines = Buffer.GetLines();
        int visibleRows = (int)(Bounds.Height / _charHeight) + 1;
        int startLine = Math.Clamp(_scrollOffset, 0, Math.Max(0, lines.Count - 1));
        int endLine = Math.Min(lines.Count, startLine + visibleRows);

        var (sStart, sEnd) = (_selectionStart, _selectionEnd);
        if (sStart.Row > sEnd.Row || (sStart.Row == sEnd.Row && sStart.Col > sEnd.Col))
        {
            (sStart, sEnd) = (sEnd, sStart);
        }

        var selBrush = new SolidColorBrush(Color.FromArgb(145, 56, 139, 253));
        double y = 4;

        for (int r = startLine; r < endLine; r++)
        {
            // Draw selection background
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

            // Draw line text segments (ALWAYS include trailing whitespace width so spaces are never collapsed!)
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

                double segWidth = ft.WidthIncludingTrailingWhitespace > 0
                    ? ft.WidthIncludingTrailingWhitespace
                    : seg.Text.Length * _charWidth;

                if (!string.IsNullOrEmpty(seg.BgColor) && Color.TryParse(seg.BgColor, out var bgCol))
                {
                    context.FillRectangle(new SolidColorBrush(bgCol), new Rect(x, y, segWidth, _charHeight));
                }

                context.DrawText(ft, new Point(x, y));
                x += segWidth;
            }

            // Draw cursor
            if (r == Buffer.CursorRow && Buffer.IsCursorVisible && _cursorBlinkVisible)
            {
                double cursorX = 8 + (Buffer.CursorCol * _charWidth);
                var cursorRect = new Rect(cursorX, y, _charWidth, _charHeight);
                if (IsFocused)
                {
                    context.FillRectangle(new SolidColorBrush(Color.FromArgb(200, 56, 189, 248)), cursorRect);
                }
                else
                {
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(140, 148, 163, 184)), 1), cursorRect);
                }
            }

            y += _charHeight;
        }
    }
}
