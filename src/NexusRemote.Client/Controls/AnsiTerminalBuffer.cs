using System;
using System.Collections.Generic;
using System.Text;

namespace NexusRemote.Client.Controls;

public class TerminalSegment
{
    public string Text { get; set; } = string.Empty;
    public string Color { get; set; } = "#E5E7EB"; // Default text color
    public bool IsBold { get; set; }
}

public struct TerminalCell
{
    public char Char;
    public string FgColor;
    public bool IsBold;

    public TerminalCell(char c, string fgColor, bool isBold)
    {
        Char = c;
        FgColor = fgColor;
        IsBold = isBold;
    }
}

public class AnsiTerminalBuffer
{
    private const int MaxHistory = 5000;
    private readonly List<List<TerminalCell>> _rows = new();

    private string _currentFgColor = "#E5E7EB";
    private bool _currentBold = false;
    private int _cursorCol = 0;
    private int _cursorRow = 0;
    private bool _cursorVisible = true;

    public int CursorCol => _cursorCol;
    public int CursorRow => _cursorRow;
    public bool IsCursorVisible => _cursorVisible;

    public event Action? BufferUpdated;

    public AnsiTerminalBuffer()
    {
        Clear();
    }

    public void Clear()
    {
        _rows.Clear();
        _rows.Add(new List<TerminalCell>());
        _cursorRow = 0;
        _cursorCol = 0;
        _currentFgColor = "#E5E7EB";
        _currentBold = false;
        _cursorVisible = true;
        BufferUpdated?.Invoke();
    }

    public int TotalRows => _rows.Count;

    public IReadOnlyList<List<TerminalSegment>> GetLines()
    {
        var result = new List<List<TerminalSegment>>(_rows.Count);
        for (int r = 0; r < _rows.Count; r++)
        {
            var cells = _rows[r];
            var segments = new List<TerminalSegment>();

            if (cells.Count > 0)
            {
                var curColor = cells[0].FgColor;
                var curBold = cells[0].IsBold;
                var sb = new StringBuilder();
                sb.Append(cells[0].Char);

                for (int c = 1; c < cells.Count; c++)
                {
                    if (cells[c].FgColor == curColor && cells[c].IsBold == curBold)
                    {
                        sb.Append(cells[c].Char);
                    }
                    else
                    {
                        segments.Add(new TerminalSegment
                        {
                            Text = sb.ToString(),
                            Color = curColor,
                            IsBold = curBold
                        });
                        sb.Clear();
                        sb.Append(cells[c].Char);
                        curColor = cells[c].FgColor;
                        curBold = cells[c].IsBold;
                    }
                }

                if (sb.Length > 0)
                {
                    segments.Add(new TerminalSegment
                    {
                        Text = sb.ToString(),
                        Color = curColor,
                        IsBold = curBold
                    });
                }
            }

            result.Add(segments);
        }

        return result;
    }

    public string GetLineText(int row, bool trimEnd = false)
    {
        if (row < 0 || row >= _rows.Count) return string.Empty;
        var cells = _rows[row];
        var sb = new StringBuilder(cells.Count);
        foreach (var c in cells) sb.Append(c.Char);
        return trimEnd ? sb.ToString().TrimEnd() : sb.ToString();
    }

    public string GetAllText()
    {
        var sb = new StringBuilder();
        for (int r = 0; r < _rows.Count; r++)
        {
            sb.AppendLine(GetLineText(r, trimEnd: true));
        }
        return sb.ToString();
    }


