using System;
using System.Collections.Generic;
using System.Text;

namespace NexusRemote.Client.Controls;

public class TerminalSegment
{
    public string Text { get; set; } = string.Empty;
    public string Color { get; set; } = "#E5E7EB";
    public string? BgColor { get; set; }
    public bool IsBold { get; set; }
}

public struct TerminalCell
{
    public char Char;
    public string FgColor;
    public string? BgColor;
    public bool IsBold;
    public bool IsWritten;

    public static readonly TerminalCell Empty = new(' ', "#E5E7EB", false, null, false);

    public TerminalCell(char c, string fgColor, bool isBold, string? bgColor = null, bool isWritten = true)
    {
        Char = c;
        FgColor = fgColor;
        BgColor = bgColor;
        IsBold = isBold;
        IsWritten = isWritten;
    }
}

/// <summary>
/// Full VT100/xterm-256color terminal buffer with strict separation between immutable
/// scrollback history and the active viewport screen grid (matching VS Code / xterm.js).
/// This guarantees CSI cursor positioning (ESC[r;cH) never overwrites scrollback lines.
/// </summary>
public class AnsiTerminalBuffer
{
    private const int MaxHistory = 5000;
    private const string DefaultFg = "#E5E7EB";

    private readonly object _lock = new();
    private readonly List<TerminalCell[]> _scrollback = new();

    private int _cols = 120;
    private int _rows = 30;
    private TerminalCell[][] _screen = Array.Empty<TerminalCell[]>();

    // Alternate screen buffer support (vim, nano, htop, less, etc.)
    private bool _inAlternateScreen = false;
    private TerminalCell[][]? _savedMainScreen;
    private int _savedMainCursorRow;
    private int _savedMainCursorCol;

    // DECSC / DECRC saved cursor
    private int _savedCursorRow;
    private int _savedCursorCol;

    // DECSTBM scroll region (0-based inclusive)
    private int _scrollTop = 0;
    private int _scrollBottom = 29;

    // Current SGR pen attributes
    private string _currentFgColor = DefaultFg;
    private string? _currentBgColor = null;
    private bool _currentBold = false;
    private bool _currentReverse = false;

    // Viewport-relative cursor (0 .. _rows-1, 0 .. _cols-1)
    private int _cursorRow = 0;
    private int _cursorCol = 0;
    private bool _pendingWrap = false;
    private bool _cursorVisible = true;
    private string _pendingEscape = string.Empty;

    public int ViewportCols { get { lock (_lock) return _cols; } }
    public int ViewportRows { get { lock (_lock) return _rows; } }

    /// <summary>
    /// Display-space cursor column (0-based).
    /// </summary>
    public int CursorCol { get { lock (_lock) return _cursorCol; } }

    /// <summary>
    /// Display-space cursor row (scrollback count + active viewport cursor row).
    /// </summary>
    public int CursorRow
    {
        get
        {
            lock (_lock)
            {
                return (_inAlternateScreen ? 0 : _scrollback.Count) + _cursorRow;
            }
        }
    }

    public bool IsCursorVisible { get { lock (_lock) return _cursorVisible; } }

    public int TotalRows
    {
        get
        {
            lock (_lock)
            {
                return (_inAlternateScreen ? 0 : _scrollback.Count) + GetEffectiveViewportRowCount();
            }
        }
    }

    public event Action? BufferUpdated;

    public AnsiTerminalBuffer(int cols = 120, int rows = 30)
    {
        _cols = Math.Max(20, cols);
        _rows = Math.Max(5, rows);
        _screen = CreateEmptyGrid(_rows, _cols);
        _scrollTop = 0;
        _scrollBottom = _rows - 1;
    }

    private static TerminalCell[] CreateEmptyRow(int cols)
    {
        var row = new TerminalCell[cols];
        for (int c = 0; c < cols; c++) row[c] = TerminalCell.Empty;
        return row;
    }

