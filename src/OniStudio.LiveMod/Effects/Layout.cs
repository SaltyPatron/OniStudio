#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace OniStudio.Live;

// Equal anonymous values share one key. The whole rectangle uses a fixed
// symbol width, including for layouts with more entries than the alphabet.
internal sealed class Layout
{
    // Keys must remain distinct in case-insensitive clients such as PowerShell.
    private const string Codes = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ!#$%&()*+,-/:;<=>@[]^_{|}~";
    private readonly Dictionary<object, int> palette = new Dictionary<object, int>();
    private readonly int[] cells;
    private readonly int x, y, width, height;

    internal Layout(int x, int y, int width, int height)
    {
        this.x = x; this.y = y; this.width = width; this.height = height;
        cells = new int[width * height];
    }

    internal void Add(int i, int j, object? value)
    {
        int key = -1; // visible, no fluid or pipe
        if (value != null && !palette.TryGetValue(value, out key))
        {
            key = palette.Count + 1;
            palette.Add(value, key);
        }
        cells[(j - y) * width + i - x] = key;
    }

    internal object Encode()
    {
        int symbolWidth = palette.Count <= Codes.Length ? 1 : 2;
        string Symbol(int n) => n <= 0 ? new string(n == 0 ? '?' : '.', symbolWidth)
            : symbolWidth == 1 ? Codes[n - 1].ToString()
            : string.Concat(Codes[(n - 1) / Codes.Length], Codes[(n - 1) % Codes.Length]);
        var legend = new Dictionary<string, object>();
        foreach (var pair in palette) legend.Add(Symbol(pair.Value), pair.Key);
        string[] rows = new string[height];
        var row = new StringBuilder(width * symbolWidth);
        for (int j = 0; j < height; j++)
        {
            row.Clear();
            for (int i = 0; i < width; i++) row.Append(Symbol(cells[j * width + i]));
            rows[height - j - 1] = row.ToString();
        }
        return new { x, y, width, height, topFirst = true, symbolWidth, legend, rows };
    }
}
