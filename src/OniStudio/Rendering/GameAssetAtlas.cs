using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OniSave.Assets;
using OniSave.Host;
using OniSave.Sim;

namespace OniStudio.Rendering;

/// <summary>
/// Extracts and caches real high-resolution ONI visual assets directly from the player's local
/// <c>sharedassets0.assets</c> + <c>.resS</c>:
/// <list type="bullet">
/// <item>Seamless 128×128 world terrain textures (32×32 px/cell tiled over 4×4 cells) from ONI's 1024×1024 rock/mineral textures.</item>
/// <item>Authentic liquid and gas colors sampled from <c>liquid_icons</c> and <c>gas_icons</c> atlases.</item>
/// <item>On-demand KAnim entity sprites (<c>BitmapSource</c>) for buildings, geysers, plants, critters, and duplicants.</item>
/// </list>
/// </summary>
public sealed class GameAssetAtlas : IDisposable
{
    public const int TileSize = 128; // 4×4 cells at 32 px/cell seamless world tiling
    private const int CacheVersion = 2;

    private static readonly Lock Gate = new();
    private static GameAssetAtlas? _current;

    private readonly Dictionary<int, byte[]> _terrainTiles; // BGRA32 TileSize×TileSize per element hash
    private readonly Dictionary<int, uint> _elementColors;  // 0xAARRGGBB representative color per element hash
    private readonly ConcurrentDictionary<string, BitmapSource?> _entitySprites = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (KAnimBuild Build, byte[] Pixels, int Width, int Height)> _swapSheets = new(StringComparer.OrdinalIgnoreCase);
    private UnityAssetArchive? _liveArchive;
    private readonly Lock _archiveLock = new();

    private GameAssetAtlas(Dictionary<int, byte[]> terrainTiles, Dictionary<int, uint> elementColors)
    {
        _terrainTiles = terrainTiles;
        _elementColors = elementColors;
    }

    public static GameAssetAtlas Current
    {
        get
        {
            lock (Gate)
            {
                return _current ??= new GameAssetAtlas([], []);
            }
        }
    }

    public int TerrainTileCount => _terrainTiles.Count;

    public int ColorCount => _elementColors.Count;

    public static void Use(GameAssetAtlas atlas)
    {
        lock (Gate)
        {
            _current?.Dispose();
            _current = atlas;
        }
    }

    public void Dispose()
    {
        lock (_archiveLock)
        {
            _liveArchive?.Dispose();
            _liveArchive = null;
        }
    }

    public bool TryGetTerrainTile(int elementHash, out byte[] pixels) =>
        _terrainTiles.TryGetValue(elementHash, out pixels!);

    public uint GetElementColor(int elementHash, string kind = "")
    {
        if (_elementColors.TryGetValue(elementHash, out uint argb))
        {
            return argb;
        }

        return kind switch
        {
            "Gas" => 0xFF4C7A96,
            "Liquid" => 0xFF2B7BB9,
            "Vacuum" => 0xFF10151C,
            _ => 0xFF5D6570,
        };
    }

    /// <summary>
    /// Extracts a crisp, frozen <see cref="BitmapSource"/> sprite for any ONI prefab (building, geyser,
    /// plant, critter, etc.) directly from the installed <c>sharedassets0.assets</c> KAnim data.
    /// </summary>
    public BitmapSource? GetEntitySprite(string prefabId, GameCatalog catalog)
    {
        if (string.IsNullOrWhiteSpace(prefabId))
        {
            return null;
        }

        return _entitySprites.GetOrAdd(prefabId, id => LoadEntitySprite(id, catalog));
    }

