using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Text;

namespace Disky;

internal sealed record ScreenLine(string Label, string Value = "", Signal Lamps = Signal.None,
    string? Description = null, bool Selected = false, bool? Checked = null, bool Picked = false,
    string? CapacitySensorId = null);

internal sealed record SensorOrderPage(string GroupId, int Start, int Page, int Pages);

internal sealed record ScreenPage(string Title, IReadOnlyList<ScreenLine> Lines, string Footer = "", string Notice = "",
    string? AccessibleTitle = null, bool Selectable = false, ValueMode? Mode = null, string? MixName = null,
    SensorOrderPage? Order = null);

internal sealed class GlassDisplay : Control
{
    private readonly InstrumentKey speaker;
    private readonly DisplayType type = new();
    private readonly TextBox nameInput;
    private Font nameFont;
    private bool syncingName;
    private Action<Graphics>? backing;
    private Bitmap? emission;
    private readonly List<RectangleF> entryTargets = [];
    private readonly System.Windows.Forms.Timer dragPaging = new() { Interval = 550 };
    private (string GroupId, int Index, Rectangle Threshold)? dragStart;
    private Point dragPoint;
    private bool dragging;
    private RectangleF pagerTarget;
    private ScreenPage page = new("", []);
    internal ScreenPage ReviewPage => page;
    private float scale = 1f;
    public int ColumnCount => Math.Max(1, (int)((Width - 12 * scale) / (217 * scale)));
    public int LinesPerColumn => Math.Max(1, (int)((Height - 61 * scale) / (36 * scale)));
    public int Capacity => ColumnCount * LinesPerColumn;
    public event EventHandler? CapacityChanged;
    public event Action<int>? EntryClicked;
    public event Action<string>? CapacityUnitClicked;
    public event Action<string, int, int>? SensorDropped;
    public event Action<string, int>? DragPageRequested;
    public event Action<string>? MixNameChanged;
    public event EventHandler? PagerClicked;

    internal bool TypingMixName => nameInput.Visible && nameInput.Focused;
    public string? DraggingGroup => dragging ? dragStart?.GroupId : null;

    public GlassDisplay(InstrumentKey speaker)
    {
        this.speaker = speaker;
        nameFont = type.Face(15);
        nameInput = new()
        {
            AccessibleName = "New group name",
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(14, 23, 8),
            ForeColor = Color.FromArgb(190, 246, 107),
            Font = nameFont,
            MaxLength = 17,
            Visible = false
        };
        nameInput.TextChanged += (_, _) =>
        {
            if (!syncingName && page.MixName is not null)
                MixNameChanged?.Invoke(nameInput.Text);
        };
        Controls.Add(nameInput);
        Controls.Add(speaker);
        dragPaging.Tick += (_, _) =>
        {
            int step = DragPageDirection();
            if (step != 0 && DraggingGroup is string group)
                DragPageRequested?.Invoke(group, step);
            UpdateDragPaging();
        };
        speaker.PaintGlass = PaintSpeakerBacking;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        BackColor = Color.FromArgb(11, 19, 9);
        TabStop = false;
        AccessibleRole = AccessibleRole.Pane;
        AccessibleName = "Sensor display";
    }

    public void SetBacking(Action<Graphics> paint)
    {
        backing = paint;
        Invalidate();
        speaker.Invalidate();
    }

    private void PaintSpeakerBacking(Graphics graphics)
    {
        if (backing is null)
        {
            graphics.Clear(BackColor);
            return;
        }
        var state = graphics.Save();
        graphics.TranslateTransform(-speaker.Left, -speaker.Top);
        backing(graphics);
        graphics.Restore(state);
    }

