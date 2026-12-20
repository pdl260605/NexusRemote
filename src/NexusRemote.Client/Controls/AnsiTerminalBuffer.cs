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

    public TerminalCell(char c, string fgColor, bool isBold, string? bgColor = null)
    {
        Char = c;
        FgColor = fgColor;
        BgColor = bgColor;
        IsBold = isBold;
    }
}

public class AnsiTerminalBuffer
{
    private const int MaxHistory = 5000;
    private readonly object _lock = new();
    private readonly List<List<TerminalCell>> _rows = new();

    private string _currentFgColor = "#E5E7EB";
    private string? _currentBgColor = null;
    private bool _currentBold = false;
    private bool _currentReverse = false;
    private int _cursorCol = 0;
    private int _cursorRow = 0;
    private bool _cursorVisible = true;
    private string _pendingEscape = string.Empty;

    public int CursorCol { get { lock (_lock) return _cursorCol; } }
    public int CursorRow { get { lock (_lock) return _cursorRow; } }
    public bool IsCursorVisible { get { lock (_lock) return _cursorVisible; } }

    public event Action? BufferUpdated;

    public AnsiTerminalBuffer()
    {
        Clear();
    }

    public void Clear()
    {
        lock (_lock)
        {
            _rows.Clear();
            _rows.Add(new List<TerminalCell>());
            _cursorRow = 0;
            _cursorCol = 0;
            _currentFgColor = "#E5E7EB";
            _currentBgColor = null;
            _currentBold = false;
            _currentReverse = false;
            _cursorVisible = true;
            _pendingEscape = string.Empty;
        }
        BufferUpdated?.Invoke();
    }

    public int TotalRows { get { lock (_lock) return _rows.Count; } }