    private static TerminalCell[][] CreateEmptyGrid(int rows, int cols)
    {
        var grid = new TerminalCell[rows][];
        for (int r = 0; r < rows; r++) grid[r] = CreateEmptyRow(cols);
        return grid;
    }

    private int GetEffectiveViewportRowCount()
    {
        if (_inAlternateScreen || _scrollback.Count > 0)
            return _rows;

        // Before screen fills, expose at least up to the highest used row or cursor row + 1
        int lastNonEmpty = _cursorRow;
        for (int r = _rows - 1; r > lastNonEmpty; r--)
        {
            if (GetTrimmedLength(_screen[r]) > 0)
            {
                lastNonEmpty = r;
                break;
            }
        }
        return Math.Min(_rows, lastNonEmpty + 1);
    }

    private static int GetWrittenLength(TerminalCell[] row)
    {
        int end = row.Length;
        while (end > 0 && !row[end - 1].IsWritten)
        {
            end--;
        }
        return end;
    }

    private static int GetTrimmedLength(TerminalCell[] row)
    {
        int end = GetWrittenLength(row);
        while (end > 0 && row[end - 1].Char == ' ' && row[end - 1].BgColor == null)
        {
            end--;
        }
        return end;
    }

    public void Resize(int newCols, int newRows)
    {
        newCols = Math.Max(20, newCols);
        newRows = Math.Max(5, newRows);

        lock (_lock)
        {
            if (newCols == _cols && newRows == _rows) return;

            var newGrid = CreateEmptyGrid(newRows, newCols);

            // If shrinking vertically and cursor would fall below newRows, push excess top rows into scrollback
            int shift = 0;
            if (!_inAlternateScreen && _cursorRow >= newRows)
            {
                shift = _cursorRow - (newRows - 1);
                for (int r = 0; r < shift && r < _rows; r++)
                {
                    PushToScrollback(_screen[r]);
                }
            }

            int copyRows = Math.Min(_rows - shift, newRows);
            int copyCols = Math.Min(_cols, newCols);
            for (int r = 0; r < copyRows; r++)
            {
                Array.Copy(_screen[r + shift], 0, newGrid[r], 0, copyCols);
            }

            _screen = newGrid;
            _cols = newCols;
            _rows = newRows;
            _scrollTop = 0;
            _scrollBottom = _rows - 1;
            _cursorRow = Math.Clamp(_cursorRow - shift, 0, _rows - 1);
            _cursorCol = Math.Clamp(_cursorCol, 0, _cols - 1);
            _pendingWrap = false;
        }

        BufferUpdated?.Invoke();
    }

    public void Clear()
    {
        lock (_lock)
        {
            _scrollback.Clear();
            _inAlternateScreen = false;
            _savedMainScreen = null;
            _screen = CreateEmptyGrid(_rows, _cols);
            _scrollTop = 0;
            _scrollBottom = _rows - 1;
            _cursorRow = 0;
            _cursorCol = 0;
            _pendingWrap = false;
            ResetSgr();
            _cursorVisible = true;
            _pendingEscape = string.Empty;
        }
        BufferUpdated?.Invoke();
    }

    private void PushToScrollback(TerminalCell[] row)
    {
        int len = GetTrimmedLength(row);
        var copy = new TerminalCell[len];
        if (len > 0) Array.Copy(row, copy, len);
        _scrollback.Add(copy);
        if (_scrollback.Count > MaxHistory)
        {
            _scrollback.RemoveAt(0);
        }
    }

    private TerminalCell[]? GetRowCellsUnsafe(int displayRow)
    {
        if (displayRow < 0) return null;

        if (_inAlternateScreen)
        {
            return displayRow < _rows ? _screen[displayRow] : null;
        }

        if (displayRow < _scrollback.Count)
        {
            return _scrollback[displayRow];
        }

        int screenRow = displayRow - _scrollback.Count;
        return screenRow >= 0 && screenRow < _rows ? _screen[screenRow] : null;
    }

