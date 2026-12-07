using Avalonia.Media;
using Avalonia.Svg.Skia;
using IconifyBundle;

namespace SkyCD.Plugin.InternetSource.Ftp.Icons;

internal static class TwemojiIcons
{
    public static IImage Create(Icon icon) => new SvgImage { Source = SvgSource.LoadFromSvg(icon.Svg) };
}
