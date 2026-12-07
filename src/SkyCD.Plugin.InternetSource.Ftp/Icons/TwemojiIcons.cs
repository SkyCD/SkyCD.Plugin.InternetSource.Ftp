using System.Resources;
using Avalonia.Media;
using Avalonia.Svg.Skia;

namespace SkyCD.Plugin.InternetSource.Ftp.Icons;

internal static class TwemojiIcons
{
    public static IImage Load(string name)
    {
        var resourceName = $"{typeof(TwemojiIcons).Namespace}.{name}.svg";
        using var stream = typeof(TwemojiIcons).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new MissingManifestResourceException(resourceName);
        return new SvgImage { Source = SvgSource.LoadFromStream(stream) };
    }
}
