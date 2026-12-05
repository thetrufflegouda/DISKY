using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;

namespace Disky;

internal sealed record PhotoBounds(int X, int Y, int Width, int Height)
{
    public Rectangle Rectangle => new(X, Y, Width, Height);
}

internal sealed record PhotoLayout(PhotoBounds Glass, PhotoBounds[] Lamps, PhotoBounds[] Keys, PhotoBounds[] Modes,
    Point[] Outline);

internal sealed class FaceplateArt : IDisposable
{
    private const int ModeStates = 4;

    private readonly Bitmap photo;
    private readonly Bitmap states;
    private readonly Bitmap modes;
    public PhotoLayout Layout { get; }
    public int Width => photo.Width;
    public int Height => photo.Height;

    public FaceplateArt()
    {
        using var layout = Resource("faceplate-layout.json");
        Layout = JsonSerializer.Deserialize<PhotoLayout>(layout, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidOperationException("The faceplate geometry is missing.");
        photo = Read("faceplate.jpg");
        states = Read("faceplate-states.png");
        modes = Read("value-keys.png");
    }

    public static Stream Resource(string name) => typeof(FaceplateArt).Assembly.GetManifestResourceStream($"Disky.Assets.{name}")
        ?? throw new InvalidOperationException($"The application asset {name} is missing.");

    private static Bitmap Read(string name)
    {
        using var asset = Resource(name);
        using var image = new Bitmap(asset);
        return new Bitmap(image);
    }

    public void Paint(Graphics graphics, Rectangle destination, Rectangle source, float state = 0f)
    {
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY);
        graphics.DrawImage(photo, destination, source.X, source.Y, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        if (state <= .01f)
            return;
        attributes.SetColorMatrix(new ColorMatrix { Matrix33 = Math.Min(1, state) });
        graphics.DrawImage(states, destination, source.X, source.Y, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
    }

    public void PaintMode(Graphics graphics, Rectangle destination, int slot, float light, float depth)
    {
        int cellWidth = modes.Width / ModeStates;
        int cellHeight = modes.Height / Layout.Modes.Length;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        using var attributes = new ImageAttributes();
        attributes.SetWrapMode(WrapMode.TileFlipXY);
        DrawMode(0, 1);
        DrawMode(1, light);
        DrawMode(2, depth);
        DrawMode(3, light * depth);

        void DrawMode(int state, float opacity)
        {
            if (opacity <= .01f)
                return;
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
            graphics.DrawImage(modes, destination, cellWidth * state, cellHeight * slot,
                cellWidth, cellHeight, GraphicsUnit.Pixel, attributes);
        }
    }

    public void Dispose()
    {
        modes.Dispose();
        states.Dispose();
        photo.Dispose();
    }
}

internal sealed class MountedFaceplate
{
    private readonly FaceplateArt art;
    public Rectangle Frame { get; }

    public MountedFaceplate(FaceplateArt art, Size client)
    {
        this.art = art;
        Frame = InstrumentSize.Fit(client);
    }

    public Rectangle Place(PhotoBounds bounds)
    {
        var source = bounds.Rectangle;
        return Rectangle.FromLTRB(ProjectX(source.Left), ProjectY(source.Top),
            ProjectX(source.Right), ProjectY(source.Bottom));
    }

    private int ProjectX(int x) => Frame.Left + (int)Math.Round(x * Frame.Width / (double)art.Width);
    private int ProjectY(int y) => Frame.Top + (int)Math.Round(y * Frame.Height / (double)art.Height);

    public Region CreateRegion()
    {
        using var outline = new GraphicsPath();
        outline.AddPolygon(art.Layout.Outline.Select(point => new Point(ProjectX(point.X), ProjectY(point.Y))).ToArray());
        return new Region(outline);
    }

    public void Draw(Graphics graphics) => art.Paint(graphics, Frame, new(0, 0, art.Width, art.Height));

    public void DrawGlass(Graphics graphics)
    {
        var glass = art.Layout.Glass;
        art.Paint(graphics, new(Point.Empty, Place(glass).Size), glass.Rectangle);
    }
}
