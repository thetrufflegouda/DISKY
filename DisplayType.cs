using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace Disky;

internal sealed class DisplayType : IDisposable
{
    private readonly PrivateFontCollection collection = new();
    private readonly FontFamily family;
    private readonly nint buffer;
    private readonly nint nativeFont;
    private readonly FontStyle style;

    public DisplayType()
    {
        using var stream = FaceplateArt.Resource("DSEG14Classic-Bold.ttf");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var data = bytes.ToArray();
        buffer = Marshal.AllocHGlobal(data.Length);
        try
        {
            Marshal.Copy(data, 0, buffer, data.Length);
            collection.AddMemoryFont(buffer, data.Length);
            family = collection.Families.Single();
            style = family.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular;
            nativeFont = AddFontMemResourceEx(buffer, (uint)data.Length, nint.Zero, out _);
            if (nativeFont == nint.Zero)
                throw new InvalidOperationException("Windows could not load the segmented input font.");
        }
        catch
        {
            family?.Dispose();
            collection.Dispose();
            Marshal.FreeHGlobal(buffer);
            throw;
        }
    }

    public Font Face(float size) => new(family, size, style, GraphicsUnit.Pixel);

    public void Dispose()
    {
        if (nativeFont != nint.Zero)
            _ = RemoveFontMemResourceEx(nativeFont);
        family.Dispose();
        collection.Dispose();
        Marshal.FreeHGlobal(buffer);
    }

    [DllImport("gdi32.dll")]
    private static extern nint AddFontMemResourceEx(nint fileView, uint length, nint reserved, out uint fonts);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveFontMemResourceEx(nint handle);
}
