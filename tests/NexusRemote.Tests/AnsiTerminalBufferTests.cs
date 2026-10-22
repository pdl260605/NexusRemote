using System;
using System.Linq;
using NexusRemote.Client.Controls;
using Xunit;

namespace NexusRemote.Tests;

public class AnsiTerminalBufferTests
{
    [Fact]
    public void PlainText_AppendsLinesCorrectly()
    {
        var buffer = new AnsiTerminalBuffer();
        buffer.AppendText("Hello World\r\nSecond Line\r\n");

        var lines = buffer.GetLines();
        Assert.True(lines.Count >= 2);
        string all = buffer.GetAllText();
        Assert.Contains("Hello World", all);
        Assert.Contains("Second Line", all);
    }

    [Fact]
    public void AnsiColors_ParsesColorAttributesCorrectly()
    {
        var buffer = new AnsiTerminalBuffer();
        // Green text "\x1b[32mSUCCESS\x1b[0m"
        buffer.AppendText("\x1b[32mSUCCESS\x1b[0m");

        var lines = buffer.GetLines();
        Assert.NotEmpty(lines);
        var line0 = lines[0];
        Assert.NotEmpty(line0);

        var greenSeg = line0.FirstOrDefault(s => s.Text.Contains("SUCCESS"));
        Assert.NotNull(greenSeg);
        Assert.Equal("#10B981", greenSeg.Color); // Green hex
    }

    [Fact]
    public void CarriageReturn_And_EraseInLine_OverwritesCorrectly()
    {
        var buffer = new AnsiTerminalBuffer();
        // Progress bar simulation: "Loading 10%\rLoading 50%"
        buffer.AppendText("Loading 10%\rLoading 50%");

        string all = buffer.GetAllText();
        Assert.Contains("Loading 50%", all);
        // Verify that GetLines() contains only "Loading 50%" and not "Loading 10%Loading 50%"
        var lineText = buffer.GetLineText(0);
        Assert.Equal("Loading 50%", lineText);
    }

    [Fact]
    public void PromptRedraw_DoesNotDuplicateOrOverlap()
    {
        var buffer = new AnsiTerminalBuffer();
        // PSReadLine redraw line simulation: prompt + command, then \r + prompt + \x1b[K
        buffer.AppendText("PS C:\\Users> cd foo");
        buffer.AppendText("\rPS C:\\Users> \x1b[K");

        var lineText = buffer.GetLineText(0);
        Assert.Equal("PS C:\\Users> ", lineText);
    }

    [Fact]
    public void TrueColor_ParsesRgbHexCorrectly()
    {
        var buffer = new AnsiTerminalBuffer();
        buffer.AppendText("\x1b[38;2;255;128;64mORANGE_TEXT\x1b[0m");

        var lines = buffer.GetLines();
        var seg = lines[0].First();
        Assert.Equal("ORANGE_TEXT", seg.Text);
        Assert.Equal("#FF8040", seg.Color);
    }

    [Fact]
    public void Selection_ExtractsCorrectSubstring()
    {
        var buffer = new AnsiTerminalBuffer();
        buffer.AppendText("First Line\r\nSecond Line\r\nThird Line");

        // Select "Second"
        string sel = buffer.GetSelectedText(1, 0, 1, 6);
        Assert.Equal("Second", sel);

        // Multi-line selection: "Line\r\nSecond"
        string multi = buffer.GetSelectedText(0, 6, 1, 6);
        Assert.Equal("Line\r\nSecond", multi.Replace("\r\n", "\n").Replace("\n", "\r\n"));
    }
}