    public IReadOnlyList<List<TerminalSegment>> GetLines()
    {
        lock (_lock)
        {
            var result = new List<List<TerminalSegment>>(_rows.Count);
            for (int r = 0; r < _rows.Count; r++)
            {
                var cells = _rows[r];
                var segments = new List<TerminalSegment>();

                if (cells.Count > 0)
                {
                    var curColor = cells[0].FgColor;
                    var curBg = cells[0].BgColor;
                    var curBold = cells[0].IsBold;
                    var sb = new StringBuilder();
                    sb.Append(cells[0].Char);

                    for (int c = 1; c < cells.Count; c++)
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

                result.Add(segments);
            }

            return result;
        }
    }

    public string GetLineText(int row, bool trimEnd = false)
    {
        lock (_lock)
        {
            if (row < 0 || row >= _rows.Count) return string.Empty;
            var cells = _rows[row];
            var sb = new StringBuilder(cells.Count);
            foreach (var c in cells) sb.Append(c.Char);
            return trimEnd ? sb.ToString().TrimEnd() : sb.ToString();
        }
    }

    public string GetAllText()
    {
        lock (_lock)
        {
            var sb = new StringBuilder();
            for (int r = 0; r < _rows.Count; r++)
            {
                var cells = _rows[r];
                var lineSb = new StringBuilder(cells.Count);
                foreach (var c in cells) lineSb.Append(c.Char);
                sb.AppendLine(lineSb.ToString().TrimEnd());
            }
            return sb.ToString();
        }
    }

    public string GetSelectedText(int startRow, int startCol, int endRow, int endCol)
    {
        lock (_lock)
        {
            if (_rows.Count == 0) return string.Empty;

            if (startRow > endRow || (startRow == endRow && startCol > endCol))
            {
                (startRow, endRow) = (endRow, startRow);
                (startCol, endCol) = (endCol, startCol);
            }

            startRow = Math.Clamp(startRow, 0, _rows.Count - 1);
            endRow = Math.Clamp(endRow, 0, _rows.Count - 1);

            var sb = new StringBuilder();
            for (int r = startRow; r <= endRow; r++)
            {
                var line = _rows[r];
                if (line.Count == 0)
                {
                    if (r < endRow) sb.AppendLine();
                    continue;
                }

                int sc = (r == startRow) ? Math.Clamp(startCol, 0, line.Count) : 0;
                int ec = (r == endRow) ? Math.Clamp(endCol, 0, line.Count) : line.Count;

                if (sc < ec)
                {
                    for (int c = sc; c < ec; c++)
                    {
                        sb.Append(line[c].Char);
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
                            // Incomplete CSI across TCP packets: buffer for next chunk (cap at 64 chars)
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
                    // 3. Charset / 2-byte ESC sequences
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
                    else
                    {
                        i += 2;
                        continue;
                    }
                }

                // 4. Control Characters
                if (c == '\r')
                {
                    _cursorCol = 0;
                    i++;
                    continue;
                }
                if (c == '\n')
                {
                    MoveToNextLine();
                    i++;
                    continue;
                }
                if (c == '\b')
                {
                    if (_cursorCol > 0) _cursorCol--;
                    i++;
                    continue;
                }
                if (c == '\t')
                {
                    int nextTab = (_cursorCol / 8 + 1) * 8;
                    int spaces = nextTab - _cursorCol;
                    for (int s = 0; s < spaces; s++) WriteChar(' ');
                    i++;
                    continue;
                }
                if (c == '\a' || c < 32)
                {
                    i++;
                    continue;
                }

                // 5. Normal character
                WriteChar(c);
                i++;
            }
        }

        BufferUpdated?.Invoke();
    }

    private void WriteChar(char c)
    {
        EnsureRowExists(_cursorRow);
        var row = _rows[_cursorRow];

        string fg = _currentReverse ? (_currentBgColor ?? "#0C0C0C") : _currentFgColor;
        string? bg = _currentReverse ? _currentFgColor : _currentBgColor;
        var cell = new TerminalCell(c, fg, _currentBold, bg);

        if (_cursorCol < row.Count)
        {
            row[_cursorCol] = cell;
        }
        else
        {
            while (row.Count < _cursorCol)
            {
                row.Add(new TerminalCell(' ', "#E5E7EB", false));
            }
            row.Add(cell);
        }

        _cursorCol++;
    }

    private void MoveToNextLine()
    {
        _cursorRow++;
        EnsureRowExists(_cursorRow);
        _cursorCol = 0;

        if (_rows.Count > MaxHistory)
        {
            _rows.RemoveAt(0);
            _cursorRow = Math.Max(0, _cursorRow - 1);
        }
    }

    private void EnsureRowExists(int row)
    {
        while (_rows.Count <= row)
        {
            _rows.Add(new List<TerminalCell>());
        }
    }

    private void HandleCsiSequence(char command, string paramStr)
    {
        if (paramStr.StartsWith('?'))
        {
            string codeStr = paramStr.Substring(1);
            if (codeStr == "25")
            {
                _cursorVisible = (command == 'h');
            }
            return;
        }

        string[] parts = paramStr.Split(';', StringSplitOptions.RemoveEmptyEntries);

        switch (command)
        {
            case 'm':
                HandleSgrSequence(parts);
                break;

            case 'K':
                EnsureRowExists(_cursorRow);
                var row = _rows[_cursorRow];
                int mode = parts.Length > 0 && int.TryParse(parts[0], out int m) ? m : 0;

                if (mode == 0)
                {
                    if (_cursorCol < row.Count)
                    {
                        row.RemoveRange(_cursorCol, row.Count - _cursorCol);
                    }
                }
                else if (mode == 1)
                {
                    for (int c = 0; c <= Math.Min(_cursorCol, row.Count - 1); c++)
                    {
                        row[c] = new TerminalCell(' ', "#E5E7EB", false);
                    }
                }
                else if (mode == 2)
                {
                    row.Clear();
                }
                break;

            case 'J':
                int jMode = parts.Length > 0 && int.TryParse(parts[0], out int jm) ? jm : 0;
                if (jMode == 2 || jMode == 3)
                {
                    _rows.Clear();
                    _rows.Add(new List<TerminalCell>());
                    _cursorRow = 0;
                    _cursorCol = 0;
                }
                else if (jMode == 0)
                {
                    EnsureRowExists(_cursorRow);
                    var curRow = _rows[_cursorRow];
                    if (_cursorCol < curRow.Count)
                        curRow.RemoveRange(_cursorCol, curRow.Count - _cursorCol);
                    for (int r = _cursorRow + 1; r < _rows.Count; r++)
                        _rows[r].Clear();
                }
                break;

            case 'H':
            case 'f':
                int rowPos = parts.Length > 0 && int.TryParse(parts[0], out int pr) ? Math.Max(0, pr - 1) : 0;
                int colPos = parts.Length > 1 && int.TryParse(parts[1], out int pc) ? Math.Max(0, pc - 1) : 0;
                _cursorRow = rowPos;
                _cursorCol = colPos;
                EnsureRowExists(_cursorRow);
                break;

            case 'A':
                int up = parts.Length > 0 && int.TryParse(parts[0], out int u) ? Math.Max(1, u) : 1;
                _cursorRow = Math.Max(0, _cursorRow - up);
                break;

            case 'B':
                int down = parts.Length > 0 && int.TryParse(parts[0], out int d) ? Math.Max(1, d) : 1;
                _cursorRow += down;
                EnsureRowExists(_cursorRow);
                break;

            case 'C':
                int fwd = parts.Length > 0 && int.TryParse(parts[0], out int f) ? Math.Max(1, f) : 1;
                _cursorCol += fwd;
                break;

            case 'D':
                int back = parts.Length > 0 && int.TryParse(parts[0], out int b) ? Math.Max(1, b) : 1;
                _cursorCol = Math.Max(0, _cursorCol - back);
                break;

            case 'G':
                int absCol = parts.Length > 0 && int.TryParse(parts[0], out int ac) ? Math.Max(0, ac - 1) : 0;
                _cursorCol = absCol;
                break;

            case 'd':
                int absRow = parts.Length > 0 && int.TryParse(parts[0], out int ar) ? Math.Max(0, ar - 1) : 0;
                _cursorRow = absRow;
                EnsureRowExists(_cursorRow);
                break;

            case 'X':
                int xCount = parts.Length > 0 && int.TryParse(parts[0], out int xc) ? Math.Max(1, xc) : 1;
                EnsureRowExists(_cursorRow);
                var xRow = _rows[_cursorRow];
                for (int c = _cursorCol; c < Math.Min(_cursorCol + xCount, xRow.Count); c++)
                {
                    xRow[c] = new TerminalCell(' ', "#E5E7EB", false);
                }
                break;
        }
    }

    private void HandleSgrSequence(string[] parts)
    {
        if (parts.Length == 0)
        {
            ResetSgr();
            return;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out int code)) continue;

            if (code == 0)
            {
                ResetSgr();
            }
            else if (code == 1) _currentBold = true;
            else if (code == 7) _currentReverse = true;
            else if (code == 22) _currentBold = false;
            else if (code == 27) _currentReverse = false;
            else if (code == 39) _currentFgColor = "#E5E7EB";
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
        _currentFgColor = "#E5E7EB";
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
        if (n < 0 || n > 255) return "#E5E7EB";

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