    public void SetScale(float scale)
    {
        if (this.scale == scale)
            return;
        this.scale = scale;
        var oldFont = nameFont;
        nameFont = type.Face(15 * scale);
        nameInput.Font = nameFont;
        oldFont.Dispose();
        PlaceControls();
        Regenerate();
        CapacityChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ShowPage(ScreenPage next)
    {
        if (page.Title == next.Title && page.Footer == next.Footer && page.Notice == next.Notice &&
            page.AccessibleTitle == next.AccessibleTitle && page.Selectable == next.Selectable &&
            page.Mode == next.Mode && page.MixName == next.MixName && page.Order == next.Order &&
            page.Lines.SequenceEqual(next.Lines))
            return;
        bool openedName = page.MixName is null && next.MixName is not null;
        if (dragStart is { } origin && origin.GroupId != next.Order?.GroupId)
            CancelDrag();
        page = next;
        SyncNameInput(openedName);
        AccessibleDescription = string.Join(". ", new[] { page.AccessibleTitle ?? page.Title, page.Mode?.ToString(), page.Notice, page.Footer }
            .Concat(page.Lines.Select(line => $"{(line.Picked ? "Moving " : "")}{line.Description ?? line.Label} {line.Value}")));
        Regenerate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PlaceControls();
        Regenerate();
        CapacityChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (dragStart is { } origin && (dragging || !origin.Threshold.Contains(e.Location)))
        {
            bool started = !dragging;
            int previous = dragging ? EntryAt(dragPoint) : -1;
            dragging = true;
            dragPoint = e.Location;
            UpdateDragPaging();
            if (started || previous != EntryAt(dragPoint))
                Invalidate();
        }
        UpdatePointer(e.Location);
        base.OnMouseMove(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int entry = EntryAt(e.Location);
        if (e.Button != MouseButtons.Left || page.Order is not { } order || entry < 0)
            return;

        var size = SystemInformation.DragSize;
        var threshold = new Rectangle(e.X - size.Width / 2, e.Y - size.Height / 2, size.Width, size.Height);
        dragStart = (order.GroupId, order.Start + entry, threshold);
        Capture = true;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        Cursor = Cursors.Default;
        base.OnMouseLeave(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (dragging && dragStart is { } origin)
            {
                int target = EntryAt(e.Location);
                var order = page.Order;
                CancelDrag();
                if (order is not null && target >= 0)
                    SensorDropped?.Invoke(origin.GroupId, origin.Index, order.Start + target);
            }
            else if (ClientRectangle.Contains(e.Location))
                ActivateAt(e.Location);
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture)
            CancelDrag();
        base.OnMouseCaptureChanged(e);
    }

    private void CancelDrag()
    {
        if (dragStart is null)
            return;
        dragStart = null;
        dragging = false;
        dragPaging.Stop();
        if (Capture)
            Capture = false;
        UpdatePointer(PointToClient(MousePosition));
        Invalidate();
    }

    private int DragPageDirection()
    {
        if (!dragging || page.Order is not { } order || !ClientRectangle.Contains(dragPoint))
            return 0;
        if (order.Page > 0 && dragPoint.Y < 42 * scale)
            return -1;
        return order.Page + 1 < order.Pages && dragPoint.Y >= Height - 18 * scale ? 1 : 0;
    }

    private void UpdateDragPaging()
    {
        if (DragPageDirection() != 0)
            dragPaging.Start();
        else
            dragPaging.Stop();
    }

    internal void ActivateAt(Point point)
    {
        int entry = EntryAt(point);
        if (entry >= 0 && page.Selectable)
            EntryClicked?.Invoke(entry);
        else if (entry >= 0 && page.Lines[entry].CapacitySensorId is string id)
            CapacityUnitClicked?.Invoke(id);
        else if (pagerTarget.Contains(point))
            PagerClicked?.Invoke(this, EventArgs.Empty);
    }

    private int EntryAt(Point point) => entryTargets.FindIndex(bounds => bounds.Contains(point));

    private void UpdatePointer(Point point)
    {
        int entry = EntryAt(point);
        bool interactive = entry >= 0 && (page.Selectable || page.Order is not null || page.Lines[entry].CapacitySensorId is not null);
        Cursor = dragging ? Cursors.SizeNS :
            interactive || pagerTarget.Contains(point) ? Cursors.Hand : Cursors.Default;
    }

    private void PlaceControls()
    {
        if (nameInput is null || speaker is null)
            return;
        var size = (int)(27 * scale);
        speaker.SetScale(scale);
        speaker.SetBounds(Width - size - (int)(11 * scale), (int)(10 * scale), size, size);
        int inset = (int)(15 * scale);
        nameInput.SetBounds(inset, (int)(74 * scale), Math.Max(1, Width - 2 * inset), nameFont.Height);
    }

    private void SyncNameInput(bool focus)
    {
        if (page.MixName is not string title)
        {
            nameInput.Visible = false;
            return;
        }
        if (nameInput.Text != title)
        {
            syncingName = true;
            nameInput.Text = title;
            syncingName = false;
        }
        nameInput.Visible = true;
        if (focus)
        {
            nameInput.Focus();
            nameInput.SelectAll();
        }
    }

    private void Regenerate()
    {
        emission?.Dispose();
        emission = null;
        entryTargets.Clear();
        pagerTarget = RectangleF.Empty;
        if (Width > 25 && Height > 40 && page is not null)
        {
            int antialias = (long)Width * Height <= 1_000_000 ? 2 : 1;
            emission = new Bitmap(Width * antialias, Height * antialias,
                System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var graphics = Graphics.FromImage(emission);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            graphics.ScaleTransform(antialias, antialias);
            DrawEmission(graphics);
        }
        if (IsHandleCreated)
            UpdatePointer(PointToClient(MousePosition));
        UpdateDragPaging();
        Invalidate();
        speaker.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            dragPaging.Dispose();
            emission?.Dispose();
            nameFont.Dispose();
            type.Dispose();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (backing is null)
            e.Graphics.Clear(BackColor);
        else
            backing(e.Graphics);
        if (emission is not null)
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            e.Graphics.DrawImage(emission, ClientRectangle, 0, 0, emission.Width, emission.Height, GraphicsUnit.Pixel);
        }
        PaintDragCue(e.Graphics);
    }

    private void PaintDragCue(Graphics graphics)
    {
        if (!dragging || dragStart is not { } origin || page.Order is not { } order)
            return;
        int from = origin.Index - order.Start;
        if ((uint)from < entryTargets.Count)
        {
            using var shade = new SolidBrush(Color.FromArgb(100, 10, 20, 8));
            graphics.FillRectangle(shade, entryTargets[from]);
        }
        int to = EntryAt(dragPoint);
        if (to < 0 || to == from)
            return;
        var target = entryTargets[to];
        float y = order.Start + to > origin.Index ? target.Bottom : target.Top;
        using var marker = new Pen(Color.FromArgb(226, 236, 156), Math.Max(2, scale * 1.5f));
        graphics.DrawLine(marker, target.Left, y, target.Right, y);
    }

    private void DrawEmission(Graphics graphics)
    {
        var tint = Color.FromArgb(172, 218, 107);
        var valueColor = Color.FromArgb(190, 246, 107);
        float s = scale;
        float inset = 13 * s;
        float titleWidth = Width - 2 * inset - 27 * s;
        if (titleWidth < 20)
            return;
        float modeWidth = page.Mode is not null ? 53 * s : 0;
        DrawTitle(graphics, DigitalText(page.Title.ToUpperInvariant()), inset, titleWidth, modeWidth, tint);
        if (page.Mode is ValueMode mode)
            WriteText(graphics, mode.Caption(), new(inset + titleWidth - modeWidth, 10 * s, modeWidth - 4 * s, 24 * s),
                12 * s, valueColor, true, StringAlignment.Far);

        using var linePen = new Pen(Color.FromArgb(125, 141, 198, 77), Math.Max(1, .9f * s));
        graphics.DrawLine(linePen, inset, 40 * s, Width - inset, 40 * s);
        int columns = ColumnCount;
        int perColumn = LinesPerColumn;
        float gutter = 16 * s;
        float columnWidth = (Width - 2 * inset - (columns - 1) * gutter) / columns;
        float first = 44 * s;
        if (page.MixName is not null)
        {
            WriteText(graphics, "GROUP NAME", new(inset, 46 * s, Width - 2 * inset, 19 * s), 11 * s, tint, false);
            using var recess = new SolidBrush(nameInput.BackColor);
            graphics.FillRectangle(recess, inset, 71 * s, Width - 2 * inset, (nameFont.Height / s + 5) * s);
            using var datum = new Pen(Color.FromArgb(137, 161, 204, 97), s);
            float baseline = 77 * s + nameFont.Height;
            graphics.DrawLine(datum, inset, baseline, Width - inset, baseline);
            first = 106 * s;
        }
        float rowHeight = Math.Min(44 * s, (Height - first - 17 * s) / perColumn);

        for (var i = 0; i < page.Lines.Count && i < perColumn * columns; i++)
        {
            var row = page.Lines[i];
            float x = inset + i / perColumn * (columnWidth + gutter);
            float y = first + i % perColumn * rowHeight;
            var bounds = new RectangleF(x, y, columnWidth, rowHeight);
            entryTargets.Add(RectangleF.Inflate(bounds, 4 * s, -1 * s));
            // Transform the whole row to keep glyphs crisp.
            var state = graphics.Save();
            var edge = Math.Abs((2 * (y + rowHeight / 2) / Height) - 1);
            float bow = 1 - .017f * edge * edge;
            graphics.TranslateTransform(Width / 2f, 0);
            graphics.ScaleTransform(bow, 1);
            graphics.TranslateTransform(-Width / 2f, 0);
            DrawRow(graphics, row, bounds, tint, valueColor);
            graphics.Restore(state);
            if (i % perColumn + 1 < perColumn && i + 1 < page.Lines.Count)
            {
                using var divider = new Pen(Color.FromArgb(46, 120, 163, 65), s);
                graphics.DrawLine(divider, x, bounds.Bottom - 1, bounds.Right, bounds.Bottom - 1);
            }
        }

        if (!page.Selectable && page.Footer.Length > 0)
            pagerTarget = new(Width - inset - 65 * s, Height - 24 * s, 68 * s, 21 * s);

        Color notice = Color.FromArgb(224, 183, 105);
        WriteText(graphics, DigitalText(page.Notice.ToUpperInvariant()),
            new(inset, Height - 19 * s, Width - 2 * inset - 52 * s, 15 * s), 9 * s, notice, false);
        WriteText(graphics, DigitalText(page.Footer),
            new(inset, Height - 19 * s, Width - 2 * inset, 15 * s), 11 * s, tint, false, StringAlignment.Far);
    }

    private void DrawTitle(Graphics graphics, string title, float inset, float titleWidth, float modeWidth, Color color)
    {
        var s = scale;
        float firstWidth = titleWidth - modeWidth;
        float size = 16 * s;
        if (modeWidth == 0 || Measure(graphics, title, size) <= firstWidth)
        {
            WriteText(graphics, title, new(inset, 10 * s, firstWidth, 24 * s), size, color, true);
            return;
        }

        int split = title.Length - 1;
        while (split > 1 && Measure(graphics, title[..split], size) > firstWidth)
            split--;
        int wordBreak = title.LastIndexOf(' ', split - 1);
        if (wordBreak >= split / 2 && Measure(graphics, title[(wordBreak + 1)..], size) <= titleWidth)
            split = wordBreak;
        WriteText(graphics, title[..split].TrimEnd(), new(inset, 4 * s, firstWidth, 17 * s), size, color, true);
        WriteText(graphics, title[split..].TrimStart(), new(inset, 21 * s, titleWidth, 18 * s), size, color, true);
    }

    private void DrawRow(Graphics graphics, ScreenLine row, RectangleF bounds, Color tint, Color valueColor)
    {
        var s = scale;
        if (row.Selected)
        {
            var panel = RectangleF.Inflate(bounds, 4 * s, -2 * s);
            using var highlighted = new SolidBrush(row.Picked ? Color.FromArgb(145, 111, 99, 25) : Color.FromArgb(105, 65, 107, 30));
            using var cursor = new SolidBrush(row.Picked ? Color.FromArgb(226, 236, 156) : valueColor);
            graphics.FillRectangle(highlighted, panel);
            graphics.FillRectangle(cursor, panel.X, panel.Y, 2 * s, panel.Height);
        }

        string label = DigitalText(row.Label.ToUpperInvariant());
        string value = row.Checked is bool included ? (included ? "ON" : "OFF") : DigitalText(row.Value);
        const float labelPixels = 14;
        float labelSize = labelPixels * s;
        bool composite = row.Value.Contains(" / ", StringComparison.Ordinal);
        float valueSize = row.Lamps == Signal.None ? 12 * s : (composite ? 14 * s : 18 * s);
        float valueWidth = Measure(graphics, value, valueSize);
        if (row.CapacitySensorId is not null && valueWidth > bounds.Width - 2 * s)
        {
            valueSize *= (bounds.Width - 2 * s) / valueWidth;
            valueWidth = Measure(graphics, value, valueSize);
        }
        bool stacked = value.Length > 0 &&
            (composite || Measure(graphics, label, labelSize) + valueWidth + 8 * s > bounds.Width);

        if (stacked)
        {
            float labelHeight = bounds.Height * .43f;
            WriteText(graphics, label, new(bounds.X, bounds.Y, bounds.Width, labelHeight),
                labelSize, tint, row.Selected);
            WriteText(graphics, value, new(bounds.X, bounds.Y + labelHeight, bounds.Width, bounds.Height - labelHeight),
                valueSize, valueColor, true, StringAlignment.Far);
            return;
        }

        float labelWidth = value.Length > 0 ? bounds.Width - valueWidth - 6 * s : bounds.Width;
        WriteText(graphics, label, new(bounds.X, bounds.Y, labelWidth, bounds.Height), labelSize, tint, row.Selected);
        if (value.Length > 0)
            WriteText(graphics, value, new(bounds.Right - valueWidth - 2 * s, bounds.Y, valueWidth + 2 * s, bounds.Height),
                valueSize, valueColor, true, StringAlignment.Far);
    }

    private float Measure(Graphics graphics, string text, float size)
    {
        if (text.Length == 0)
            return 0;
        using var font = type.Face(size);
        return graphics.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width;
    }

    private void WriteText(Graphics graphics, string text, RectangleF rect, float size, Color tint,
        bool bright, StringAlignment alignment = StringAlignment.Near)
    {
        if (text.Length == 0 || rect.Width < 2 || rect.Height < 2)
            return;

        using var font = type.Face(size);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = alignment, LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.Character, FormatFlags = StringFormatFlags.NoWrap
        };
        using var glow = new SolidBrush(Color.FromArgb(bright ? 40 : 22, tint));
        using var brush = new SolidBrush(tint);
        var halo = rect;
        halo.Offset(.5f, .65f);
        graphics.DrawString(text, font, glow, halo, format);
        graphics.DrawString(text, font, brush, rect, format);
    }

    private static string DigitalText(string text)
    {
        // Substitute symbols outside the DSEG14 character set.
        var result = new StringBuilder(text.Length);
        foreach (char character in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
                continue;
            switch (character)
            {
                case '—':
                case '–':
                case '−':
                    result.Append('-');
                    break;
                case '·':
                case ';':
                    result.Append(':');
                    break;
                case '…':
                case '#':
                case '®':
                case '™':
                    break;
                case '[':
                case '{':
                    result.Append('(');
                    break;
                case ']':
                case '}':
                    result.Append(')');
                    break;
                default:
                    result.Append(character is >= ' ' and <= '~' or '°' ? character : char.IsWhiteSpace(character) ? ' ' : '?');
                    break;
            }
        }
        return result.ToString();
    }
}
