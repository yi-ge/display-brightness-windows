namespace DisplayBrightness;

internal abstract class Overlay : Form
{
    protected Overlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Color.Black;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            // TOOLWINDOW | NOACTIVATE | TRANSPARENT | LAYERED
            parameters.ExStyle |= 0x00000080 | 0x08000000 | 0x00000020 | 0x00080000;
            return parameters;
        }
    }

    protected bool Present(Rectangle rectangle, byte opacity)
    {
        Bounds = rectangle;
        if (!Native.SetLayeredWindowAttributes(Handle, 0, opacity, 2))
        {
            Hide();
            return false;
        }

        if (!Visible)
            Show();
        // HWND_TOPMOST | SWP_NOACTIVATE
        if (Native.SetWindowPos(Handle, -1, rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height, 0x0010))
            return true;
        Hide();
        return false;
    }
}

internal sealed class Shade : Overlay
{
    public bool Show(DisplayLevel display) => Present(display.Target.Bounds,
        BrightnessMath.ShadeOpacity(display.VisiblePercent));
}

internal sealed class Feedback : Overlay
{
    private const int CardWidth = 264;
    private const int CardHeight = 91;
    private readonly System.Windows.Forms.Timer hide = new() { Interval = 1450 };
    private readonly Font valueFont = new("Segoe UI Semibold", 23, FontStyle.Regular, GraphicsUnit.Pixel);
    private readonly Font labelFont = new("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel);
    private DisplayLevel? level;
    private string? message;
    private float scale = 1;

    public Feedback()
    {
        BackColor = Color.FromArgb(25, 27, 31);
        Text = "Display Brightness level";
        hide.Tick += (_, _) => Dismiss();
    }

    public void Show(DisplayLevel display, string? warning = null)
    {
        level = display;
        message = warning;
        AccessibleName = warning ?? $"Brightness {display.VisiblePercent} percent, {display.Mode}";

        var work = display.Target.WorkArea;
        // Move the handle to the target DPI before measuring the card.
        int centerX = work.X + work.Width / 2;
        int centerY = work.Y + work.Height / 2;
        Native.SetWindowPos(Handle, 0, centerX, centerY, 1, 1, 0x0014);
        scale = DeviceDpi / 96f;
        int width = (int)(CardWidth * scale);
        int height = (int)(CardHeight * scale);
        var bounds = new Rectangle(centerX - width / 2, work.Bottom - height - (int)(64 * scale), width, height);
        Present(bounds, 255);
        Invalidate();
        hide.Stop();
        hide.Start();
    }

    public void Dismiss()
    {
        hide.Stop();
        Hide();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (level is null)
            return;

        e.Graphics.ScaleTransform(scale, scale);
        var bounds = new Rectangle(0, 0, CardWidth - 1, CardHeight - 1);
        using var border = new Pen(Color.FromArgb(75, 78, 86));
        using var white = new SolidBrush(Color.FromArgb(248, 249, 252));
        using var secondary = new SolidBrush(Color.FromArgb(196, 200, 211));
        using var track = new SolidBrush(Color.FromArgb(66, 71, 81));
        using var fill = new SolidBrush(Color.FromArgb(255, 203, 110));
        e.Graphics.DrawRectangle(border, bounds);

        using var labelFormat = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
        e.Graphics.DrawString(message ?? level.Mode, labelFont, secondary,
            new RectangleF(17, 11, CardWidth - 34, 19), labelFormat);
        e.Graphics.DrawString($"{level.VisiblePercent}%", valueFont, white, 16, 30);
        e.Graphics.FillRectangle(track, 17, 68, CardWidth - 34, 5);
        e.Graphics.FillRectangle(fill, 17, 68, (CardWidth - 34) * level.VisiblePercent / 100f, 5);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            hide.Dispose();
            valueFont.Dispose();
            labelFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
