using PhotoSauce.MagicScaler;
using PhotoSauce.NativeCodecs.Libwebp;

namespace ErhioLab.Craft.Launcher.SystemTools;

internal static class LauncherImageCodecs
{
    private static readonly Lazy<bool> Codecs = new(() =>
    {
        CodecManager.Configure(codecs => codecs.UseLibwebp());
        return true;
    });

    internal static void EnsureConfigured() => _ = Codecs.Value;
}
