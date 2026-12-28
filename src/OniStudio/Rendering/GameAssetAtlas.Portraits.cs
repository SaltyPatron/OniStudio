using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OniSave.Assets;
using OniSave.Host;
using OniSave.Sim;

namespace OniStudio.Rendering;

public sealed partial class GameAssetAtlas
{
    private KAnimPose[]? _idle;
    private sealed record Layer(BitmapSource Image, Rect Bounds);
    private readonly Dictionary<string, Dictionary<(string Symbol, int Frame), Layer>> _layers = [];
    private static readonly string[] BodySlots =
        ["torso", "neck", "arm_upper", "arm_lower", "arm_lower_sleeve", "arm_sleeve", "cuff", "belt", "hand_paint", "pelvis", "leg_skin", "leg", "foot"];

    // Keep cropped layers for the idle pose. Retaining every decoded atlas would cost
    // tens of megabytes per swap sheet and grow with every clothing change.
    private Dictionary<(string, int), Layer> ReadLayers(string stem)
    {
        if (_layers.TryGetValue(stem, out var cached)) return cached;
        Dictionary<(string, int), Layer> layers = [];
        if (_liveArchive?.ReadTextAssetBytes(stem + "_build") is not { } bytes ||
            !KAnimBuild.TryRead(bytes, out var build) || build == null) return layers;
        var wanted = _idle!.Select(p => p.Frame).Append(0).Distinct().ToArray();
        foreach (var sheet in build.Symbols.SelectMany(s => s.Frames).Select(f => f.ImageIndex).Distinct())
        {
            if (!_liveArchive.TryDecodeTexture($"{stem}_{sheet}", out var pixels, out var w, out var h) || pixels == null) continue;
            foreach (var symbol in build.Symbols)
            foreach (var frame in symbol.Frames)
            {
                if (frame.ImageIndex != sheet || frame.BboxWidth <= 0 || frame.BboxHeight <= 0 || symbol.Name == "ui") continue;
                foreach (var index in wanted)
                {
                    if (index < frame.SourceFrame || index - frame.SourceFrame >= frame.Duration) continue;
                    if (CropSprite(pixels, w, h, frame) is not { } image) continue;
                    layers[(symbol.Name, index)] = new(image, new Rect(frame.BboxX - frame.BboxWidth / 2,
                        frame.BboxY - frame.BboxHeight / 2, frame.BboxWidth, frame.BboxHeight));
                }
            }
        }
        return _layers[stem] = layers;
    }

    public BitmapSource? RenderDuplicantPortrait(int headShape, int eyes, int mouth, int hair, string? hat,
        int body, int skin, IReadOnlyList<GameCatalog.ClothingInfo> clothing)
    {
        lock (_archiveLock)
        {
            _liveArchive ??= UnityAssetArchive.OpenDefault();
            if (_liveArchive == null) return null;
            _idle ??= KAnimPose.ReadFirstFrame(_liveArchive.ReadTextAssetBytes("anim_idles_default_anim") ?? []);
            var slots = new Dictionary<int, (string Sheet, string Name)>();
            void Bind(string key, string sheet, string symbol) => slots[ElementNames.Sdbm(key)] = (sheet, symbol);
            Bind("snapto_headshape", "head_swap", $"headshape_{headShape:D3}");
            Bind("snapto_eyes", "head_swap", $"eyes_{eyes:D3}");
            Bind("snapto_mouth", "head_swap", $"mouth_{mouth:D3}");
            if (!string.IsNullOrEmpty(hat) && ReadLayers("hat_swap").ContainsKey((hat, 0)))
            {
                Bind("snapto_hat", "hat_swap", hat);
                Bind("snapto_hat_hair", "hair_swap", $"hat_hair_{hair:D3}");
            }
            else Bind("snapto_hair", "hair_swap", $"hair_{hair:D3}");
            foreach (string name in BodySlots)
            {
                int id = name is "arm_upper" or "arm_lower" or "leg_skin" ? skin : body;
                string symbol = $"{name}_{id:D3}";
                if (ReadLayers("body_swap").ContainsKey((symbol, 0))) Bind(name, "body_swap", symbol);
                else Bind(name, "body_comp_default", name);
            }
            foreach (var item in clothing)
            {
                string stem = Path.GetFileNameWithoutExtension(item.AnimFile).Replace("_kanim", "", StringComparison.Ordinal);
                var layers = ReadLayers(stem);
                foreach (string name in BodySlots)
                    if (layers.ContainsKey((name, 0))) Bind(name, stem, name);
            }

            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                foreach (var part in _idle.Reverse())
                {
                    if (!slots.TryGetValue(part.SymbolHash, out var slot)) continue;
                    var sheet = ReadLayers(slot.Sheet);
                    if (!sheet.TryGetValue((slot.Name, part.Frame), out var layer) &&
                        !sheet.TryGetValue((slot.Name, 0), out layer)) continue;
                    var m = part.Transform;
                    dc.PushTransform(new MatrixTransform(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32));
                    dc.DrawImage(layer.Image, layer.Bounds);
                    dc.Pop();
                }
            }
            Rect rect = drawing.Bounds;
            if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) return null;
            const int width = 240, height = 320;
            double zoom = Math.Min((width - 8) / rect.Width, (height - 8) / rect.Height);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new MatrixTransform(zoom, 0, 0, zoom,
                    width / 2 - zoom * (rect.X + rect.Width / 2), height / 2 - zoom * (rect.Y + rect.Height / 2)));
                dc.DrawDrawing(drawing);
                dc.Pop();
            }
            var result = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            result.Render(visual);
            result.Freeze();
            return result;
        }
    }
}