    private BitmapSource? LoadEntitySprite(string prefabId, GameCatalog catalog)
    {
        string? stem = null;
        if (catalog.TryGetPrefabAnim(prefabId, out string mapped))
        {
            stem = mapped;
        }
        else if (prefabId.StartsWith("GeyserGeneric_", StringComparison.Ordinal))
        {
            string shortId = prefabId["GeyserGeneric_".Length..];
            if (catalog.TryGetPrefabAnim(shortId, out string gMapped))
            {
                stem = gMapped;
            }
        }
        else if (prefabId is "Minion" or "BionicMinion")
        {
            stem = "head_swap_kanim".Replace("_kanim", "");
        }

        if (string.IsNullOrEmpty(stem))
        {
            stem = ToSnake(prefabId);
        }

        lock (_archiveLock)
        {
            _liveArchive ??= UnityAssetArchive.OpenDefault();
            if (_liveArchive == null)
            {
                return null;
            }

            if (!_liveArchive.TextAssets.TryGetValue(stem + "_build", out AssetObjectRef buildObj))
            {
                return null;
            }

            byte[] buildBytes = _liveArchive.ReadTextAssetBytes(buildObj);
            if (!KAnimBuild.TryRead(buildBytes, out KAnimBuild? build) || build == null || build.Symbols.Count == 0)
            {
                return null;
            }

            // Pick the best representative symbol: prefer "ui" or "place" or largest bounding-box frame
            KAnimSymbol? chosen = build.Symbols.FirstOrDefault(s =>
                s.Frames.Count > 0 && s.Name.Equals("ui", StringComparison.OrdinalIgnoreCase));
            chosen ??= build.Symbols.FirstOrDefault(s =>
                s.Frames.Count > 0 && s.Name.Equals("place", StringComparison.OrdinalIgnoreCase));
            chosen ??= build.Symbols
                .Where(s => s.Frames.Count > 0 && !s.Name.Contains("shadow", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(s => MathF.Abs((s.Frames[0].U1 - s.Frames[0].U0) * (s.Frames[0].V1 - s.Frames[0].V0)))
                .FirstOrDefault();

            if (chosen == null || chosen.Frames.Count == 0)
            {
                return null;
            }

            KAnimFrame frame = chosen.Frames[0];
            string texName = $"{stem}_{frame.ImageIndex}";
            if (!_liveArchive.Textures.ContainsKey(texName))
            {
                texName = stem + "_0";
            }

            if (!_liveArchive.TryDecodeTexture(texName, out byte[]? atlasPixels, out int atlasW, out int atlasH) || atlasPixels == null)
            {
                return null;
            }

            return CropSprite(atlasPixels, atlasW, atlasH, frame);
        }
    }

    /// <summary>
    /// Composites a live Duplicant portrait (head shape, eyes, mouth, hair, and optional hat) directly from
    /// the local ONI install's <c>head_swap</c>, <c>hair_swap</c>, and <c>hat_swap</c> KAnim assets.
    /// </summary>
    public BitmapSource? RenderDuplicantPortrait(int headShape, int eyes, int mouth, int hair, string? hat)
    {
        try
        {
            BitmapSource? headBmp = GetSwapSymbol("head_swap", $"headshape_{Math.Max(1, headShape):D3}");
            if (headBmp == null) return null;

            bool hasHat = !string.IsNullOrWhiteSpace(hat);
            BitmapSource? eyesBmp = GetSwapSymbol("head_swap", $"eyes_{Math.Max(1, eyes):D3}");
            BitmapSource? mouthBmp = GetSwapSymbol("head_swap", $"mouth_{Math.Max(1, mouth):D3}");
            BitmapSource? hairBmp = hasHat
                ? GetSwapSymbol("hair_swap", $"hat_hair_{Math.Max(1, hair):D3}") ?? GetSwapSymbol("hair_swap", $"hair_{Math.Max(1, hair):D3}")
                : GetSwapSymbol("hair_swap", $"hair_{Math.Max(1, hair):D3}");
            BitmapSource? hatBmp = hasHat ? GetSwapSymbol("hat_swap", hat!.Trim()) : null;

            const int size = 128;
            const double scale = 0.85;
            var visual = new DrawingVisual();
            using (DrawingContext dc = visual.RenderOpen())
            {
                void DrawPart(BitmapSource? bmp, double cx, double cy, double partScale)
                {
                    if (bmp == null) return;
                    double w = bmp.PixelWidth * partScale;
                    double h = bmp.PixelHeight * partScale;
                    dc.DrawImage(bmp, new Rect(cx - w * 0.5, cy - h * 0.5, w, h));
                }

                // Soft circular portrait backdrop
                dc.DrawEllipse(
                    new SolidColorBrush(Color.FromArgb(64, 52, 72, 102)),
                    new Pen(new SolidColorBrush(Color.FromArgb(110, 118, 154, 198)), 1.5),
                    new Point(size * 0.5, size * 0.5),
                    58, 58);

                DrawPart(headBmp, 64, 72, scale);
                DrawPart(eyesBmp, 64, 70, scale);
                DrawPart(mouthBmp, 64, 87, scale);
                DrawPart(hairBmp, 64, 52, scale);
                DrawPart(hatBmp, 64, 34, 0.72);
            }

            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }
        catch
        {
            return null;
        }
    }

    private BitmapSource? GetSwapSymbol(string sheetStem, string symbolName)
    {
        string cacheKey = $"__swap:{sheetStem}:{symbolName}";
        return _entitySprites.GetOrAdd(cacheKey, _ =>
        {
            lock (_archiveLock)
            {
                if (!_swapSheets.TryGetValue(sheetStem, out var sheet))
                {
                    _liveArchive ??= UnityAssetArchive.OpenDefault();
                    if (_liveArchive == null) return null;

                    string buildName = sheetStem + "_build";
                    string texName = sheetStem + "_0";
                    if (!_liveArchive.TextAssets.TryGetValue(buildName, out AssetObjectRef buildRef)) return null;
                    byte[]? buildBytes = _liveArchive.ReadTextAssetBytes(buildRef);
                    if (buildBytes == null || !KAnimBuild.TryRead(buildBytes, out KAnimBuild? build) || build == null) return null;
                    if (!_liveArchive.TryDecodeTexture(texName, out byte[]? pixels, out int w, out int h) || pixels == null) return null;

                    sheet = (build, pixels, w, h);
                    _swapSheets[sheetStem] = sheet;
                }

                KAnimSymbol? sym = sheet.Build.Symbols.FirstOrDefault(s =>
                    s.Frames.Count > 0 && s.Name.Equals(symbolName, StringComparison.OrdinalIgnoreCase));
                if (sym == null) return null;

                foreach (KAnimFrame frame in sym.Frames)
                {
                    BitmapSource? bmp = CropSprite(sheet.Pixels, sheet.Width, sheet.Height, frame);
                    if (bmp != null) return bmp;
                }

                return null;
            }
        });
    }

    private static BitmapSource? CropSprite(byte[] pixels, int atlasW, int atlasH, KAnimFrame frame)
    {
        if (atlasW <= 1 || atlasH <= 1 || pixels.Length < (long)atlasW * atlasH * 4) return null;
        if (!float.IsFinite(frame.U0) || !float.IsFinite(frame.U1) || !float.IsFinite(frame.V0) || !float.IsFinite(frame.V1)) return null;

        // KAnim BILD UV coordinates are top-down (V=0 at top, V=1 at bottom), while decoded Unity DXT buffers
        // store row 0 at the bottom. Convert top-down Y directly to Unity buffer row once (avoiding double Y-flip).
        int x0 = Math.Clamp((int)MathF.Floor(MathF.Min(frame.U0, frame.U1) * atlasW), 0, atlasW - 1);
        int x1 = Math.Clamp((int)MathF.Ceiling(MathF.Max(frame.U0, frame.U1) * atlasW), x0 + 1, atlasW);
        int y0 = Math.Clamp((int)MathF.Floor(MathF.Min(frame.V0, frame.V1) * atlasH), 0, atlasH - 1);
        int y1 = Math.Clamp((int)MathF.Ceiling(MathF.Max(frame.V0, frame.V1) * atlasH), y0 + 1, atlasH);
        int w = x1 - x0;
        int h = y1 - y0;
        if (w <= 1 || h <= 1 || w > 1024 || h > 1024)
        {
            return null;
        }

        // Unity textures are bottom-up in DXT buffers (row 0 = bottom), so flip vertically while cropping
        var cropped = new byte[w * h * 4];
        bool anyOpaque = false;
        for (int dy = 0; dy < h; dy++)
        {
            int srcY = atlasH - 1 - (y0 + dy);
            if ((uint)srcY >= (uint)atlasH) continue;
            int srcRow = srcY * atlasW * 4;
            int dstRow = dy * w * 4;
            for (int dx = 0; dx < w; dx++)
            {
                int s = srcRow + ((x0 + dx) * 4);
                int d = dstRow + (dx * 4);
                byte a = pixels[s + 3];
                if (a > 16) anyOpaque = true;
                cropped[d] = pixels[s];
                cropped[d + 1] = pixels[s + 1];
                cropped[d + 2] = pixels[s + 2];
                cropped[d + 3] = a;
            }
        }

        if (!anyOpaque)
        {
            return null;
        }

        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, cropped, w * 4);
        bmp.Freeze();
        return bmp;
    }

    public static GameAssetAtlas BuildFromInstall(ElementCatalog elements, string? install = null)
    {
        var tiles = new Dictionary<int, byte[]>();
        var colors = new Dictionary<int, uint>();
        install ??= GameAssemblies.FindInstall();
        if (install == null)
        {
            return new GameAssetAtlas(tiles, colors);
        }

        var stemsByElem = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "gas_icons_build",
            "gas_icons_0",
            "liquid_icons_build",
            "liquid_icons_0",
        };

        foreach (ElementMember member in elements.Members)
        {
            List<string> stems = CandidateStems(member.Name);
            stemsByElem[member.Name] = stems;
            foreach (string stem in stems)
            {
                wanted.Add(stem);             // Seamless 1024×1024 terrain Texture2D!
                wanted.Add(stem + "_build");  // Fallback KAnim build
                wanted.Add(stem + "_0");      // Fallback KAnim sprite sheet
            }
        }

        using UnityAssetArchive? archive = UnityAssetArchive.Open(install, wanted);
        if (archive == null)
        {
            return new GameAssetAtlas(tiles, colors);
        }

        var gasColors = ReadIconAtlasColors(archive, "gas_icons_build", "gas_icons_0");
        var liquidColors = ReadIconAtlasColors(archive, "liquid_icons_build", "liquid_icons_0");
        var decodedSeamless = new Dictionary<string, (byte[] Tile, uint AvgColor)>(StringComparer.OrdinalIgnoreCase);

        foreach (ElementMember member in elements.Members)
        {
            List<string> stems = stemsByElem[member.Name];
            string compact = member.Name.ToLowerInvariant();

            if (member.Kind == "Vacuum")
            {
                colors[member.Hash] = 0xFF0E131A;
                continue;
            }

            if (member.Kind == "Gas")
            {
                uint c = FirstColor(gasColors, compact, stems) ?? FallbackElementColor(member.Name, member.Kind);
                colors[member.Hash] = c;
                continue;
            }

            if (member.Kind == "Liquid")
            {
                uint c = FirstColor(liquidColors, compact, stems) ?? FallbackElementColor(member.Name, member.Kind);
                colors[member.Hash] = c;
                continue;
            }

            // Solid elements: prioritize ONI's actual seamless 1024×1024 world terrain textures!
            bool foundTile = false;
            foreach (string stem in stems)
            {
                if (decodedSeamless.TryGetValue(stem, out var cached))
                {
                    tiles[member.Hash] = cached.Tile;
                    colors[member.Hash] = cached.AvgColor;
                    foundTile = true;
                    break;
                }

                if (archive.TryDecodeTexture(stem, out byte[]? raw, out int w, out int h) && raw != null && w >= 64 && h >= 64)
                {
                    byte[] tile = DownsampleSeamless(raw, w, h, TileSize, out uint avg);
                    decodedSeamless[stem] = (tile, avg);
                    tiles[member.Hash] = tile;
                    colors[member.Hash] = avg;
                    foundTile = true;
                    break;
                }
            }

            if (!foundTile)
            {
                // Fallback to KAnim chunk sprite tiled smoothly
                foreach (string stem in stems)
                {
                    if (TryExtractKAnimTile(archive, stem, out byte[]? tile, out uint avg) && tile != null)
                    {
                        tiles[member.Hash] = tile;
                        colors[member.Hash] = avg;
                        foundTile = true;
                        break;
                    }
                }
            }

            if (!foundTile)
            {
                colors[member.Hash] = FallbackElementColor(member.Name, member.Kind);
            }
        }

        return new GameAssetAtlas(tiles, colors);
    }