    public string GetSelectedText(int startRow, int startCol, int endRow, int endCol)
    {
        if (_rows.Count == 0) return string.Empty;

        // Normalize ordering: start should be before end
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

    public void AppendText(string ansiText)
    {
        if (string.IsNullOrEmpty(ansiText)) return;

        int i = 0;
        int len = ansiText.Length;

        while (i < len)
        {
            char c = ansiText[i];

            // 1. CSI Sequence: ESC [
            if (c == '\x1b' && i + 1 < len && ansiText[i + 1] == '[')
            {
                int endIdx = i + 2;
                while (endIdx < len && !char.IsLetter(ansiText[endIdx]) && ansiText[endIdx] != '~' && ansiText[endIdx] != '@')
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
                    break;
                }
            }
            // 2. OSC Sequence: ESC ]
            else if (c == '\x1b' && i + 1 < len && ansiText[i + 1] == ']')
            {
                i += 2;
                while (i < len && ansiText[i] != '\x07' && ansiText[i] != '\x1b') i++;
                if (i < len && ansiText[i] == '\x1b' && i + 1 < len && ansiText[i + 1] == '\\') i += 2;
                else if (i < len && ansiText[i] == '\x07') i++;
                continue;
            }
            // 3. Other ESC sequences
            else if (c == '\x1b')
            {
                i++;
                if (i < len && (ansiText[i] == '(' || ansiText[i] == ')'))
                {
                    i += 2; // Character set designations like ESC ( B
                }
                continue;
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
            if (c == '\a') // Bell
            {
                i++;
                continue;
            }
            if (c < 32)
            {
                i++;
                continue;
            }

            // 5. Normal character
            WriteChar(c);
            i++;
        }

        BufferUpdated?.Invoke();
    }

    private void WriteChar(char c)
    {
        EnsureRowExists(_cursorRow);
        var row = _rows[_cursorRow];

        var cell = new TerminalCell(c, _currentFgColor, _currentBold);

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
        // Handle private sequences like ?25h, ?25l (cursor visibility)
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
            case 'm': // SGR Formatting & Colors
                HandleSgrSequence(parts);
                break;

            case 'K': // Erase in line
                EnsureRowExists(_cursorRow);
                var row = _rows[_cursorRow];
                int mode = parts.Length > 0 && int.TryParse(parts[0], out int m) ? m : 0;

                if (mode == 0) // Clear from cursor to end of line
                {
                    if (_cursorCol < row.Count)
                    {
                        row.RemoveRange(_cursorCol, row.Count - _cursorCol);
                    }
                }
                else if (mode == 1) // Clear from start of line to cursor
                {
                    for (int c = 0; c <= Math.Min(_cursorCol, row.Count - 1); c++)
                    {
                        row[c] = new TerminalCell(' ', "#E5E7EB", false);
                    }
                }
                else if (mode == 2) // Clear entire line
                {
                    row.Clear();
                }
                break;

            case 'J': // Erase in display
                int jMode = parts.Length > 0 && int.TryParse(parts[0], out int jm) ? jm : 0;
                if (jMode == 2 || jMode == 3)
                {
                    Clear();
                }
                break;

            case 'H': // Cursor position (1-based row;col)
            case 'f':
                int r = parts.Length > 0 && int.TryParse(parts[0], out int pr) ? Math.Max(0, pr - 1) : 0;
                int col = parts.Length > 1 && int.TryParse(parts[1], out int pc) ? Math.Max(0, pc - 1) : 0;
                _cursorRow = r;
                _cursorCol = col;
                EnsureRowExists(_cursorRow);
                break;

            case 'A': // Cursor Up
                int up = parts.Length > 0 && int.TryParse(parts[0], out int u) ? u : 1;
                _cursorRow = Math.Max(0, _cursorRow - up);
                break;

            case 'B': // Cursor Down
                int down = parts.Length > 0 && int.TryParse(parts[0], out int d) ? d : 1;
                _cursorRow += down;
                EnsureRowExists(_cursorRow);
                break;

            case 'C': // Cursor Forward
                int fwd = parts.Length > 0 && int.TryParse(parts[0], out int f) ? f : 1;
                _cursorCol += fwd;
                break;

            case 'D': // Cursor Backward
                int back = parts.Length > 0 && int.TryParse(parts[0], out int b) ? b : 1;
                _cursorCol = Math.Max(0, _cursorCol - back);
                break;

            case 'G': // Cursor Horizontal Absolute (1-based column)
                int absCol = parts.Length > 0 && int.TryParse(parts[0], out int ac) ? Math.Max(0, ac - 1) : 0;
                _cursorCol = absCol;
                break;

            case 'd': // Cursor Vertical Absolute (1-based row)
                int absRow = parts.Length > 0 && int.TryParse(parts[0], out int ar) ? Math.Max(0, ar - 1) : 0;
                _cursorRow = absRow;
                EnsureRowExists(_cursorRow);
                break;

            case 'X': // Erase Characters (replace with space without moving cursor)
                int xCount = parts.Length > 0 && int.TryParse(parts[0], out int xc) ? xc : 1;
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
        if (parts.Length == 0 || parts[0] == "0" || parts[0] == "")
        {
            _currentFgColor = "#E5E7EB";
            _currentBold = false;
            return;
        }

        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out int code)) continue;

