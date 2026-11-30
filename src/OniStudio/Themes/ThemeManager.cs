using System.Windows;
using System.Windows.Media;

namespace OniStudio.Themes;

public static class ThemeManager
{
    public static bool IsDark { get; private set; } = true;

    public static void Apply(bool dark)
    {
        IsDark = dark;
        ResourceDictionary res = Application.Current.Resources;
        if (dark)
        {
            Set(res, "App.Background", 17, 21, 28);
            Set(res, "App.Surface", 23, 29, 39);
            Set(res, "App.Panel", 29, 36, 48);
            Set(res, "App.Inset", 20, 25, 34);
            Set(res, "App.Hover", 40, 50, 66);
            Set(res, "App.Line", 49, 61, 80);
            Set(res, "App.Text", 232, 238, 246);
            Set(res, "App.Muted", 142, 158, 179);
            Set(res, "App.Accent", 232, 160, 74);
            Set(res, "App.AccentText", 22, 16, 8);
            Set(res, "App.Danger", 224, 98, 98);
            Set(res, "App.Success", 76, 195, 138);
        }
        else
        {
            Set(res, "App.Background", 242, 245, 249);
            Set(res, "App.Surface", 250, 251, 253);
            Set(res, "App.Panel", 255, 255, 255);
            Set(res, "App.Inset", 246, 248, 251);
            Set(res, "App.Hover", 232, 238, 246);
            Set(res, "App.Line", 203, 213, 225);
            Set(res, "App.Text", 23, 30, 41);
            Set(res, "App.Muted", 94, 108, 128);
            Set(res, "App.Accent", 214, 132, 36);
            Set(res, "App.AccentText", 255, 255, 255);
            Set(res, "App.Danger", 204, 64, 64);
            Set(res, "App.Success", 36, 148, 96);
        }
    }

    private static void Set(ResourceDictionary res, string key, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        res[key] = brush;
    }
}
