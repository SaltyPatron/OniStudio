using System.Text.Json;
using System.Text.Json.Serialization;

namespace OniSave.Sim;

/// <summary>
/// Named brushes and regions. The file is the app's own JSON. It holds no game assets.
/// A saved region stops at <see cref="MaxCells"/> cells. A larger copy can stay in the session stamp.
/// </summary>
public sealed class EditTemplates
{
    public const int MaxCells = 262144;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;
    private readonly List<SavedBrush> _brushes = [];
    private readonly List<SavedRegion> _regions = [];

    private EditTemplates(string path)
    {
        _path = path;
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OniStudio",
        "templates.json");

    public IReadOnlyList<SavedBrush> Brushes => _brushes;

    public IReadOnlyList<SavedRegion> Regions => _regions;

    public static EditTemplates Load()
    {
        return Load(DefaultPath);
    }

    public static EditTemplates Load(string path)
    {
        var library = new EditTemplates(path);
        if (!File.Exists(path))
        {
            return library;
        }

        try
        {
            TemplateFile? file = JsonSerializer.Deserialize<TemplateFile>(File.ReadAllBytes(path), Options);
            if (file == null)
            {
                return library;
            }

            foreach (SavedBrush brush in file.Brushes ?? [])
            {
                if (ValidName(brush.Name) && Finite(brush.ToBrush()))
                {
                    library._brushes.Add(brush);
                }
            }

            foreach (SavedRegion region in file.Regions ?? [])
            {
                if (region.ToRegion() != null && ValidName(region.Name))
                {
                    library._regions.Add(region);
                }
            }
        }
        catch (JsonException)
        {
            Quarantine(path);
            return new EditTemplates(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return library;
        }

        return library;
    }

    public bool TryPutBrush(string name, CellBrush brush, out string error)
    {
        error = "";
        if (!ValidName(name))
        {
            error = name.Trim().Length == 0 ? "Name the brush." : "The name is too long.";
            return false;
        }

        if (!Finite(brush))
        {
            error = "The brush needs finite numbers.";
            return false;
        }

        name = name.Trim();
        var next = _brushes.Where(item => !item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        next.Add(SavedBrush.From(name, brush));
        if (!TryWrite(next, _regions, out error))
        {
            return false;
        }

        _brushes.Clear();
        _brushes.AddRange(next);
        return true;
    }

    public bool TryPutRegion(string name, CellRegion region, out string error)
    {
        error = "";
        if (!ValidName(name))
        {
            error = name.Trim().Length == 0 ? "Name the region." : "The name is too long.";
            return false;
        }

        if (region.Cells.Length > MaxCells)
        {
            error = $"Saved regions stop at {MaxCells} cells (512 × 512). This one is {region.Width} × {region.Height} and stays on the stamp.";
            return false;
        }

        if (!region.Cells.All(Finite))
        {
            error = "The region needs finite numbers.";
            return false;
        }

        name = name.Trim();
        var next = _regions.Where(item => !item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        next.Add(SavedRegion.From(name, region));
        if (!TryWrite(_brushes, next, out error))
        {
            return false;
        }

        _regions.Clear();
        _regions.AddRange(next);
        return true;
    }

    private bool TryWrite(List<SavedBrush> brushes, List<SavedRegion> regions, out string error)
    {
        error = "";
        try
        {
            string? folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            var file = new TemplateFile { Brushes = brushes, Regions = regions };
            string temp = _path + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(file, Options));
            File.Move(temp, _path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool ValidName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return name.Trim().Length <= 80;
    }

    private static bool Finite(CellBrush brush)
    {
        return float.IsFinite(brush.Temperature) && float.IsFinite(brush.Mass) && float.IsFinite(brush.Radiation);
    }

    private static void Quarantine(string path)
    {
        try
        {
            File.Move(path, path + ".bak", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public sealed class SavedBrush
    {
        public string Name { get; set; } = "";

        public int Element { get; set; }

        public float Temperature { get; set; }

        public float Mass { get; set; }

        public float Radiation { get; set; }

        public int Disease { get; set; }

        public int DiseaseCount { get; set; }

        public CellBrush ToBrush()
        {
            return new CellBrush(Element, Temperature, Mass, Radiation, Disease, DiseaseCount);
        }

        public static SavedBrush From(string name, CellBrush brush)
        {
            return new SavedBrush
            {
                Name = name,
                Element = brush.Element,
                Temperature = brush.Temperature,
                Mass = brush.Mass,
                Radiation = brush.Radiation,
                Disease = brush.Disease,
                DiseaseCount = brush.DiseaseCount,
            };
        }

        public override string ToString() => Name;
    }

    public sealed class SavedRegion
    {
        public string Name { get; set; } = "";

        public int Width { get; set; }

        public int Height { get; set; }

        public List<SavedBrush>? Cells { get; set; }

        public CellRegion? ToRegion()
        {
            if (Width <= 0 || Height <= 0 || Cells == null)
            {
                return null;
            }

            long count = (long)Width * Height;
            if (count != Cells.Count || count > MaxCells)
            {
                return null;
            }

            var cells = new CellBrush[Cells.Count];
            for (int i = 0; i < Cells.Count; i++)
            {
                cells[i] = Cells[i].ToBrush();
                if (!Finite(cells[i]))
                {
                    return null;
                }
            }

            return new CellRegion(Width, Height, cells);
        }

        public static SavedRegion From(string name, CellRegion region)
        {
            return new SavedRegion
            {
                Name = name,
                Width = region.Width,
                Height = region.Height,
                Cells = region.Cells.Select(cell => SavedBrush.From("", cell)).ToList(),
            };
        }

        public override string ToString() => Name;
    }

    private sealed class TemplateFile
    {
        public List<SavedBrush>? Brushes { get; set; }

        public List<SavedRegion>? Regions { get; set; }
    }
}
