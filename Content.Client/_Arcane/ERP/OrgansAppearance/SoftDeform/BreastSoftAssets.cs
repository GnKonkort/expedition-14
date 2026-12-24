using Robust.Shared.ContentPack;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Arcane.ERP.OrgansAppearance.SoftDeform;

/// <summary>
/// Loads breast and jumpsuit overlay RSI sheets for CPU warping.
/// Principle adapted from Body Soft Physics by SANGUO / Sideria
/// (https://github.com/sanguodxj-byte/Bodyphysics). See docs/soft-body-deform/ATTRIBUTION.md.
/// </summary>
internal sealed class BreastSoftAssets : IDisposable
{
    private static readonly ResPath HumanRsi = new("/Textures/_Arcane/ERP/Mobs/Breasts/human.rsi");
    private static readonly string[] SizeStates = ["aa", "b", "c", "d"];

    private readonly IResourceManager _resources;
    private readonly Dictionary<string, Image<Rgba32>?> _sheets = new();

    public BreastSoftAssets(IResourceManager resources)
    {
        _resources = resources;
    }

    public static bool IsHumanBreastRsi(ResPath path)
    {
        var text = path.ToString().Replace('\\', '/');
        return text.Contains("/Breasts/human.rsi", StringComparison.OrdinalIgnoreCase)
               || text.EndsWith("Breasts/human.rsi", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsJumpsuitOverlayRsi(ResPath path)
    {
        var text = path.ToString().Replace('\\', '/');
        return text.Contains("/jumpsuit-stretch/", StringComparison.OrdinalIgnoreCase);
    }

    public static string SizeState(int size)
        => SizeStates[Math.Clamp(size, 1, SizeStates.Length) - 1];

    public bool TryGetHumanSheet(string state, out Image<Rgba32> sheet)
        => TryGetSheet(HumanRsi / $"{state}.png", out sheet);

    public bool TryGetRsiSheet(ResPath rsiPath, string state, out Image<Rgba32> sheet)
        => TryGetSheet(NormalizeRsi(rsiPath) / $"{state}.png", out sheet);

    public bool TryGetSheet(ResPath pngPath, out Image<Rgba32> sheet)
    {
        var key = pngPath.ToString();
        if (_sheets.TryGetValue(key, out var cached))
        {
            sheet = cached!;
            return cached != null;
        }

        if (!_resources.TryContentFileRead(pngPath, out var stream))
        {
            sheet = null!;
            return false;
        }

        using (stream)
        {
            var image = Image.Load<Rgba32>(stream);
            if (image.Width < 64 || image.Height < 64)
            {
                image.Dispose();
                sheet = null!;
                return false;
            }

            _sheets[key] = image;
            sheet = image;
            return true;
        }
    }

    public void Dispose()
    {
        foreach (var image in _sheets.Values)
            image?.Dispose();

        _sheets.Clear();
    }

    private static ResPath NormalizeRsi(ResPath path)
    {
        var text = path.ToString().Replace('\\', '/').Trim('/');
        if (text.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase))
            return new ResPath("/" + text);

        return new ResPath("/Textures/") / text;
    }
}