            if (code == 0)
            {
                _currentFgColor = "#E5E7EB";
                _currentBold = false;
            }
            else if (code == 1)
            {
                _currentBold = true;
            }
            else if (code == 22)
            {
                _currentBold = false;
            }
            else if (code == 39)
            {
                _currentFgColor = "#E5E7EB"; // Default FG
            }
            else if (code == 38 && i + 1 < parts.Length)
            {
                // Extended foreground colors
                if (int.TryParse(parts[i + 1], out int mode))
                {
                    // 24-bit TrueColor: 38;2;r;g;b
                    if (mode == 2 && i + 4 < parts.Length)
                    {
                        if (int.TryParse(parts[i + 2], out int r) &&
                            int.TryParse(parts[i + 3], out int g) &&
                            int.TryParse(parts[i + 4], out int b))
                        {
                            _currentFgColor = $"#{Math.Clamp(r, 0, 255):X2}{Math.Clamp(g, 0, 255):X2}{Math.Clamp(b, 0, 255):X2}";
                        }
                        i += 4;
                    }
                    // 256-color palette: 38;5;n
                    else if (mode == 5 && i + 2 < parts.Length)
                    {
                        if (int.TryParse(parts[i + 2], out int n))
                        {
                            _currentFgColor = Map256Color(n);
                        }
                        i += 2;
                    }
                }
            }
            else
            {
                ApplyStandardSgrCode(code);
            }
        }
    }

    private void ApplyStandardSgrCode(int code)
    {
        switch (code)
        {
            // Standard FG Colors (30-37)
            case 30: _currentFgColor = "#1F2937"; break; // Black
            case 31: _currentFgColor = "#EF4444"; break; // Red
            case 32: _currentFgColor = "#10B981"; break; // Green
            case 33: _currentFgColor = "#F59E0B"; break; // Yellow
            case 34: _currentFgColor = "#3B82F6"; break; // Blue
            case 35: _currentFgColor = "#A855F7"; break; // Magenta
            case 36: _currentFgColor = "#06B6D4"; break; // Cyan
            case 37: _currentFgColor = "#F3F4F6"; break; // White

            // Bright FG Colors (90-97)
            case 90: _currentFgColor = "#6B7280"; break; // Bright Black (Gray)
            case 91: _currentFgColor = "#F87171"; break; // Bright Red
            case 92: _currentFgColor = "#34D399"; break; // Bright Green
            case 93: _currentFgColor = "#FBBF24"; break; // Bright Yellow
            case 94: _currentFgColor = "#60A5FA"; break; // Bright Blue
            case 95: _currentFgColor = "#C084FC"; break; // Bright Magenta
            case 96: _currentFgColor = "#22D3EE"; break; // Bright Cyan
            case 97: _currentFgColor = "#FFFFFF"; break; // Bright White
        }
    }

    private static string Map256Color(int n)
    {
        if (n < 0 || n > 255) return "#E5E7EB";

        // Standard 16 colors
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

        // 6x6x6 color cube: 16 + 36*r + 6*g + b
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

        // Grayscale ramp: 232..255 (24 steps)
        int gray = (n - 232) * 10 + 8;
        return $"#{gray:X2}{gray:X2}{gray:X2}";
    }
}
