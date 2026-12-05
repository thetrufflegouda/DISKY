using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace Disky;

internal enum KeyFace { Key, Lamp, Speaker, ValueMode }

internal sealed class InstrumentKey : Button
{
    private readonly KeyFace face;
    private readonly FaceplateArt? art;
    private readonly Rectangle imageArea;
    private readonly int modeSlot;
    private readonly System.Windows.Forms.Timer motion = new() { Interval = 12 };
    private readonly Stopwatch feedback = Stopwatch.StartNew();
    private double stamp;
    private float depth;
    private float light;
    private bool held;
    private bool contactPending;
    private bool hover;
    private bool illuminated;
    private bool muted;
    private float dpi = 1f;
    public event EventHandler? Detent;
    public Action<Graphics>? PaintGlass;

    public InstrumentKey(string text, KeyFace face, FaceplateArt? art = null, Rectangle region = default, int modeSlot = -1)
    {
        this.face = face;
        this.art = art;
        imageArea = region;
        this.modeSlot = modeSlot;
        Text = text;
        AccessibleName = text;
        FlatStyle = FlatStyle.Flat;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(18, 24, 13);
        Cursor = Cursors.Hand;
        motion.Tick += (_, _) => Animate();
    }

    internal void SetScale(float value) => dpi = value;

    internal void SetIlluminated(bool value)
    {
        if (illuminated == value)
            return;
        illuminated = value;
        Schedule();
    }

    internal void SetMuted(bool value)
    {
        muted = value;
        AccessibleName = value ? "Unmute button sounds" : "Mute button sounds";
        AccessibleDescription = value ? "Button sounds are muted" : "Button sounds are on";
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hover = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hover = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
            Seat();
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            if (!ClientRectangle.Contains(e.Location))
                contactPending = false;
            Release();
        }
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture && held)
        {
            contactPending = false;
            Release();
        }
        base.OnMouseCaptureChanged(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && !held)
            Seat();
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && held)
            Release();
        base.OnKeyUp(e);
    }

    protected override void OnLostFocus(EventArgs e)
    {
        if (held && !Capture)
            Release();
        base.OnLostFocus(e);
    }

    protected override void OnClick(EventArgs e)
    {
        // Pulse the cap for shortcuts and assistive activation.
        if (!contactPending)
        {
            Seat();
            Release();
        }
        contactPending = false;
        base.OnClick(e);
    }

    private void Seat()
    {
        if (held)
            return;
        held = true;
        contactPending = true;
        depth = 1;
        stamp = feedback.Elapsed.TotalMilliseconds;
        Detent?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    private void Release()
    {
        if (!held)
            return;
        held = false;
        stamp = feedback.Elapsed.TotalMilliseconds;
        Schedule();
    }

    private void Schedule()
    {
        if (SystemInformation.IsMenuAnimationEnabled)
            motion.Start();
        else
        {
            light = illuminated ? 1 : 0;
            depth = held ? 1 : 0;
        }
        Invalidate();
    }

    private void Animate()
    {
        if (!held)
        {
            var time = (float)Math.Clamp((feedback.Elapsed.TotalMilliseconds - stamp) / 82, 0, 1);
            depth = (1 - time) * (1 - time);
        }
        float destination = illuminated ? 1 : 0;
        light += (destination - light) * .43f;
        if (Math.Abs(light - destination) < .027f)
            light = destination;
        Invalidate();
        if ((held || depth == 0) && light == destination)
            motion.Stop();
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        // Paint the cap and its recess together.
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (face == KeyFace.Speaker)
            PaintSpeaker(g);
        else if (face == KeyFace.ValueMode && art is not null)
            art.PaintMode(g, ClientRectangle, modeSlot, light, depth);
        else if (art is not null)
        {
            art.Paint(g, ClientRectangle, imageArea, face == KeyFace.Lamp ? light : depth);
            if (face == KeyFace.Lamp && depth > .01f)
            {
                using var contact = new Pen(Color.FromArgb((int)(95 * depth), 12, 9, 3), Math.Max(1, dpi));
                g.DrawLine(contact, 4, 3, Width - 4, 3);
            }
        }

        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(Color.FromArgb(198, 244, 214, 148)) { DashStyle = DashStyle.Dot };
            var rect = Rectangle.Inflate(ClientRectangle, -3, -3);
            if (rect.Width > 0 && rect.Height > 0)
                g.DrawRectangle(pen, rect);
        }
    }

    private void PaintSpeaker(Graphics graphics)
    {
        if (PaintGlass is null)
            graphics.Clear(BackColor);
        else
            PaintGlass(graphics);
        var color = hover || (Focused && ShowFocusCues) ? Color.FromArgb(228, 255, 171) : Color.FromArgb(178, 224, 99);
        float u = dpi;
        float x = Width / 2f - 8f * u, y = Height / 2f - 7f * u + depth * u;
        using var pen = new Pen(color, Math.Max(1, 1.25f * u)) { LineJoin = LineJoin.Bevel };
        graphics.DrawPolygon(pen, new PointF[]
        {
            new(x, y + 5 * u), new(x + 3 * u, y + 5 * u), new(x + 7 * u, y + 2 * u),
            new(x + 7 * u, y + 12 * u), new(x + 3 * u, y + 9 * u), new(x, y + 9 * u)
        });
        if (muted)
        {
            graphics.DrawLine(pen, x + 10 * u, y + 4 * u, x + 15 * u, y + 10 * u);
            graphics.DrawLine(pen, x + 15 * u, y + 4 * u, x + 10 * u, y + 10 * u);
        }
        else
        {
            graphics.DrawLines(pen, new PointF[] { new(x + 10 * u, y + 4 * u), new(x + 12 * u, y + 6 * u),
                new(x + 12 * u, y + 8 * u), new(x + 10 * u, y + 10 * u) });
            graphics.DrawLines(pen, new PointF[] { new(x + 13 * u, y + 2 * u), new(x + 16 * u, y + 5 * u),
                new(x + 16 * u, y + 9 * u), new(x + 13 * u, y + 12 * u) });
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            motion.Dispose();
        base.Dispose(disposing);
    }
}
