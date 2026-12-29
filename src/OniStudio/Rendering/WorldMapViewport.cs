using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OniSave.Host;
using OniSave.Save;
using OniSave.Sim;
using OniSave.Studio;

namespace OniStudio.Rendering;

public enum MapOverlay
{
    Terrain,
    Temperature,
    Mass,
    Germs,
    Radiation,
    Backwall,
}

public enum MapToolMode
{
    Pick,
    Paint,
    Line,
    Room,
    Box,
    Fill,
    Excavate,
    Thermal,
    Mass,
    Copy,
    Stamp,
    Replace,
}

public sealed record MapEntityVisual(
    string Prefab,
    string Label,
    EntityLayer Layer,
    float LocalX,
    float LocalY,
    int FootprintW,
    int FootprintH,
    GameObjectRecord? Record, TileBounds Bounds);

public enum EntityLayer
{
    Building,
    Geyser,
    Plant,
    Critter,
    Duplicant,
    Item,
}

/// <summary>
/// Viewport-culled, high-resolution Oxygen Not Included map renderer using actual seamless terrain
/// textures and KAnim entity sprites from the player's local game install.
/// </summary>
public sealed partial class WorldMapViewport : FrameworkElement
{
    private const int MaxUndoSteps = 25;
    private const double MinZoom = 3.0;
    private const double MaxZoom = 64.0;

    private readonly List<MapCheckpoint> _undoStack = [];
    private readonly List<MapCheckpoint> _redoStack = [];
    private readonly List<MapEntityVisual> _entities = [];

    private ColonySave? _save;
    private ColonyWorld? _world;
    private SimGrid? _grid;
    private ElementCatalog _elements = ElementCatalog.Load();
    private GameCatalog _catalog = GameCatalog.Load();
    private byte[]? _simRef;
    private byte[]? _visible;
    private int _worldWidth;

    private WriteableBitmap? _terrainBuffer;
    private byte[] _pixelScratch = [];
    private bool _terrainDirty = true;

    // Camera in world-cell coordinates (bottom-left of world is (0,0), top-right is (Width, Height))
    private double _camX;
    private double _camY;
    private double _pixelsPerCell = 16.0;

    // Selection, hover, tools
    private int _selectedX;
    private int _selectedY;
    private int _hoverX = -1;
    private int _hoverY = -1;
    private bool _leftDown;
    private bool _panning;
    private Point _panAnchorScreen;
    private double _panAnchorCamX;
    private double _panAnchorCamY;
    private bool _panMoved;
    private bool _snapshotTaken;
    private int _dragStartX;
    private int _dragStartY;

    public WorldMapViewport()
    {
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        SizeChanged += (_, _) =>
        {
            _terrainDirty = true;
            InvalidateVisual();
        };
    }

    public MapOverlay Overlay { get; set; } = MapOverlay.Terrain;

    public MapToolMode Tool { get; set; } = MapToolMode.Pick;

    public bool ShowFog { get; set; }

    public bool ShowEntities { get; set; } = true;

    public bool ShowGrid { get; set; }

    public bool RoomInteriorIsVacuum { get; set; }

    public int BrushRadius { get; set; }

    public bool CircleBrush { get; set; } = true;

    public CellBrush Brush { get; set; } = new(ElementNames.Sdbm("SandStone"), 293.15f, 1000f, 0f);

    public CellRegion? StampRegion { get; set; }

    public ColonyBlueprint? ActiveBlueprint { get; set; }

    public ColonyBlueprint? LastCapturedBlueprint { get; private set; }

    public BlueprintMaterialProfile BlueprintProfile { get; set; } = BlueprintMaterialProfile.MidGame();

    public bool StampFlipX { get; set; }

    public bool StampFlipY { get; set; }

    public int SelectedX => _selectedX;

    public int SelectedY => _selectedY;

    public double ZoomLevel => _pixelsPerCell;

    public event Action? HistoryChanged;

    public bool CanUndo => _undoStack.Count > 0;

    public bool CanRedo => _redoStack.Count > 0;

    public event Action<int, int>? CellSelected;

    public event Action<int, int>? CellHovered;

    public event Action<CellBrush>? BrushSampled;

    public event Action<CellRegion>? RegionCopied;

    public event Action<ColonyBlueprint>? BlueprintCaptured;

    public event Action<string>? StatusChanged;

    public event Action? GridEdited;
    public event Action? PositionsEdited;

    public void Bind(ColonySave? save, ColonyWorld? world, SimGrid? grid, int selectX, int selectY)
    {
        _elements = ElementCatalog.Load();
        _catalog = GameCatalog.Load();

        bool worldChanged = !ReferenceEquals(_world, world);
        if (grid != null && !ReferenceEquals(_simRef, grid.Bytes))
        {
            _simRef = grid.Bytes;
            _undoStack.Clear();
            _redoStack.Clear();
            HistoryChanged?.Invoke();
        }

        _picked.Clear();
        PreviewMove = null;
        if (worldChanged) ClearHistory();
        _save = save;
        _world = world;
        _grid = grid;
        _selectedX = world != null ? Math.Clamp(selectX, 0, Math.Max(0, world.Width - 1)) : 0;
        _selectedY = world != null ? Math.Clamp(selectY, 0, Math.Max(0, world.Height - 1)) : 0;
        _visible = save != null ? ColonyWorlds.Visibility(save) : null;
        _worldWidth = save != null ? ColonyWorlds.WorldWidth(save) : 0;

        RebuildEntities();
        if (worldChanged && world != null)
        {
            CenterOn(_selectedX, _selectedY, 20.0);
        }
        else
        {
            RefreshTerrain();
        }
    }

    public void RefreshTerrain()
    {
        _terrainDirty = true;
        InvalidateVisual();
    }

    public void RefreshEntities()
    {
        RebuildEntities();
        InvalidateVisual();
    }

    public void CenterOn(int localX, int localY, double? zoom = null)
    {
        if (_world == null) return;
        _selectedX = Math.Clamp(localX, 0, Math.Max(0, _world.Width - 1));
        _selectedY = Math.Clamp(localY, 0, Math.Max(0, _world.Height - 1));
        if (zoom.HasValue) _pixelsPerCell = Math.Clamp(zoom.Value, MinZoom, MaxZoom);
        _camX = _selectedX + 0.5;
        _camY = _selectedY + 0.5;
        _terrainDirty = true;
        InvalidateVisual();
        CellSelected?.Invoke(_selectedX, _selectedY);
    }

    public void FitWorld()
    {
        if (_world == null || _world.Width <= 0 || _world.Height <= 0 || ActualWidth <= 10 || ActualHeight <= 10) return;
        double zx = (ActualWidth - 24) / _world.Width;
        double zy = (ActualHeight - 24) / _world.Height;
        _pixelsPerCell = Math.Clamp(Math.Min(zx, zy), MinZoom, MaxZoom);
        _camX = _world.Width * 0.5;
        _camY = _world.Height * 0.5;
        _terrainDirty = true;
        InvalidateVisual();
    }

    public void Undo()
    {
        if (_grid == null || _undoStack.Count == 0) return;
        var prev = _undoStack[^1];
        _redoStack.Add(prev.CaptureCurrent());
        _undoStack.RemoveAt(_undoStack.Count - 1);
        HistoryChanged?.Invoke();
        prev.Restore();
        RestoreSelection(prev);
        _terrainDirty = true;
        InvalidateVisual();
        StatusChanged?.Invoke($"Undid map edit ({_undoStack.Count} left).");
        if (prev.Moved == null) GridEdited?.Invoke();
        else PositionsEdited?.Invoke();
    }