    public IReadOnlyList<List<TerminalSegment>> GetLines()
    {
        lock (_lock)
        {
            int total = (_inAlternateScreen ? 0 : _scrollback.Count) + GetEffectiveViewportRowCount();
            var result = new List<List<TerminalSegment>>(total);

            for (int r = 0; r < total; r++)
            {
                var cells = GetRowCellsUnsafe(r);
                var segments = new List<TerminalSegment>();

                if (cells != null)
                {
                    int len = GetTrimmedLength(cells);
                    if (len > 0)
                    {
                        var curColor = cells[0].FgColor;
                        var curBg = cells[0].BgColor;
                        var curBold = cells[0].IsBold;
                        var sb = new StringBuilder(len);
                        sb.Append(cells[0].Char);

                        for (int c = 1; c < len; c++)
                        {
                            if (cells[c].FgColor == curColor && cells[c].BgColor == curBg && cells[c].IsBold == curBold)
                            {
                                sb.Append(cells[c].Char);
                            }
                            else
                            {
                                segments.Add(new TerminalSegment
                                {
                                    Text = sb.ToString(),
                                    Color = curColor,
                                    BgColor = curBg,
                                    IsBold = curBold
                                });
                                sb.Clear();
                                sb.Append(cells[c].Char);
                                curColor = cells[c].FgColor;
                                curBg = cells[c].BgColor;
                                curBold = cells[c].IsBold;
                            }
                        }

                        if (sb.Length > 0)
                        {
                            segments.Add(new TerminalSegment
                            {
                                Text = sb.ToString(),
                                Color = curColor,
                                BgColor = curBg,
                                IsBold = curBold
                            });
                        }
                    }
                }

                result.Add(segments);
            }

            return result;
        }
    }

    public string GetLineText(int row, bool trimEnd = false)
    {
        lock (_lock)
        {
            var cells = GetRowCellsUnsafe(row);
            if (cells == null) return string.Empty;
            int len = trimEnd ? GetTrimmedLength(cells) : GetWrittenLength(cells);
            var sb = new StringBuilder(len);
            for (int c = 0; c < len; c++) sb.Append(cells[c].Char);
            return sb.ToString();
        }
    }