    public static GameAssetAtlas? TryReadCache(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            if (reader.ReadInt32() != CacheVersion) return null;
            int tileSize = reader.ReadInt32();
            if (tileSize != TileSize) return null;

            int colorCount = reader.ReadInt32();
            if (colorCount < 0 || colorCount > 50_000) return null;
            var colors = new Dictionary<int, uint>(colorCount);
            for (int i = 0; i < colorCount; i++)
            {
                int hash = reader.ReadInt32();
                uint argb = reader.ReadUInt32();
                colors[hash] = argb;
            }

            int tileCount = reader.ReadInt32();
            if (tileCount < 0 || tileCount > 5_000) return null;
            int tileBytes = TileSize * TileSize * 4;
            var tiles = new Dictionary<int, byte[]>(tileCount);
            for (int i = 0; i < tileCount; i++)
            {
                int hash = reader.ReadInt32();
                byte[] buf = reader.ReadBytes(tileBytes);
                if (buf.Length != tileBytes) return null;
                tiles[hash] = buf;
            }

            return new GameAssetAtlas(tiles, colors);
        }
        catch
        {
            return null;
        }
    }

    public void WriteCache(string path)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string temp = path + ".tmp";
        using (var stream = File.Create(temp))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(CacheVersion);
            writer.Write(TileSize);
            writer.Write(_elementColors.Count);
            foreach ((int hash, uint argb) in _elementColors.OrderBy(p => p.Key))
            {
                writer.Write(hash);
                writer.Write(argb);
            }

            int tileBytes = TileSize * TileSize * 4;
            var validTiles = _terrainTiles.Where(p => p.Value.Length == tileBytes).OrderBy(p => p.Key).ToList();
            writer.Write(validTiles.Count);
            foreach ((int hash, byte[] buf) in validTiles)
            {
                writer.Write(hash);
                stream.Write(buf, 0, buf.Length);
            }
        }

        File.Move(temp, path, overwrite: true);
    }

    private static Dictionary<string, uint> ReadIconAtlasColors(UnityAssetArchive archive, string buildName, string texName)
    {
        var result = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        byte[]? buildBytes = archive.ReadTextAssetBytes(buildName);
        if (buildBytes == null || !KAnimBuild.TryRead(buildBytes, out KAnimBuild? build) || build == null)
        {
            return result;
        }

        if (!archive.TryDecodeTexture(texName, out byte[]? pixels, out int w, out int h) || pixels == null)
        {
            return result;
        }

        foreach (KAnimSymbol symbol in build.Symbols)
        {
            if (string.IsNullOrEmpty(symbol.Name) || symbol.Frames.Count == 0) continue;
            uint avg = SampleFrameColor(pixels, w, h, symbol.Frames[0]);
            if (avg != 0) result[symbol.Name] = avg;
        }

        return result;
    }

    private static uint SampleFrameColor(byte[] pixels, int w, int h, KAnimFrame frame)
    {
        if (w <= 0 || h <= 0 || pixels.Length < (long)w * h * 4) return 0;
        if (!float.IsFinite(frame.U0) || !float.IsFinite(frame.U1) || !float.IsFinite(frame.V0) || !float.IsFinite(frame.V1)) return 0;

        int x0 = Math.Clamp((int)MathF.Round(MathF.Min(frame.U0, frame.U1) * w), 0, w - 1);
        int x1 = Math.Clamp((int)MathF.Round(MathF.Max(frame.U0, frame.U1) * w), x0 + 1, w);
        int y0 = Math.Clamp((int)MathF.Round(MathF.Min(frame.V0, frame.V1) * h), 0, h - 1);
        int y1 = Math.Clamp((int)MathF.Round(MathF.Max(frame.V0, frame.V1) * h), y0 + 1, h);

        long rSum = 0, gSum = 0, bSum = 0, weight = 0;
        for (int y = y0; y < y1; y++)
        {
            int row = y * w * 4;
            for (int x = x0; x < x1; x++)
            {
                int at = row + (x * 4);
                int a = pixels[at + 3];
                if (a < 140) continue;
                int lum = pixels[at] + pixels[at + 1] + pixels[at + 2];
                if (lum < 90) continue; // skip dark outline pixels
                bSum += pixels[at] * a;
                gSum += pixels[at + 1] * a;
                rSum += pixels[at + 2] * a;
                weight += a;
            }
        }

        if (weight == 0) return 0;
        byte r = (byte)(rSum / weight);
        byte g = (byte)(gSum / weight);
        byte b = (byte)(bSum / weight);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    private static byte[] DownsampleSeamless(byte[] src, int srcW, int srcH, int dstSize, out uint avgColor)
    {
        var dst = new byte[dstSize * dstSize * 4];
        long totalR = 0, totalG = 0, totalB = 0;
        int totalCount = dstSize * dstSize;

        for (int dy = 0; dy < dstSize; dy++)
        {
            // Flip Y because Unity DXT Texture2D rows are bottom-to-top
            int y0 = ((dstSize - 1 - dy) * srcH) / dstSize;
            int y1 = Math.Max(y0 + 1, ((dstSize - dy) * srcH) / dstSize);
            for (int dx = 0; dx < dstSize; dx++)
            {
                int x0 = (dx * srcW) / dstSize;
                int x1 = Math.Max(x0 + 1, ((dx + 1) * srcW) / dstSize);
                long r = 0, g = 0, b = 0;
                int count = 0;
                for (int sy = y0; sy < y1; sy++)
                {
                    int row = sy * srcW * 4;
                    for (int sx = x0; sx < x1; sx++)
                    {
                        int at = row + (sx * 4);
                        b += src[at];
                        g += src[at + 1];
                        r += src[at + 2];
                        count++;
                    }
                }

                byte br = (byte)(r / Math.Max(1, count));
                byte bg = (byte)(g / Math.Max(1, count));
                byte bb = (byte)(b / Math.Max(1, count));
                int d = ((dy * dstSize) + dx) * 4;
                dst[d] = bb;
                dst[d + 1] = bg;
                dst[d + 2] = br;
                dst[d + 3] = 255;

                totalR += br;
                totalG += bg;
                totalB += bb;
            }
        }

        avgColor = 0xFF000000u | ((uint)(totalR / totalCount) << 16) | ((uint)(totalG / totalCount) << 8) | (uint)(totalB / totalCount);
        return dst;
    }

    private static bool TryExtractKAnimTile(UnityAssetArchive archive, string stem, out byte[]? tile, out uint avgColor)
    {
        tile = null;
        avgColor = 0;
        byte[]? buildBytes = archive.ReadTextAssetBytes(stem + "_build");
        if (buildBytes == null || !KAnimBuild.TryRead(buildBytes, out KAnimBuild? build) || build == null || build.Symbols.Count == 0)
        {
            return false;
        }

        KAnimSymbol? symbol = build.Symbols.FirstOrDefault(s => s.Frames.Count > 0 && !s.Name.Equals("ui", StringComparison.OrdinalIgnoreCase))
            ?? build.Symbols.FirstOrDefault(s => s.Frames.Count > 0);
        if (symbol == null) return false;

        string texName = $"{stem}_{symbol.Frames[0].ImageIndex}";
        if (!archive.Textures.ContainsKey(texName)) texName = stem + "_0";
        if (!archive.TryDecodeTexture(texName, out byte[]? pixels, out int w, out int h) || pixels == null) return false;

        uint sampled = SampleFrameColor(pixels, w, h, symbol.Frames[0]);
        if (sampled == 0) return false;

        // Synthesize a subtle mineral-grain 128×128 tile tinted with the authentic KAnim sample color
        avgColor = sampled;
        byte baseR = (byte)((sampled >> 16) & 0xFF);
        byte baseG = (byte)((sampled >> 8) & 0xFF);
        byte baseB = (byte)(sampled & 0xFF);
        tile = new byte[TileSize * TileSize * 4];
        for (int y = 0; y < TileSize; y++)
        {
            for (int x = 0; x < TileSize; x++)
            {
                int hash = ((x * 73856093) ^ (y * 19349663) ^ (int)sampled) & 31;
                int delta = hash - 16;
                int d = ((y * TileSize) + x) * 4;
                tile[d] = (byte)Math.Clamp(baseB + delta, 0, 255);
                tile[d + 1] = (byte)Math.Clamp(baseG + delta, 0, 255);
                tile[d + 2] = (byte)Math.Clamp(baseR + delta, 0, 255);
                tile[d + 3] = 255;
            }
        }

        return true;
    }

    private static uint? FirstColor(Dictionary<string, uint> map, string compact, List<string> stems)
    {
        if (map.TryGetValue(compact, out uint c)) return c;
        foreach (string stem in stems)
        {
            if (map.TryGetValue(stem, out c)) return c;
        }

        return null;
    }

    private static List<string> CandidateStems(string elementName)
    {
        var list = new List<string> { ToSnake(elementName), elementName.ToLowerInvariant() };
        switch (elementName)
        {
            case "Unobtanium": list.Insert(0, "neutronium"); break;
            case "Katairite": list.Insert(0, "abyssalite"); break;
            case "Cuprite": list.Insert(0, "copper"); break;
            case "GoldAmalgam": list.Insert(0, "gold"); break;
            case "SlimeMold": list.Insert(0, "slime"); break;
            case "Carbon": list.Insert(0, "coal"); break;
            case "OxyRock": list.Insert(0, "oxylite"); break;
            case "BleachStone": list.Insert(0, "bleach_stone"); break;
            case "CrushedIce": list.Insert(0, "ice"); break;
            case "DirtyIce": list.Insert(0, "dirty_ice"); break;
            case "FoolsGold": list.Insert(0, "fools_gold"); break;
            case "SedimentaryRock": list.Insert(0, "sedimentary_rock"); break;
            case "IgneousRock": list.Insert(0, "igneous_rock"); break;
            case "MaficRock": list.Insert(0, "mafic_rock"); break;
            case "SandStone": list.Insert(0, "sand_stone"); break;
        }

        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string ToSnake(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char ch = name[i];
            if (i > 0 && char.IsUpper(ch) && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
            {
                sb.Append('_');
            }

            sb.Append(char.ToLowerInvariant(ch));
        }

        return sb.ToString();
    }

    private static uint FallbackElementColor(string name, string kind)
    {
        int h = ElementNames.Sdbm(name);
        byte r = (byte)(80 + (h & 0x7F));
        byte g = (byte)(80 + ((h >> 8) & 0x7F));
        byte b = (byte)(80 + ((h >> 16) & 0x7F));
        return kind switch
        {
            "Gas" => 0xFF000000u | ((uint)(r / 2 + 40) << 16) | ((uint)(g / 2 + 70) << 8) | (uint)(b / 2 + 90),
            "Liquid" => 0xFF000000u | ((uint)(r / 2 + 20) << 16) | ((uint)(g / 2 + 60) << 8) | (uint)(b / 2 + 120),
            _ => 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b,
        };
    }
}