    public void Redo()
    {
        if (_grid == null || _redoStack.Count == 0) return;
        var next = _redoStack[^1];
        _undoStack.Add(next.CaptureCurrent());
        _redoStack.RemoveAt(_redoStack.Count - 1);
        HistoryChanged?.Invoke();
        next.Restore();
        RestoreSelection(next);
        _terrainDirty = true;
        InvalidateVisual();
        StatusChanged?.Invoke($"Redid map edit ({_redoStack.Count} left).");
        if (next.Moved == null) GridEdited?.Invoke();
        else PositionsEdited?.Invoke();
    }

    public void PushUndoSnapshot()
    {
        if (_grid == null) return;
        Remember(new MapCheckpoint(_grid));
    }

    public void ClearHistory()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        HistoryChanged?.Invoke();
    }

    private void Remember(MapCheckpoint before)
    {
        _undoStack.Add(before);
        if (_undoStack.Count > MaxUndoSteps) _undoStack.RemoveAt(0);
        _redoStack.Clear();
        HistoryChanged?.Invoke();
    }

    public void SampleAt(int localX, int localY)
    {
        if (_grid == null || _world == null) return;
        if (CellEdit.TryRead(_grid, _world, localX, localY, out CellBrush sampled))
        {
            Brush = sampled;
            BrushSampled?.Invoke(sampled);
            StatusChanged?.Invoke($"Sampled {_elements.NameOf(sampled.Element)} ({sampled.Mass:0.#} kg, {sampled.Temperature - 273.15f:0.#} °C)");
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        int vpW = (int)Math.Ceiling(ActualWidth);
        int vpH = (int)Math.Ceiling(ActualHeight);
        if (vpW <= 0 || vpH <= 0) return;

        // Backdrop
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(14, 18, 25)), null, new Rect(0, 0, vpW, vpH));

        if (_grid == null || _world == null)
        {
            var ft = new FormattedText(
                "Open a save file to explore the asteroid.",
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Segoe UI"),
                14,
                new SolidColorBrush(Color.FromRgb(140, 155, 175)),
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point((vpW - ft.Width) / 2, (vpH - ft.Height) / 2));
            return;
        }

        if (_terrainDirty || _terrainBuffer == null || _terrainBuffer.PixelWidth != vpW || _terrainBuffer.PixelHeight != vpH)
        {
            RenderTerrainViewport(vpW, vpH);
            _terrainDirty = false;
        }

        if (_terrainBuffer != null)
        {
            dc.DrawImage(_terrainBuffer, new Rect(0, 0, vpW, vpH));
        }

        DrawRooms(dc, vpW, vpH);
        if (ShowEntities)
        {
            RenderEntities(dc, vpW, vpH);
        }

        RenderOverlaysAndReticles(dc, vpW, vpH);
    }

    private void RenderTerrainViewport(int vpW, int vpH)
    {
        if (_grid == null || _world == null) return;

        if (_terrainBuffer == null || _terrainBuffer.PixelWidth != vpW || _terrainBuffer.PixelHeight != vpH)
        {
            _terrainBuffer = new WriteableBitmap(vpW, vpH, 96, 96, PixelFormats.Bgra32, null);
            _pixelScratch = new byte[vpW * vpH * 4];
        }

        GameAssetAtlas atlas = GameAssetAtlas.Current;
        int wWidth = _world.Width;
        int wHeight = _world.Height;
        int simOffX = _world.SimX;
        int simOffY = _world.SimY;
        double invZoom = 1.0 / _pixelsPerCell;
        double leftWorldX = _camX - (vpW * 0.5 * invZoom);
        double topWorldY = _camY + (vpH * 0.5 * invZoom); // Y grows upward in ONI world space

        int minCellX = Math.Max(0, (int)Math.Floor(leftWorldX));
        int maxCellX = Math.Min(wWidth - 1, (int)Math.Ceiling(leftWorldX + vpW * invZoom));
        int minCellY = Math.Max(0, (int)Math.Floor(topWorldY - vpH * invZoom));
        int maxCellY = Math.Min(wHeight - 1, (int)Math.Ceiling(topWorldY));

        // Clear to deep space background
        for (int i = 0; i < _pixelScratch.Length; i += 4)
        {
            _pixelScratch[i] = 24;
            _pixelScratch[i + 1] = 18;
            _pixelScratch[i + 2] = 14;
            _pixelScratch[i + 3] = 255;
        }

        const int texPixelsPerCell = GameAssetAtlas.TileSize / 4; // 32 px/cell seamless repeat every 4 cells
        bool showFog = ShowFog && _visible != null && _worldWidth > 0;
        int worldOriginX = ColonyWorlds.WorldOriginX(_world);
        int worldOriginY = ColonyWorlds.WorldOriginY(_world);

        for (int cy = minCellY; cy <= maxCellY; cy++)
        {
            int py0 = Math.Clamp((int)Math.Floor((topWorldY - (cy + 1)) * _pixelsPerCell), 0, vpH);
            int py1 = Math.Clamp((int)Math.Ceiling((topWorldY - cy) * _pixelsPerCell), 0, vpH);
            if (py1 <= py0) continue;

            int simY = simOffY + cy;
            int visRow = (worldOriginY + cy) * _worldWidth;

            for (int cx = minCellX; cx <= maxCellX; cx++)
            {
                int px0 = Math.Clamp((int)Math.Floor((cx - leftWorldX) * _pixelsPerCell), 0, vpW);
                int px1 = Math.Clamp((int)Math.Ceiling((cx + 1 - leftWorldX) * _pixelsPerCell), 0, vpW);
                if (px1 <= px0) continue;

                int simX = simOffX + cx;
                if (!_grid.Contains(simX, simY)) continue;
                int simIdx = _grid.Index(simX, simY);
                bool fogged = false;
                if (showFog)
                {
                    int vIdx = worldOriginX + cx + visRow;
                    fogged = (uint)vIdx < (uint)_visible!.Length && _visible[vIdx] == 0;
                }

                if (Overlay != MapOverlay.Terrain)
                {
                    uint col = ComputeOverlayColor(simIdx, atlas);
                    if (fogged) col = DimColor(col);
                    FillRect(_pixelScratch, vpW, px0, py0, px1, py1, col);
                    continue;
                }

                int elemHash = _grid.Element(simIdx);
                ElementMember member = _elements.TryGet(elemHash, out ElementMember found)
                    ? found
                    : new ElementMember("", elemHash, "Solid", "");

                if (member.Kind == "Vacuum")
                {
                    FillRect(_pixelScratch, vpW, px0, py0, px1, py1, fogged ? 0xFF070A0F : 0xFF0E131B);
                    continue;
                }

                if (member.Kind == "Gas")
                {
                    uint baseCol = atlas.GetElementColor(elemHash, "Gas");
                    float mass = _grid.Mass(simIdx);
                    if (!float.IsFinite(mass)) mass = 0f;
                    float alpha = Math.Clamp(0.18f + (mass / 2.2f) * 0.42f, 0.14f, 0.65f);
                    uint blended = BlendOverBg(baseCol, alpha, 0xFF151C26);
                    if (fogged) blended = DimColor(blended);
                    FillRect(_pixelScratch, vpW, px0, py0, px1, py1, blended);
                    continue;
                }

                if (member.Kind == "Liquid")
                {
                    uint baseCol = atlas.GetElementColor(elemHash, "Liquid");
                    float mass = _grid.Mass(simIdx);
                    if (!float.IsFinite(mass)) mass = 0f;
                    float maxMass = member.MaxMass > 1f ? member.MaxMass : 1000f;
                    float fill = Math.Clamp(mass / maxMass, 0.18f, 1f);
                    // If cell directly above is also liquid or solid, fill 100%
                    bool cappedAbove = cy + 1 < wHeight && _grid.Contains(simX, simY + 1) && IsLiquidOrSolid(_grid.Element(_grid.Index(simX, simY + 1)));
                    if (cappedAbove) fill = 1f;

                    int cellH = py1 - py0;
                    int liqH = Math.Clamp((int)Math.Round(cellH * fill), Math.Min(2, cellH), cellH);
                    int liquidTop = cappedAbove ? py0 : Math.Clamp(py1 - liqH, py0, py1);
                    if (liquidTop > py0)
                    {
                        FillRect(_pixelScratch, vpW, px0, py0, px1, liquidTop, fogged ? 0xFF0A0E15 : 0xFF141B25);
                    }

                    uint liqCol = BlendOverBg(baseCol, 0.82f, 0xFF101822);
                    if (fogged) liqCol = DimColor(liqCol);
                    FillRect(_pixelScratch, vpW, px0, liquidTop, px1, py1, liqCol);

                    // Meniscus highlight on liquid surface
                    if (!cappedAbove && _pixelsPerCell >= 8 && liquidTop < py1)
                    {
                        uint sheen = BrightenColor(liqCol, 38);
                        FillRect(_pixelScratch, vpW, px0, liquidTop, px1, Math.Min(py1, liquidTop + 1), sheen);
                    }

                    continue;
                }

                // SOLID TERRAIN: Render ONI's actual seamless 128×128 terrain textures!
                bool hasTile = atlas.TryGetTerrainTile(elemHash, out byte[] tilePixels)
                    && tilePixels.Length >= GameAssetAtlas.TileSize * GameAssetAtlas.TileSize * 4;
                bool edgeTop = _pixelsPerCell >= 7 && cy + 1 < wHeight && _grid.Contains(simX, simY + 1) && !IsSolid(_grid.Element(_grid.Index(simX, simY + 1)));
                bool edgeBottom = _pixelsPerCell >= 7 && cy > 0 && _grid.Contains(simX, simY - 1) && !IsSolid(_grid.Element(_grid.Index(simX, simY - 1)));
                bool edgeLeft = _pixelsPerCell >= 7 && cx > 0 && _grid.Contains(simX - 1, simY) && !IsSolid(_grid.Element(_grid.Index(simX - 1, simY)));
                bool edgeRight = _pixelsPerCell >= 7 && cx + 1 < wWidth && _grid.Contains(simX + 1, simY) && !IsSolid(_grid.Element(_grid.Index(simX + 1, simY)));

                if (hasTile && _pixelsPerCell >= 6)
                {
                    int tileBaseX = (cx & 3) * texPixelsPerCell;
                    int tileBaseY = ((3 - (cy & 3)) & 3) * texPixelsPerCell;
                    int cellW = Math.Max(1, px1 - px0);
                    int cellH = Math.Max(1, py1 - py0);
                    int borderPx = _pixelsPerCell >= 18 ? 2 : 1;

                    for (int py = py0; py < py1; py++)
                    {
                        int ty = (tileBaseY + ((py - py0) * texPixelsPerCell / cellH)) & (GameAssetAtlas.TileSize - 1);
                        int srcRow = ty * GameAssetAtlas.TileSize * 4;
                        int dstRow = py * vpW * 4;
                        bool isBorderY = (edgeTop && py - py0 < borderPx) || (edgeBottom && py1 - 1 - py < borderPx);

                        for (int px = px0; px < px1; px++)
                        {
                            int tx = (tileBaseX + ((px - px0) * texPixelsPerCell / cellW)) & (GameAssetAtlas.TileSize - 1);
                            int s = srcRow + (tx * 4);
                            int d = dstRow + (px * 4);

                            byte b = tilePixels[s];
                            byte g = tilePixels[s + 1];
                            byte r = tilePixels[s + 2];

                            if (isBorderY || (edgeLeft && px - px0 < borderPx) || (edgeRight && px1 - 1 - px < borderPx))
                            {
                                b = (byte)(b * 45 / 100);
                                g = (byte)(g * 45 / 100);
                                r = (byte)(r * 45 / 100);
                            }

                            if (fogged)
                            {
                                b = (byte)(b * 35 / 100);
                                g = (byte)(g * 35 / 100);
                                r = (byte)(r * 35 / 100);
                            }

                            _pixelScratch[d] = b;
                            _pixelScratch[d + 1] = g;
                            _pixelScratch[d + 2] = r;
                            _pixelScratch[d + 3] = 255;
                        }
                    }
                }
                else
                {
                    uint solidCol = atlas.GetElementColor(elemHash, "Solid");
                    if (fogged) solidCol = DimColor(solidCol);
                    FillRect(_pixelScratch, vpW, px0, py0, px1, py1, solidCol);
                }
            }
        }

        _terrainBuffer.WritePixels(new Int32Rect(0, 0, vpW, vpH), _pixelScratch, vpW * 4, 0);
    }

    private void RenderEntities(DrawingContext dc, int vpW, int vpH)
    {
        if (_world == null || _entities.Count == 0) return;

        GameAssetAtlas atlas = GameAssetAtlas.Current;
        double invZoom = 1.0 / _pixelsPerCell;
        double minX = _camX - (vpW * 0.5 * invZoom) - 4;
        double maxX = _camX + (vpW * 0.5 * invZoom) + 4;
        double minY = _camY - (vpH * 0.5 * invZoom) - 4;
        double maxY = _camY + (vpH * 0.5 * invZoom) + 4;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (MapEntityVisual ent in _entities)
        {
            if (ent.LocalX < minX || ent.LocalX > maxX || ent.LocalY < minY || ent.LocalY > maxY)
            {
                continue;
            }

            // Skip loose tiny floor items when zoomed way out to avoid visual noise
            if (ent.Layer == EntityLayer.Item && _pixelsPerCell < 14)
            {
                continue;
            }

            Point screen = WorldToScreen(ent.LocalX + 0.5, ent.LocalY + 0.5, vpW, vpH);
            double drawW = Math.Max(6, ent.FootprintW * _pixelsPerCell);
            double drawH = Math.Max(6, ent.FootprintH * _pixelsPerCell);

            // Real KAnim sprite when zoomed in enough
            BitmapSource? sprite = _pixelsPerCell >= 9 ? atlas.GetEntitySprite(ent.Prefab, _catalog) : null;
            if (sprite != null && ent.Layer != EntityLayer.Duplicant)
            {
                double aspect = (double)sprite.PixelWidth / Math.Max(1, sprite.PixelHeight);
                double fitW = drawW;
                double fitH = drawH;
                if (aspect > 1) fitH = fitW / aspect;
                else fitW = fitH * aspect;

                var rect = new Rect(
                    screen.X - fitW * 0.5,
                    screen.Y + (_pixelsPerCell * 0.5) - fitH,
                    fitW,
                    fitH);
                dc.DrawImage(sprite, rect);
            }
            else
            {
                // Crisp semantic marker for zoomed-out view or Duplicants / unmapped modded prefabs
                (Color fill, Color stroke) = ent.Layer switch
                {
                    EntityLayer.Duplicant => (Color.FromRgb(255, 208, 72), Color.FromRgb(45, 25, 0)),
                    EntityLayer.Geyser => (Color.FromRgb(255, 92, 68), Color.FromRgb(255, 235, 190)),
                    EntityLayer.Building => (Color.FromRgb(126, 186, 232), Color.FromRgb(20, 42, 64)),
                    EntityLayer.Plant => (Color.FromRgb(102, 206, 118), Color.FromRgb(18, 56, 24)),
                    EntityLayer.Critter => (Color.FromRgb(234, 152, 242), Color.FromRgb(58, 18, 66)),
                    _ => (Color.FromRgb(185, 194, 204), Color.FromRgb(30, 35, 42)),
                };
                double r = ent.Layer is EntityLayer.Duplicant or EntityLayer.Geyser
                    ? Math.Clamp(_pixelsPerCell * 0.45, 4.5, 13.0)
                    : Math.Clamp(_pixelsPerCell * 0.28, 2.5, 7.0);
                dc.DrawEllipse(new SolidColorBrush(fill), new Pen(new SolidColorBrush(stroke), 1.4), screen, r, r);
            }

            // Crisp floating labels for Duplicants & Geysers when zoomed in
            if ((ent.Layer is EntityLayer.Duplicant or EntityLayer.Geyser) && _pixelsPerCell >= 14 &&
                (ent.Bounds.Contains(_hoverX, _hoverY) || ent.Record != null && _picked.Contains(ent.Record)))
            {
                var ft = new FormattedText(
                    ent.Label,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    11,
                    Brushes.White,
                    dpi);
                var pill = new Rect(screen.X - ft.Width * 0.5 - 5, screen.Y - drawH * 0.5 - ft.Height - 6, ft.Width + 10, ft.Height + 3);
                Color pillBg = ent.Layer == EntityLayer.Duplicant
                    ? Color.FromArgb(205, 48, 36, 10)
                    : Color.FromArgb(205, 64, 20, 16);
                dc.DrawRoundedRectangle(new SolidColorBrush(pillBg), new Pen(new SolidColorBrush(Color.FromArgb(180, 255, 220, 130)), 0.8), pill, 3, 3);
                dc.DrawText(ft, new Point(pill.X + 5, pill.Y + 1));
            }
        }
    }

    private void RenderOverlaysAndReticles(DrawingContext dc, int vpW, int vpH)
    {
        if (_world == null) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Optional 1×1 tile grid + bold 4-tile ONI story guide lines
        if (ShowGrid && _pixelsPerCell >= 9.0)
        {
            RenderGridLines(dc, vpW, vpH);
        }

        // World boundary frame
        Point topLeft = WorldToScreen(0, _world.Height, vpW, vpH);
        Point bottomRight = WorldToScreen(_world.Width, 0, vpW, vpH);
        dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(140, 120, 150, 185)), 1), new Rect(topLeft, bottomRight));

        // Selected cell reticle
        Rect selRect = CellRect(_selectedX, _selectedY, vpW, vpH);
        dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(255, 198, 72)), 2), selRect);

        DrawSelection(dc, vpW, vpH);

        // Hover footprint preview & active drag HUD
        if (_hoverX >= 0 && _hoverY >= 0 && _hoverX < _world.Width && _hoverY < _world.Height)
        {
            if (Tool is MapToolMode.Paint or MapToolMode.Excavate or MapToolMode.Thermal or MapToolMode.Mass)
            {
                Color toolCol = Tool switch
                {
                    MapToolMode.Excavate => Color.FromRgb(235, 108, 92),
                    MapToolMode.Thermal => Color.FromRgb(255, 118, 48),
                    MapToolMode.Mass => Color.FromRgb(92, 198, 255),
                    _ => Color.FromRgb(255, 176, 64),
                };

                if (BrushRadius > 0)
                {
                    Rect br = CellsRect(_hoverX - BrushRadius, _hoverY - BrushRadius, _hoverX + BrushRadius, _hoverY + BrushRadius, vpW, vpH);
                    var brushPen = new Pen(new SolidColorBrush(Color.FromArgb(215, toolCol.R, toolCol.G, toolCol.B)), 1.5);
                    var brushFill = new SolidColorBrush(Color.FromArgb(42, toolCol.R, toolCol.G, toolCol.B));
                    if (CircleBrush)
                    {
                        dc.DrawEllipse(brushFill, brushPen, new Point(br.X + br.Width / 2, br.Y + br.Height / 2), br.Width / 2, br.Height / 2);
                    }
                    else
                    {
                        dc.DrawRectangle(brushFill, brushPen, br);
                    }
                }
                else
                {
                    Rect hr = CellRect(_hoverX, _hoverY, vpW, vpH);
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(50, toolCol.R, toolCol.G, toolCol.B)), new Pen(new SolidColorBrush(toolCol), 1.5), hr);
                }
            }
            else if (Tool == MapToolMode.Stamp && ActiveBlueprint != null)
            {
                RenderBlueprintGhost(dc, vpW, vpH, dpi);
            }
            else if (Tool == MapToolMode.Stamp && StampRegion != null)
            {
                Rect st = CellsRect(_hoverX, _hoverY, _hoverX + StampRegion.Width - 1, _hoverY + StampRegion.Height - 1, vpW, vpH);
                var dash = new Pen(new SolidColorBrush(Color.FromRgb(255, 176, 64)), 1.5) { DashStyle = DashStyles.Dash };
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(45, 255, 176, 64)), dash, st);
                DrawHudPill(dc, dpi, st.Left, Math.Max(6, st.Top - 24), $"Region Stamp {StampRegion.Width}×{StampRegion.Height}");
            }
            else if (_leftDown && Tool == MapToolMode.Line)
            {
                (int ex, int ey) = SnapLineEndpoint(_dragStartX, _dragStartY, _hoverX, _hoverY);
                Point p0 = WorldToScreen(_dragStartX + 0.5, _dragStartY + 0.5, vpW, vpH);
                Point p1 = WorldToScreen(ex + 0.5, ey + 0.5, vpW, vpH);
                dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(255, 198, 72)), Math.Max(2, (BrushRadius * 2 + 1) * _pixelsPerCell * 0.35)), p0, p1);
                int len = Math.Max(Math.Abs(ex - _dragStartX), Math.Abs(ey - _dragStartY)) + 1;
                DrawHudPill(dc, dpi, p1.X + 10, Math.Max(6, p1.Y - 26), $"Line: {len} tiles  (ΔX={ex - _dragStartX}, ΔY={ey - _dragStartY}) • Shift=Snap");
            }
            else if (_leftDown && Tool is MapToolMode.Box or MapToolMode.Room or MapToolMode.Copy)
            {
                int left = Math.Min(_dragStartX, _hoverX);
                int right = Math.Max(_dragStartX, _hoverX);
                int bottom = Math.Min(_dragStartY, _hoverY);
                int top = Math.Max(_dragStartY, _hoverY);
                int w = right - left + 1;
                int h = top - bottom + 1;

                Rect box = CellsRect(left, bottom, right, top, vpW, vpH);
                Color c = Tool == MapToolMode.Room ? Color.FromRgb(72, 214, 152) : Color.FromRgb(255, 176, 64);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(52, c.R, c.G, c.B)), new Pen(new SolidColorBrush(c), 1.8), box);

                if (Tool == MapToolMode.Room && w >= 3 && h >= 3)
                {
                    Rect inner = CellsRect(left + 1, bottom + 1, right - 1, top - 1, vpW, vpH);
                    var innerDash = new Pen(new SolidColorBrush(Color.FromArgb(200, 140, 240, 200)), 1.2) { DashStyle = DashStyles.Dash };
                    dc.DrawRectangle(null, innerDash, inner);
                }

                string hud = FormatDimensionHud(Tool, w, h);
                DrawHudPill(dc, dpi, box.Left, Math.Max(6, box.Top - 26), hud);
            }
            else
            {
                Rect hr = CellRect(_hoverX, _hoverY, vpW, vpH);
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)), new Pen(new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)), 1), hr);
            }
        }
    }

    private void RenderGridLines(DrawingContext dc, int vpW, int vpH)
    {
        if (_world == null) return;
        double invZoom = 1.0 / _pixelsPerCell;
        double leftWorldX = _camX - (vpW * 0.5 * invZoom);
        double topWorldY = _camY + (vpH * 0.5 * invZoom);

        int minX = Math.Max(0, (int)Math.Floor(leftWorldX));
        int maxX = Math.Min(_world.Width, (int)Math.Ceiling(leftWorldX + vpW * invZoom));
        int minY = Math.Max(0, (int)Math.Floor(topWorldY - vpH * invZoom));
        int maxY = Math.Min(_world.Height, (int)Math.Ceiling(topWorldY));

        var thinPen = new Pen(new SolidColorBrush(Color.FromArgb(36, 200, 220, 245)), 0.75);
        thinPen.Freeze();

        for (int x = minX; x <= maxX; x++)
        {
            double sx = WorldToScreen(x, 0, vpW, vpH).X;
            dc.DrawLine(thinPen, new Point(sx, 0), new Point(sx, vpH));
        }

        for (int y = minY; y <= maxY; y++)
        {
            double sy = WorldToScreen(0, y, vpW, vpH).Y;
            dc.DrawLine(thinPen, new Point(0, sy), new Point(vpW, sy));
        }
    }

    private void RenderBlueprintGhost(DrawingContext dc, int vpW, int vpH, double dpi)
    {
        if (ActiveBlueprint == null || _world == null) return;
        ColonyBlueprint bp = BlueprintEngine.Transform(ActiveBlueprint, StampFlipX, StampFlipY);
        GameAssetAtlas atlas = GameAssetAtlas.Current;

        Rect bounds = CellsRect(_hoverX, _hoverY, _hoverX + bp.Width - 1, _hoverY + bp.Height - 1, vpW, vpH);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(35, 28, 42, 64)), null, bounds);

        // Cell layer preview
        foreach (BlueprintCell c in bp.Cells)
        {
            string elemName = BlueprintEngine.ResolveElementName(c.Role, c.Element, BlueprintProfile);
            int hash = _elements.TryGet(elemName, out ElementMember em) ? em.Hash : ElementNames.Sdbm(elemName);
            string kind = em?.Kind ?? "Gas";
            Color col = kind == "Vacuum"
                ? Color.FromArgb(90, 12, 16, 24)
                : UnpackArgb(atlas.GetElementColor(hash, kind), kind == "Liquid" ? (byte)155 : (byte)90);
            Rect r = CellRect(_hoverX + c.X, _hoverY + c.Y, vpW, vpH);
            dc.DrawRectangle(new SolidColorBrush(col), null, r);
        }

        // Building footprints & conduit highlights
        var tileFill = new SolidColorBrush(Color.FromArgb(145, 185, 195, 210));
        var tilePen = new Pen(new SolidColorBrush(Color.FromArgb(200, 235, 242, 255)), 0.8);
        var bldgFill = new SolidColorBrush(Color.FromArgb(115, 72, 188, 255));
        var bldgPen = new Pen(new SolidColorBrush(Color.FromRgb(120, 220, 255)), 1.3);
        var pipePen = new Pen(new SolidColorBrush(Color.FromArgb(185, 255, 212, 72)), 1.2);
        tileFill.Freeze();
        tilePen.Freeze();
        bldgFill.Freeze();
        bldgPen.Freeze();
        pipePen.Freeze();

        foreach (BlueprintBuilding b in bp.Buildings)
        {
            Rect br = CellsRect(_hoverX + b.X, _hoverY + b.Y, _hoverX + b.X + Math.Max(1, b.Width) - 1, _hoverY + b.Y + Math.Max(1, b.Height) - 1, vpW, vpH);
            if (b.WriteSolidCell)
            {
                dc.DrawRectangle(tileFill, tilePen, br);
            }
            else if (b.Connections != 0 || b.PrefabId.Contains("Conduit", StringComparison.Ordinal) || b.PrefabId.Contains("Wire", StringComparison.Ordinal))
            {
                dc.DrawRectangle(null, pipePen, new Rect(br.X + br.Width * 0.25, br.Y + br.Height * 0.25, br.Width * 0.5, br.Height * 0.5));
            }
            else
            {
                dc.DrawRectangle(bldgFill, bldgPen, br);
            }
        }

        // Primed conduit packet indicators
        if (bp.ConduitPackets.Count > 0)
        {
            var pktBrush = new SolidColorBrush(Color.FromRgb(64, 255, 192));
            pktBrush.Freeze();
            foreach (BlueprintConduitPacket pkt in bp.ConduitPackets)
            {
                Rect pr = CellRect(_hoverX + pkt.X, _hoverY + pkt.Y, vpW, vpH);
                double rad = Math.Clamp(_pixelsPerCell * 0.22, 2.0, 5.5);
                dc.DrawEllipse(pktBrush, null, new Point(pr.X + pr.Width * 0.5, pr.Y + pr.Height * 0.5), rad, rad);
            }
        }

        var outlinePen = new Pen(new SolidColorBrush(Color.FromRgb(255, 198, 72)), 2.0) { DashStyle = DashStyles.Dash };
        dc.DrawRectangle(null, outlinePen, bounds);

        string flipTag = (StampFlipX, StampFlipY) switch
        {
            (true, true) => " [Flip H+V]",
            (true, false) => " [Flip H]",
            (false, true) => " [Flip V]",
            _ => "",
        };
        DrawHudPill(dc, dpi, bounds.Left, Math.Max(6, bounds.Top - 26),
            $"{bp.Name} ({bp.Width}×{bp.Height}){flipTag} • {bp.Buildings.Count} bldgs • Click to Stamp");
    }

    private static string FormatDimensionHud(MapToolMode mode, int w, int h)
    {
        if (mode == MapToolMode.Room)
        {
            int iw = Math.Max(0, w - 2);
            int ih = Math.Max(0, h - 2);
            int area = iw * ih;
            string roomHint = area switch
            {
                0 => "Drag >= 3×3 for hollow room",
                <= 64 => "≤ 64 tiles • Barracks / Washroom / Mess Hall",
                <= 96 => "≤ 96 tiles • Great Hall / Stable / Greenhouse",
                <= 120 => "≤ 120 tiles • Nature Reserve / Power Plant",
                _ => "> 120 tiles • Exceeds standard room cap",
            };
            return $"Room Shell {w}×{h}  •  Interior {iw}×{ih} = {area} tiles ({roomHint})";
        }

        int total = w * h;
        string prefix = mode == MapToolMode.Copy ? "Copy" : "Box";
        return $"{prefix}: {w} × {h} = {total:N0} tiles";
    }

    private static void DrawHudPill(DrawingContext dc, double dpi, double x, double y, string text)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            11.5,
            Brushes.White,
            dpi);
        var pill = new Rect(Math.Max(6, x), Math.Max(6, y), ft.Width + 14, ft.Height + 6);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(228, 16, 22, 32)),
            new Pen(new SolidColorBrush(Color.FromRgb(255, 198, 72)), 1.0),
            pill, 4, 4);
        dc.DrawText(ft, new Point(pill.X + 7, pill.Y + 3));
    }

    private static Color UnpackArgb(uint argb, byte alpha) =>
        Color.FromArgb(alpha, (byte)((argb >> 16) & 0xFF), (byte)((argb >> 8) & 0xFF), (byte)(argb & 0xFF));

    private static (int X, int Y) SnapLineEndpoint(int x0, int y0, int x1, int y1)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0) return (x1, y1);
        int dx = x1 - x0;
        int dy = y1 - y0;
        int adx = Math.Abs(dx);
        int ady = Math.Abs(dy);
        if (adx > ady * 2) return (x1, y0);
        if (ady > adx * 2) return (x0, y1);
        int d = Math.Max(adx, ady);
        return (x0 + (Math.Sign(dx) * d), y0 + (Math.Sign(dy) * d));
    }

    private CellBrush GetInteriorBrush() => RoomInteriorIsVacuum
        ? new CellBrush(ElementNames.Sdbm("Vacuum"), 0f, 0f, 0f)
        : new CellBrush(ElementNames.Sdbm("Oxygen"), ElementThermalPhysics.RoomTempK, 2f, 0f);

    private void RebuildEntities()
    {
        _entities.Clear();
        if (_save == null || _world == null) return;

        int originX = ColonyWorlds.WorldOriginX(_world);
        int originY = ColonyWorlds.WorldOriginY(_world);

        foreach (PrefabGroup group in _save.Body.Groups)
        {
            if (group.Name is "Asteroid" or "SaveGame" or "MinionAssignablesProxy") continue;

            EntityLayer layer = _catalog.BuildingSizes.ContainsKey(group.Name) ? EntityLayer.Building : ClassifyPrefab(group.Name);
            (int fw, int fh) = EstimateFootprint(group.Name, layer);

            foreach (GameObjectRecord obj in group.Objects)
            {
                float lx = obj.X - originX;
                float ly = obj.Y - originY;
                if (lx < -2 || ly < -2 || lx > _world.Width + 2 || ly > _world.Height + 2) continue;

                string label = layer switch
                {
                    EntityLayer.Duplicant => DuplicantService.GetName(obj),
                    EntityLayer.Geyser => _catalog.LabelOf(group.Name.StartsWith("GeyserGeneric_", StringComparison.Ordinal) ? group.Name["GeyserGeneric_".Length..] : group.Name),
                    _ => _catalog.LabelOf(group.Name),
                };

                var bounds = TileBounds.For(_catalog, _world, group.Name, obj);
                bool known = _catalog.BuildingSizes.ContainsKey(group.Name);
                _entities.Add(new MapEntityVisual(group.Name, label, layer, (bounds.Left + bounds.Right) * 0.5f,
                    bounds.Bottom, known ? bounds.Width : fw, known ? bounds.Height : fh, obj, bounds));
            }
        }

        // Also show buried WorldGen geysers so players can spot them on the map!
        foreach (GeyserRecord g in GeyserService.GetGeysers(_save, _catalog).Where(g => g.IsBuried))
        {
            float lx = g.X - originX;
            float ly = g.Y - originY;
            if (lx < 0 || ly < 0 || lx >= _world.Width || ly >= _world.Height) continue;
            _entities.Add(new MapEntityVisual("GeyserGeneric_" + g.TypeId, $"[Buried] {g.DisplayName}", EntityLayer.Geyser, lx, ly, 3, 3, null, new((int)lx - 1, (int)ly, (int)lx + 1, (int)ly + 2)));
        }

        // Draw buildings first, then plants/critters, then geysers, then duplicants on top
        _entities.Sort((a, b) => a.Layer.CompareTo(b.Layer));
        _picked.RemoveAll(o => !_entities.Any(e => e.Record == o));
    }

    private static EntityLayer ClassifyPrefab(string prefab)
    {
        if (prefab is "Minion" or "BionicMinion") return EntityLayer.Duplicant;
        if (prefab.StartsWith("GeyserGeneric", StringComparison.Ordinal) || prefab == "OilWell") return EntityLayer.Geyser;
        if (prefab.Contains("Plant", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Tree", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Fern", StringComparison.OrdinalIgnoreCase))
            return EntityLayer.Plant;
        if (prefab is "Hatch" or "HatchHard" or "HatchVeggie" or "HatchMetal" or "Puft" or "Drecko" or "Pacu" or "Squirrel" or "Moo" or "Crab" or "Mole" or "LightBug" or "OilFloater" or "WoodDeer" or "DivergentBeetle")
            return EntityLayer.Critter;
        if (prefab is "Headquarters" or "Tile" or "InsulationTile" or "MetalTile" or "MeshTile" or "GasPermeableMembrane" or "Ladder" or "FirePole" or "Door" or "ManualPressureDoor" or "PressureDoor" or "Bed" or "LuxuryBed" or "Outhouse" or "FlushToilet" or "WashSink" or "WashBasin" or "Generator" or "ManualGenerator" or "Battery" or "BatterySmart" or "StorageLocker" or "ResearchCenter" or "AdvancedResearchCenter" or "MicrobeMusher" or "CookingStation" or "OxygenDiffuser" or "Electrolyzer" or "GasPump" or "LiquidPump")
            return EntityLayer.Building;
        return prefab.Contains("Tile", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Conduit", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Wire", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Door", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Station", StringComparison.OrdinalIgnoreCase)
            ? EntityLayer.Building
            : EntityLayer.Item;
    }

    private static (int W, int H) EstimateFootprint(string prefab, EntityLayer layer) => layer switch
    {
        EntityLayer.Duplicant => (1, 2),
        EntityLayer.Geyser => (3, 3),
        EntityLayer.Building when prefab == "Headquarters" => (4, 4),
        EntityLayer.Building when prefab.Contains("Tile", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Ladder", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Wire", StringComparison.OrdinalIgnoreCase) || prefab.Contains("Conduit", StringComparison.OrdinalIgnoreCase) => (1, 1),
        EntityLayer.Building => (2, 2),
        EntityLayer.Plant => (1, 2),
        EntityLayer.Critter => (1, 1),
        _ => (1, 1),
    };

    private bool IsSolid(int elementHash) =>
        _elements.TryGet(elementHash, out ElementMember m) && m.Kind == "Solid";

    private bool IsLiquidOrSolid(int elementHash) =>
        _elements.TryGet(elementHash, out ElementMember m) && m.Kind is "Solid" or "Liquid";

    private uint ComputeOverlayColor(int simIdx, GameAssetAtlas atlas)
    {
        if (_grid == null || (uint)simIdx >= (uint)_grid.CellCount) return 0xFF10151C;
        switch (Overlay)
        {
            case MapOverlay.Temperature:
                {
                    float tempK = _grid.Temperature(simIdx);
                    if (!float.IsFinite(tempK) || tempK <= 0.1f) return 0xFF10151C;
                    float c = tempK - 273.15f;
                    return ThermalRamp(c);
                }
            case MapOverlay.Mass:
                {
                    float mass = _grid.Mass(simIdx);
                    if (!float.IsFinite(mass) || mass <= 0f) return 0xFF10151C;
                    double t = Math.Clamp(Math.Log10(mass + 1.0) / 4.0, 0.0, 1.0);
                    return LerpColor(0xFF16243A, 0xFFF4C542, t);
                }
            case MapOverlay.Germs:
                {
                    if (_grid.TryDisease(simIdx, out _, out int count) && count > 0)
                    {
                        double t = Math.Clamp(Math.Log10(count + 1.0) / 6.0, 0.0, 1.0);
                        return LerpColor(0xFF285828, 0xFF8CFF44, t);
                    }

                    return 0xFF141A22;
                }
            case MapOverlay.Radiation:
                {
                    float rad = _grid.Radiation(simIdx);
                    if (!float.IsFinite(rad) || rad <= 0.01f) return 0xFF121820;
                    double t = Math.Clamp(Math.Log10(rad + 1.0) / 3.5, 0.0, 1.0);
                    return LerpColor(0xFF143C32, 0xFF39FF88, t);
                }
            case MapOverlay.Backwall:
                {
                    if (!_grid.HasBackwall) return 0xFF141820;
                    int elem = _grid.Tail(simIdx, 0);
                    return elem == 0 ? 0xFF12161E : atlas.GetElementColor(elem, "Solid");
                }
            default:
                return 0xFF10151C;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_world == null) return;
        ZoomAt(e.GetPosition(this), e.Delta > 0);
        e.Handled = true;
    }

    public void Zoom(bool zoomIn) => ZoomAt(new Point(ActualWidth / 2, ActualHeight / 2), zoomIn);

    private void ZoomAt(Point p, bool zoomIn)
    {
        if (_world == null) return;
        (double wxBefore, double wyBefore) = ScreenToWorld(p.X, p.Y, ActualWidth, ActualHeight);

        double factor = zoomIn ? 1.22 : 1.0 / 1.22;
        _pixelsPerCell = Math.Clamp(_pixelsPerCell * factor, MinZoom, MaxZoom);

        // Keep hovered world point fixed under cursor
        double invZoom = 1.0 / _pixelsPerCell;
        _camX = wxBefore - (p.X - ActualWidth * 0.5) * invZoom;
        _camY = wyBefore + (p.Y - ActualHeight * 0.5) * invZoom;

        _terrainDirty = true;
        InvalidateVisual();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_world == null || _grid == null) return;

        Point pos = e.GetPosition(this);
        if (e.ChangedButton == MouseButton.Middle
            || (e.ChangedButton == MouseButton.Right)
            || (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space)))
        {
            _panning = true;
            _panMoved = false;
            _panAnchorScreen = pos;
            _panAnchorCamX = _camX;
            _panAnchorCamY = _camY;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        if (e.ChangedButton != MouseButton.Left) return;

        (int cx, int cy) = ScreenToCell(pos);
        if (!InBounds(cx, cy)) return;

        _leftDown = true;
        _snapshotTaken = false;
        _dragStartX = cx;
        _dragStartY = cy;
        _selectedX = cx;
        _selectedY = cy;
        CaptureMouse();

        switch (Tool)
        {
            case MapToolMode.Pick:
                if (!PickingCoordinates)
                {
                    bool multi = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
                    var hits = At(cx, cy);
                    var hit = hits.FirstOrDefault(h => _picked.Contains(h.Record!)) ?? hits.FirstOrDefault();
                    if (multi && hit?.Record != null) ToggleObject(hit.Record);
                    else if (!multi && (hit == null || !_picked.Contains(hit.Record!)))
                    {
                        _picked.Clear();
                        if (hit?.Record != null) _picked.Add(hit.Record);
                    }
                    _dragSelection = !multi && hit != null;
                }
                CellSelected?.Invoke(cx, cy);
                InvalidateVisual();
                break;
            case MapToolMode.Paint:
            case MapToolMode.Excavate:
            case MapToolMode.Thermal:
            case MapToolMode.Mass:
                ApplyBrushStroke(cx, cy);
                break;
            case MapToolMode.Fill:
                PushUndoSnapshot();
                int filled = CellEdit.Fill(_grid, _world, cx, cy, Brush);
                FinishMutation($"Filled {filled:N0} cells.");
                break;
            case MapToolMode.Replace:
                PushUndoSnapshot();
                if (CellEdit.TryRead(_grid, _world, cx, cy, out CellBrush target))
                {
                    int replaced = CellEdit.Replace(_grid, _world, target.Element, Brush);
                    FinishMutation($"Replaced {replaced:N0} cells of {_elements.NameOf(target.Element)}.");
                }
                break;
            case MapToolMode.Stamp:
                if (ActiveBlueprint != null && _save != null)
                {
                    BlueprintStampResult res;
                    try
                    {
                        res = BlueprintEngine.StampIntoSave(
                        _save, _world, _grid, _elements, ActiveBlueprint, cx, cy, BlueprintProfile, StampFlipX, StampFlipY, Remember);
                    }
                    catch (Exception ex)
                    {
                        StatusChanged?.Invoke($"Stamp canceled. {ex.Message}");
                        break;
                    }
                    RebuildEntities();
                    string pktNote = res.ConduitPacketsPrimed > 0 ? $", {res.ConduitPacketsPrimed} conduit packets primed" : "";
                    FinishMutation($"Stamped '{ActiveBlueprint.Name}' at ({cx}, {cy}): {res.CellsWritten:N0} cells, {res.BuildingsPlaced} buildings{pktNote}.");
                }
                else if (StampRegion != null)
                {
                    PushUndoSnapshot();
                    CellRegion reg = StampRegion;
                    if (StampFlipX) reg = CellEdit.FlipHorizontal(reg);
                    if (StampFlipY) reg = CellEdit.FlipVertical(reg);
                    int stamped = CellEdit.Stamp(_grid, _world, cx, cy, reg);
                    FinishMutation($"Stamped {stamped:N0} cells ({reg.Width}×{reg.Height}).");
                }
                break;
            case MapToolMode.Line:
            case MapToolMode.Room:
            case MapToolMode.Box:
            case MapToolMode.Copy:
                InvalidateVisual();
                break;
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_world == null || _grid == null) return;

        Point pos = e.GetPosition(this);
        if (_panning)
        {
            Vector delta = pos - _panAnchorScreen;
            if (Math.Abs(delta.X) > 3 || Math.Abs(delta.Y) > 3) _panMoved = true;
            _camX = _panAnchorCamX - (delta.X / _pixelsPerCell);
            _camY = _panAnchorCamY + (delta.Y / _pixelsPerCell);
            _terrainDirty = true;
            InvalidateVisual();
            return;
        }

        (int cx, int cy) = ScreenToCell(pos);
        if (cx != _hoverX || cy != _hoverY)
        {
            _hoverX = cx;
            _hoverY = cy;
            if (InBounds(cx, cy))
            {
                if (_leftDown && _dragSelection)
                {
                    var (dx, dy) = DragOffset(cx, cy);
                    SetPreview(dx, dy);
                }
                CellHovered?.Invoke(cx, cy);
                if (_leftDown && Tool is MapToolMode.Paint or MapToolMode.Excavate or MapToolMode.Thermal or MapToolMode.Mass)
                {
                    ApplyBrushStroke(cx, cy);
                }
                else
                {
                    InvalidateVisual();
                }
            }
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_panning && (e.ChangedButton is MouseButton.Middle or MouseButton.Right or MouseButton.Left))
        {
            _panning = false;
            ReleaseMouseCapture();
            // Right-click tap (without dragging) acts as eyedropper!
            if (e.ChangedButton == MouseButton.Right && !_panMoved)
            {
                (int sx, int sy) = ScreenToCell(e.GetPosition(this));
                if (InBounds(sx, sy))
                {
                    SampleAt(sx, sy);
                }
            }

            e.Handled = true;
            return;
        }

        if (!_leftDown || e.ChangedButton != MouseButton.Left) return;
        _leftDown = false;
        ReleaseMouseCapture();
        if (_dragSelection)
        {
            _dragSelection = false;
            SetPreview();
            (int x, int y) = ScreenToCell(e.GetPosition(this));
            if (InBounds(x, y))
            {
                var (dx, dy) = DragOffset(x, y);
                MovePicked(dx, dy);
            }
            return;
        }

        if (_world == null || _grid == null || _world.Width <= 0 || _world.Height <= 0) return;
        (int cx, int cy) = ScreenToCell(e.GetPosition(this));
        cx = Math.Clamp(cx, 0, _world.Width - 1);
        cy = Math.Clamp(cy, 0, _world.Height - 1);

        if (Tool == MapToolMode.Box)
        {
            PushUndoSnapshot();
            int painted = CellEdit.Box(_grid, _world, _dragStartX, _dragStartY, cx, cy, Brush);
            FinishMutation($"Box painted {painted:N0} cells.");
        }
        else if (Tool == MapToolMode.Line)
        {
            PushUndoSnapshot();
            (int ex, int ey) = SnapLineEndpoint(_dragStartX, _dragStartY, cx, cy);
            ex = Math.Clamp(ex, 0, _world.Width - 1);
            ey = Math.Clamp(ey, 0, _world.Height - 1);
            int painted = CellEdit.Line(_grid, _world, _dragStartX, _dragStartY, ex, ey, BrushRadius, CircleBrush, Brush);
            FinishMutation($"Line painted {painted:N0} cells.");
        }
        else if (Tool == MapToolMode.Room)
        {
            PushUndoSnapshot();
            int painted = CellEdit.RoomShell(_grid, _world, _dragStartX, _dragStartY, cx, cy, Brush, GetInteriorBrush());
            int w = Math.Abs(cx - _dragStartX) + 1;
            int h = Math.Abs(cy - _dragStartY) + 1;
            int innerArea = Math.Max(0, w - 2) * Math.Max(0, h - 2);
            FinishMutation($"Built {w}×{h} Room Shell ({innerArea} interior tiles, {painted:N0} cells written).");
        }
        else if (Tool == MapToolMode.Copy)
        {
            CellRegion copied = CellEdit.Copy(_grid, _world, _dragStartX, _dragStartY, cx, cy);
            StampRegion = copied;
            ActiveBlueprint = null;
            if (_save != null)
            {
                ColonyBlueprint capturedBp = BlueprintEngine.CaptureFromSave(
                    _save, _world, _grid, _elements, _dragStartX, _dragStartY, cx, cy, $"Captured {copied.Width}×{copied.Height}");
                LastCapturedBlueprint = capturedBp;
                ActiveBlueprint = capturedBp;
                BlueprintCaptured?.Invoke(capturedBp);
            }

            RegionCopied?.Invoke(copied);
            int bCount = LastCapturedBlueprint?.Buildings.Count ?? 0;
            StatusChanged?.Invoke($"Copied {copied.Width}×{copied.Height} region ({bCount} buildings) onto stamp.");
            InvalidateVisual();
        }
        else if (Tool is MapToolMode.Paint or MapToolMode.Excavate or MapToolMode.Thermal or MapToolMode.Mass && _snapshotTaken)
        {
            CellSelected?.Invoke(cx, cy);
            GridEdited?.Invoke();
        }
    }

    private void ApplyBrushStroke(int cx, int cy)
    {
        if (_grid == null || _world == null) return;
        if (!_snapshotTaken)
        {
            PushUndoSnapshot();
            _snapshotTaken = true;
        }

        switch (Tool)
        {
            case MapToolMode.Excavate:
                CellEdit.ExcavateRadius(_grid, _world, cx, cy, BrushRadius, CircleBrush, _elements, GetInteriorBrush());
                break;
            case MapToolMode.Thermal:
                CellEdit.PaintTemperatureRadius(_grid, _world, cx, cy, BrushRadius, CircleBrush, Math.Max(1f, Brush.Temperature));
                break;
            case MapToolMode.Mass:
                CellEdit.PaintMassRadius(_grid, _world, cx, cy, BrushRadius, CircleBrush, Math.Max(0.001f, Brush.Mass));
                break;
            default:
                CellEdit.PaintRadius(_grid, _world, cx, cy, BrushRadius, CircleBrush, Brush);
                break;
        }

        _selectedX = cx;
        _selectedY = cy;
        _terrainDirty = true;
        InvalidateVisual();
    }

    private void FinishMutation(string message)
    {
        _terrainDirty = true;
        InvalidateVisual();
        StatusChanged?.Invoke(message);
        CellSelected?.Invoke(_selectedX, _selectedY);
        GridEdited?.Invoke();
    }

    private bool InBounds(int x, int y) =>
        _world != null && (uint)x < (uint)_world.Width && (uint)y < (uint)_world.Height;

    private (double X, double Y) ScreenToWorld(double sx, double sy, double vpW, double vpH)
    {
        double inv = 1.0 / _pixelsPerCell;
        return (_camX + (sx - vpW * 0.5) * inv, _camY - (sy - vpH * 0.5) * inv);
    }

    private (int X, int Y) ScreenToCell(Point screen)
    {
        (double wx, double wy) = ScreenToWorld(screen.X, screen.Y, ActualWidth, ActualHeight);
        return ((int)Math.Floor(wx), (int)Math.Floor(wy));
    }

    private Point WorldToScreen(double wx, double wy, double vpW, double vpH) =>
        new((wx - _camX) * _pixelsPerCell + vpW * 0.5, (_camY - wy) * _pixelsPerCell + vpH * 0.5);

    private Rect CellRect(int cx, int cy, double vpW, double vpH)
    {
        Point tl = WorldToScreen(cx, cy + 1, vpW, vpH);
        return new Rect(tl.X, tl.Y, _pixelsPerCell, _pixelsPerCell);
    }

    private Rect CellsRect(int x0, int y0, int x1, int y1, double vpW, double vpH)
    {
        Point tl = WorldToScreen(x0, y1 + 1, vpW, vpH);
        Point br = WorldToScreen(x1 + 1, y0, vpW, vpH);
        return new Rect(tl, br);
    }

    private static void FillRect(byte[] buffer, int strideW, int x0, int y0, int x1, int y1, uint argb)
    {
        if (strideW <= 0 || buffer.Length < strideW * 4) return;
        int maxH = buffer.Length / (strideW * 4);
        x0 = Math.Clamp(x0, 0, strideW);
        x1 = Math.Clamp(x1, 0, strideW);
        y0 = Math.Clamp(y0, 0, maxH);
        y1 = Math.Clamp(y1, 0, maxH);
        if (x1 <= x0 || y1 <= y0) return;

        byte b = (byte)(argb & 0xFF);
        byte g = (byte)((argb >> 8) & 0xFF);
        byte r = (byte)((argb >> 16) & 0xFF);
        for (int y = y0; y < y1; y++)
        {
            int row = y * strideW * 4;
            for (int x = x0; x < x1; x++)
            {
                int d = row + (x * 4);
                buffer[d] = b;
                buffer[d + 1] = g;
                buffer[d + 2] = r;
                buffer[d + 3] = 255;
            }
        }
    }

    private static uint BlendOverBg(uint fg, float alpha, uint bg)
    {
        float inv = 1f - alpha;
        byte r = (byte)Math.Clamp(((fg >> 16) & 0xFF) * alpha + ((bg >> 16) & 0xFF) * inv, 0, 255);
        byte g = (byte)Math.Clamp(((fg >> 8) & 0xFF) * alpha + ((bg >> 8) & 0xFF) * inv, 0, 255);
        byte b = (byte)Math.Clamp((fg & 0xFF) * alpha + (bg & 0xFF) * inv, 0, 255);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    private static uint DimColor(uint argb)
    {
        byte r = (byte)(((argb >> 16) & 0xFF) * 35 / 100);
        byte g = (byte)(((argb >> 8) & 0xFF) * 35 / 100);
        byte b = (byte)((argb & 0xFF) * 35 / 100);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    private static uint BrightenColor(uint argb, int add)
    {
        byte r = (byte)Math.Clamp(((argb >> 16) & 0xFF) + add, 0, 255);
        byte g = (byte)Math.Clamp(((argb >> 8) & 0xFF) + add, 0, 255);
        byte b = (byte)Math.Clamp((argb & 0xFF) + add, 0, 255);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
    }

    private static uint ThermalRamp(float celsius)
    {
        if (celsius < -40f) return LerpColor(0xFF1A256E, 0xFF2274D4, Math.Clamp((celsius + 120f) / 80f, 0f, 1f));
        if (celsius < 10f) return LerpColor(0xFF2274D4, 0xFF39C4A4, (celsius + 40f) / 50f);
        if (celsius < 32f) return LerpColor(0xFF39C4A4, 0xFF54D858, (celsius - 10f) / 22f);
        if (celsius < 65f) return LerpColor(0xFF54D858, 0xFFF2C83B, (celsius - 32f) / 33f);
        if (celsius < 140f) return LerpColor(0xFFF2C83B, 0xFFF05532, (celsius - 65f) / 75f);
        return LerpColor(0xFFF05532, 0xFFFFEFE0, Math.Clamp((celsius - 140f) / 600f, 0f, 1f));
    }

    private static uint LerpColor(uint a, uint b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        byte r = (byte)(((a >> 16) & 0xFF) + (((b >> 16) & 0xFF) - ((a >> 16) & 0xFF)) * t);
        byte g = (byte)(((a >> 8) & 0xFF) + (((b >> 8) & 0xFF) - ((a >> 8) & 0xFF)) * t);
        byte bl = (byte)((a & 0xFF) + ((b & 0xFF) - (a & 0xFF)) * t);
        return 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | bl;
    }
}