    public string GetAllText()
    {
        lock (_lock)
        {
            int total = (_inAlternateScreen ? 0 : _scrollback.Count) + GetEffectiveViewportRowCount();
            var sb = new StringBuilder();
            for (int r = 0; r < total; r++)
            {
                var cells = GetRowCellsUnsafe(r);
                if (cells != null)
                {
                    int len = GetTrimmedLength(cells);
                    for (int c = 0; c < len; c++) sb.Append(cells[c].Char);
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }

    public string GetSelectedText(int startRow, int startCol, int endRow, int endCol)
    {
        lock (_lock)
        {
            int total = (_inAlternateScreen ? 0 : _scrollback.Count) + GetEffectiveViewportRowCount();
            if (total == 0) return string.Empty;

            if (startRow > endRow || (startRow == endRow && startCol > endCol))
            {
                (startRow, endRow) = (endRow, startRow);
                (startCol, endCol) = (endCol, startCol);
            }

            startRow = Math.Clamp(startRow, 0, total - 1);
            endRow = Math.Clamp(endRow, 0, total - 1);

            var sb = new StringBuilder();
            for (int r = startRow; r <= endRow; r++)
            {
                var cells = GetRowCellsUnsafe(r);
                int len = cells != null ? GetTrimmedLength(cells) : 0;

                if (len > 0 && cells != null)
                {
                    int sc = (r == startRow) ? Math.Clamp(startCol, 0, len) : 0;
                    int ec = (r == endRow) ? Math.Clamp(endCol, 0, len) : len;

                    for (int c = sc; c < ec; c++)
                    {
                        sb.Append(cells[c].Char);
                    }
                }

                if (r < endRow)
                {
                    sb.AppendLine();
                }
            }

            return sb.ToString();
        }
    }

    public void AppendText(string ansiText)
    {
        if (string.IsNullOrEmpty(ansiText)) return;

        lock (_lock)
        {
            if (!string.IsNullOrEmpty(_pendingEscape))
            {
                ansiText = _pendingEscape + ansiText;
                _pendingEscape = string.Empty;
            }

            int i = 0;
            int len = ansiText.Length;

            while (i < len)
            {
                char c = ansiText[i];

                // Escape sequence starts
                if (c == '\x1b')
                {
                    if (i + 1 >= len)
                    {
                        _pendingEscape = ansiText.Substring(i);
                        break;
                    }

                    char next = ansiText[i + 1];

                    // 1. CSI Sequence: ESC [
                    if (next == '[')
                    {
                        int endIdx = i + 2;
                        while (endIdx < len && ansiText[endIdx] is (< '@' or > '~'))
                        {
                            endIdx++;
                        }

                        if (endIdx < len)
                        {
                            char command = ansiText[endIdx];
                            string paramStr = ansiText.Substring(i + 2, endIdx - (i + 2));
                            HandleCsiSequence(command, paramStr);
                            i = endIdx + 1;
                            continue;
                        }
                        else
                        {
                            if (len - i <= 64) _pendingEscape = ansiText.Substring(i);
                            break;
                        }
                    }
                    // 2. OSC Sequence: ESC ] ... BEL or ESC \
                    else if (next == ']')
                    {
                        int scan = i + 2;
                        bool terminated = false;
                        while (scan < len)
                        {
                            if (ansiText[scan] == '\x07')
                            {
                                scan++;
                                terminated = true;
                                break;
                            }
                            if (ansiText[scan] == '\x1b' && scan + 1 < len && ansiText[scan + 1] == '\\')
                            {
                                scan += 2;
                                terminated = true;
                                break;
                            }
                            scan++;
                        }

                        if (terminated)
                        {
                            i = scan;
                            continue;
                        }
                        else
                        {
                            if (len - i <= 256) _pendingEscape = ansiText.Substring(i);
                            break;
                        }
                    }
                    // 3. Charset designations ESC ( X / ESC ) X
                    else if (next == '(' || next == ')')
                    {
                        if (i + 2 >= len)
                        {
                            _pendingEscape = ansiText.Substring(i);
                            break;
                        }
                        i += 3;
                        continue;
                    }
                    // 4. Reverse Index ESC M
                    else if (next == 'M')
                    {
                        ReverseIndex();
                        i += 2;
                        continue;
                    }
                    // 5. Save / Restore Cursor ESC 7 / ESC 8
                    else if (next == '7')
                    {
                        _savedCursorRow = _cursorRow;
                        _savedCursorCol = _cursorCol;
                        i += 2;
                        continue;
                    }
                    else if (next == '8')
                    {
                        _cursorRow = Math.Clamp(_savedCursorRow, 0, _rows - 1);
                        _cursorCol = Math.Clamp(_savedCursorCol, 0, _cols - 1);
                        _pendingWrap = false;
                        i += 2;
                        continue;
                    }
                    else
                    {
                        i += 2;
                        continue;
                    }
                }

                // Control Characters
                if (c == '\r')
                {
                    _cursorCol = 0;
                    _pendingWrap = false;
                    i++;
                    continue;
                }
                if (c == '\n' || c == '\v' || c == '\f')
                {
                    LineFeed();
                    i++;
                    continue;
                }
                if (c == '\b')
                {
                    _pendingWrap = false;
                    if (_cursorCol > 0) _cursorCol--;
                    i++;
                    continue;
                }
                if (c == '\t')
                {
                    _pendingWrap = false;
                    int nextTab = Math.Min(_cols - 1, (_cursorCol / 8 + 1) * 8);
                    _cursorCol = nextTab;
                    i++;
                    continue;
                }
                if (c == '\a' || c < 32)
                {
                    i++;
                    continue;
                }

                // Printable character
                WriteChar(c);
                i++;
            }
        }

        BufferUpdated?.Invoke();
    }

    private void WriteChar(char c)
    {
        if (_pendingWrap)
        {
            _pendingWrap = false;
            _cursorCol = 0;
            LineFeed();
        }

        string fg = _currentReverse ? (_currentBgColor ?? "#0A0E17") : _currentFgColor;
        string? bg = _currentReverse ? _currentFgColor : _currentBgColor;

        _screen[_cursorRow][_cursorCol] = new TerminalCell(c, fg, _currentBold, bg);

        if (_cursorCol >= _cols - 1)
        {
            _pendingWrap = true;
        }
        else
        {
            _cursorCol++;
        }
    }

    private void LineFeed()
    {
        _pendingWrap = false;
        if (_cursorRow == _scrollBottom)
        {
            ScrollUpRegion(1);
        }
        else if (_cursorRow < _rows - 1)
        {
            _cursorRow++;
        }
    }

    private void ReverseIndex()
    {
        _pendingWrap = false;
        if (_cursorRow == _scrollTop)
        {
            ScrollDownRegion(1);
        }
        else if (_cursorRow > 0)
        {
            _cursorRow--;
        }
    }

    private void ScrollUpRegion(int count)
    {
        count = Math.Clamp(count, 1, _scrollBottom - _scrollTop + 1);
        for (int n = 0; n < count; n++)
        {
            if (!_inAlternateScreen && _scrollTop == 0)
            {
                PushToScrollback(_screen[0]);
            }

            for (int r = _scrollTop; r < _scrollBottom; r++)
            {
                _screen[r] = _screen[r + 1];
            }
            _screen[_scrollBottom] = CreateEmptyRow(_cols);
        }
    }

    private void ScrollDownRegion(int count)
    {
        count = Math.Clamp(count, 1, _scrollBottom - _scrollTop + 1);
        for (int n = 0; n < count; n++)
        {
            for (int r = _scrollBottom; r > _scrollTop; r--)
            {
                _screen[r] = _screen[r - 1];
            }
            _screen[_scrollTop] = CreateEmptyRow(_cols);
        }
    }

    private void EnterAlternateScreen()
    {
        if (_inAlternateScreen) return;
        _savedMainScreen = _screen;
        _savedMainCursorRow = _cursorRow;
        _savedMainCursorCol = _cursorCol;
        _inAlternateScreen = true;
        _screen = CreateEmptyGrid(_rows, _cols);
        _scrollTop = 0;
        _scrollBottom = _rows - 1;
        _cursorRow = 0;
        _cursorCol = 0;
        _pendingWrap = false;
    }

    private void LeaveAlternateScreen()
    {
        if (!_inAlternateScreen) return;
        _inAlternateScreen = false;
        if (_savedMainScreen != null && _savedMainScreen.Length == _rows && _savedMainScreen[0].Length == _cols)
        {
            _screen = _savedMainScreen;
        }
        else
        {
            _screen = CreateEmptyGrid(_rows, _cols);
        }
        _savedMainScreen = null;
        _scrollTop = 0;
        _scrollBottom = _rows - 1;
        _cursorRow = Math.Clamp(_savedMainCursorRow, 0, _rows - 1);
        _cursorCol = Math.Clamp(_savedMainCursorCol, 0, _cols - 1);
        _pendingWrap = false;
    }

    private void HandleCsiSequence(char command, string paramStr)
    {
        // DEC Private Modes: ESC [ ? ... h / l
        if (paramStr.StartsWith('?'))
        {
            string[] modes = paramStr.Substring(1).Split(';', StringSplitOptions.RemoveEmptyEntries);
            foreach (var m in modes)
            {
                if (m == "25")
                {
                    _cursorVisible = (command == 'h');
                }
                else if (m == "1049" || m == "47" || m == "1047")
                {
                    if (command == 'h') EnterAlternateScreen();
                    else if (command == 'l') LeaveAlternateScreen();
                }
            }
            return;
        }

        string[] parts = paramStr.Split(';');
        int GetParam(int idx, int defaultVal) =>
            idx < parts.Length && int.TryParse(parts[idx], out int val) && val > 0 ? val : defaultVal;
        int GetParamAllowZero(int idx, int defaultVal) =>
            idx < parts.Length && int.TryParse(parts[idx], out int val) ? val : defaultVal;

        switch (command)
        {
            case 'm':
                HandleSgrSequence(parts);
                break;

            case 'K': // Erase in Line (EL)
            {
                int mode = GetParamAllowZero(0, 0);
                var row = _screen[_cursorRow];
                if (mode == 0)
                {
                    for (int c = _cursorCol; c < _cols; c++) row[c] = TerminalCell.Empty;
                }
                else if (mode == 1)
                {
                    for (int c = 0; c <= _cursorCol && c < _cols; c++) row[c] = TerminalCell.Empty;
                }
                else if (mode == 2)
                {
                    for (int c = 0; c < _cols; c++) row[c] = TerminalCell.Empty;
                }
                break;
            }

            case 'J': // Erase in Display (ED) — operates strictly on active viewport!
            {
                int jMode = GetParamAllowZero(0, 0);
                if (jMode == 0)
                {
                    for (int c = _cursorCol; c < _cols; c++) _screen[_cursorRow][c] = TerminalCell.Empty;
                    for (int r = _cursorRow + 1; r < _rows; r++) _screen[r] = CreateEmptyRow(_cols);
                }
                else if (jMode == 1)
                {
                    for (int r = 0; r < _cursorRow; r++) _screen[r] = CreateEmptyRow(_cols);
                    for (int c = 0; c <= _cursorCol && c < _cols; c++) _screen[_cursorRow][c] = TerminalCell.Empty;
                }
                else if (jMode == 2)
                {
                    // Push existing non-empty screen lines into scrollback before clearing viewport (like Windows Terminal / VS Code)
                    if (!_inAlternateScreen)
                    {
                        int lastNonEmpty = -1;
                        for (int r = _rows - 1; r >= 0; r--)
                        {
                            if (GetTrimmedLength(_screen[r]) > 0) { lastNonEmpty = r; break; }
                        }
                        for (int r = 0; r <= lastNonEmpty; r++) PushToScrollback(_screen[r]);
                    }
                    _screen = CreateEmptyGrid(_rows, _cols);
                    _cursorRow = 0;
                    _cursorCol = 0;
                    _pendingWrap = false;
                }
                else if (jMode == 3)
                {
                    _scrollback.Clear();
                    _screen = CreateEmptyGrid(_rows, _cols);
                    _cursorRow = 0;
                    _cursorCol = 0;
                    _pendingWrap = false;
                }
                break;
            }

            case 'H': // Cursor Position (CUP - 1-based viewport row;col)
            case 'f':
                _cursorRow = Math.Clamp(GetParam(0, 1) - 1, 0, _rows - 1);
                _cursorCol = Math.Clamp(GetParam(1, 1) - 1, 0, _cols - 1);
                _pendingWrap = false;
                break;

            case 'A': // Cursor Up (CUU)
                _cursorRow = Math.Max(_scrollTop, _cursorRow - GetParam(0, 1));
                _pendingWrap = false;
                break;

            case 'B': // Cursor Down (CUD)
                _cursorRow = Math.Min(_scrollBottom, _cursorRow + GetParam(0, 1));
                _pendingWrap = false;
                break;

            case 'C': // Cursor Forward (CUF)
                _cursorCol = Math.Min(_cols - 1, _cursorCol + GetParam(0, 1));
                _pendingWrap = false;
                break;

            case 'D': // Cursor Backward (CUB)
                _cursorCol = Math.Max(0, _cursorCol - GetParam(0, 1));
                _pendingWrap = false;
                break;

            case 'E': // Cursor Next Line (CNL)
                _cursorRow = Math.Min(_rows - 1, _cursorRow + GetParam(0, 1));
                _cursorCol = 0;
                _pendingWrap = false;
                break;

            case 'F': // Cursor Previous Line (CPL)
                _cursorRow = Math.Max(0, _cursorRow - GetParam(0, 1));
                _cursorCol = 0;
                _pendingWrap = false;
                break;

            case 'G': // Cursor Horizontal Absolute (CHA)
                _cursorCol = Math.Clamp(GetParam(0, 1) - 1, 0, _cols - 1);
                _pendingWrap = false;
                break;

            case 'd': // Vertical Position Absolute (VPA)
                _cursorRow = Math.Clamp(GetParam(0, 1) - 1, 0, _rows - 1);
                _pendingWrap = false;
                break;

            case 'X': // Erase Characters (ECH)
            {
                int count = GetParam(0, 1);
                var row = _screen[_cursorRow];
                for (int c = _cursorCol; c < Math.Min(_cols, _cursorCol + count); c++)
                    row[c] = TerminalCell.Empty;
                break;
            }

            case 'P': // Delete Characters (DCH)
            {
                int count = Math.Min(GetParam(0, 1), _cols - _cursorCol);
                var row = _screen[_cursorRow];
                for (int c = _cursorCol; c < _cols - count; c++)
                    row[c] = row[c + count];
                for (int c = _cols - count; c < _cols; c++)
                    row[c] = TerminalCell.Empty;
                break;
            }

            case '@': // Insert Blank Characters (ICH)
            {
                int count = Math.Min(GetParam(0, 1), _cols - _cursorCol);
                var row = _screen[_cursorRow];
                for (int c = _cols - 1; c >= _cursorCol + count; c--)
                    row[c] = row[c - count];
                for (int c = _cursorCol; c < _cursorCol + count; c++)
                    row[c] = TerminalCell.Empty;
                break;
            }

            case 'L': // Insert Lines (IL)
            {
                if (_cursorRow >= _scrollTop && _cursorRow <= _scrollBottom)
                {
                    int count = Math.Min(GetParam(0, 1), _scrollBottom - _cursorRow + 1);
                    for (int r = _scrollBottom; r >= _cursorRow + count; r--)
                        _screen[r] = _screen[r - count];
                    for (int r = _cursorRow; r < _cursorRow + count; r++)
                        _screen[r] = CreateEmptyRow(_cols);
                }
                break;
            }

            case 'M': // Delete Lines (DL)
            {
                if (_cursorRow >= _scrollTop && _cursorRow <= _scrollBottom)
                {
                    int count = Math.Min(GetParam(0, 1), _scrollBottom - _cursorRow + 1);
                    for (int r = _cursorRow; r <= _scrollBottom - count; r++)
                        _screen[r] = _screen[r + count];
                    for (int r = _scrollBottom - count + 1; r <= _scrollBottom; r++)
                        _screen[r] = CreateEmptyRow(_cols);
                }
                break;
            }

            case 'S': // Scroll Up (SU)
                ScrollUpRegion(GetParam(0, 1));
                break;

            case 'T': // Scroll Down (SD)
                ScrollDownRegion(GetParam(0, 1));
                break;

            case 'r': // Set Scrolling Region (DECSTBM)
            {
                int top = Math.Clamp(GetParam(0, 1) - 1, 0, _rows - 1);
                int bottom = Math.Clamp(GetParam(1, _rows) - 1, top, _rows - 1);
                _scrollTop = top;
                _scrollBottom = bottom;
                _cursorRow = 0;
                _cursorCol = 0;
                _pendingWrap = false;
                break;
            }

            case 's': // Save Cursor
                _savedCursorRow = _cursorRow;
                _savedCursorCol = _cursorCol;
                break;

            case 'u': // Restore Cursor
                _cursorRow = Math.Clamp(_savedCursorRow, 0, _rows - 1);
                _cursorCol = Math.Clamp(_savedCursorCol, 0, _cols - 1);
                _pendingWrap = false;
                break;
        }
    }

    private void HandleSgrSequence(string[] parts)
    {
        if (parts.Length == 0 || (parts.Length == 1 && string.IsNullOrEmpty(parts[0])))
        {
            ResetSgr();
            return;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            if (string.IsNullOrEmpty(parts[i]))
            {
                ResetSgr();
                continue;
            }
            if (!int.TryParse(parts[i], out int code)) continue;

            if (code == 0) ResetSgr();
            else if (code == 1) _currentBold = true;
            else if (code == 7) _currentReverse = true;
            else if (code == 22) _currentBold = false;
            else if (code == 27) _currentReverse = false;
            else if (code == 39) _currentFgColor = DefaultFg;
            else if (code == 49) _currentBgColor = null;
            else if ((code == 38 || code == 48) && i + 1 < parts.Length)
            {
                bool isFg = code == 38;
                if (int.TryParse(parts[i + 1], out int mode))
                {
                    if (mode == 2 && i + 4 < parts.Length)
                    {
                        if (int.TryParse(parts[i + 2], out int r) &&
                            int.TryParse(parts[i + 3], out int g) &&
                            int.TryParse(parts[i + 4], out int b))
                        {
                            string hex = $"#{Math.Clamp(r, 0, 255):X2}{Math.Clamp(g, 0, 255):X2}{Math.Clamp(b, 0, 255):X2}";
                            if (isFg) _currentFgColor = hex; else _currentBgColor = hex;
                        }
                        i += 4;
                    }
                    else if (mode == 5 && i + 2 < parts.Length)
                    {
                        if (int.TryParse(parts[i + 2], out int n))
                        {
                            string hex = Map256Color(n);
                            if (isFg) _currentFgColor = hex; else _currentBgColor = hex;
                        }
                        i += 2;
                    }
                }
            }
            else if (code >= 40 && code <= 47)
            {
                _currentBgColor = MapStandardColor(code - 10);
            }
            else if (code >= 100 && code <= 107)
            {
                _currentBgColor = MapStandardColor(code - 10);
            }
            else
            {
                string? fg = MapStandardColor(code);
                if (fg != null) _currentFgColor = fg;
            }
        }
    }

    private void ResetSgr()
    {
        _currentFgColor = DefaultFg;
        _currentBgColor = null;
        _currentBold = false;
        _currentReverse = false;
    }

    private static string? MapStandardColor(int code)
    {
        return code switch
        {
            30 => "#1F2937",
            31 => "#EF4444",
            32 => "#10B981",
            33 => "#F59E0B",
            34 => "#3B82F6",
            35 => "#A855F7",
            36 => "#06B6D4",
            37 => "#F3F4F6",
            90 => "#6B7280",
            91 => "#F87171",
            92 => "#34D399",
            93 => "#FBBF24",
            94 => "#60A5FA",
            95 => "#C084FC",
            96 => "#22D3EE",
            97 => "#FFFFFF",
            _ => null
        };
    }

    private static string Map256Color(int n)
    {
        if (n < 0 || n > 255) return DefaultFg;

        if (n < 8)
        {
            return n switch
            {
                0 => "#000000",
                1 => "#CD0000",
                2 => "#00CD00",
                3 => "#CDCD00",
                4 => "#0000EE",
                5 => "#CD00CD",
                6 => "#00CDCD",
                _ => "#E5E5E5"
            };
        }
        if (n < 16)
        {
            return n switch
            {
                8 => "#7F7F7F",
                9 => "#FF0000",
                10 => "#00FF00",
                11 => "#FFFF00",
                12 => "#5C5CFF",
                13 => "#FF00FF",
                14 => "#00FFFF",
                _ => "#FFFFFF"
            };
        }

        if (n < 232)
        {
            int c = n - 16;
            int b = c % 6;
            int g = (c / 6) % 6;
            int r = c / 36;
            int rv = r > 0 ? (r * 40 + 55) : 0;
            int gv = g > 0 ? (g * 40 + 55) : 0;
            int bv = b > 0 ? (b * 40 + 55) : 0;
            return $"#{rv:X2}{gv:X2}{bv:X2}";
        }

        int gray = (n - 232) * 10 + 8;
        return $"#{gray:X2}{gray:X2}{gray:X2}";
    }
}
