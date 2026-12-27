// Controls that draw their text with soft edges. Standard Windows controls follow the PC's own text settings,
// which can look sharp and jagged.
using System;
using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;

class SmoothLabel : Label
{
    static StringFormat Format(ContentAlignment align)
    {
        return new StringFormat { LineAlignment = align == ContentAlignment.MiddleLeft ? StringAlignment.Center : StringAlignment.Near };
    }

    // Measured the same way as it is drawn, so wrapped text always fits.
    public override Size GetPreferredSize(Size proposed)
    {
        int width = proposed.Width > 1 && proposed.Width < int.MaxValue ? proposed.Width : MaximumSize.Width > 0 ? MaximumSize.Width : 10000;
        using (var b = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(b))
        using (StringFormat format = Format(TextAlign))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            return Size.Ceiling(g.MeasureString(Text, Font, width, format));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var brush = new SolidBrush(ForeColor))
        using (StringFormat format = Format(TextAlign))
            e.Graphics.DrawString(Text, Font, brush, ClientRectangle, format);
    }
}

class SmoothButton : Button
{
    public SmoothButton() { UseCompatibleTextRendering = true; }
    protected override void OnPaint(PaintEventArgs e) { e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias; base.OnPaint(e); }
}

class SmoothLink : LinkLabel
{
    public SmoothLink() { UseCompatibleTextRendering = true; }
    protected override void OnPaint(PaintEventArgs e) { e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias; base.OnPaint(e); }
}

// Drop-down list. An item can have a colour, shown as a small square before its name.
class SmoothList : ComboBox
{
    public Func<int, Color> ItemColor;

    public SmoothList(int itemHeight)
    {
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = itemHeight;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        bool picked = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
        using (var back = new SolidBrush(picked ? Color.FromArgb(200, 222, 250) : Color.White)) e.Graphics.FillRectangle(back, e.Bounds);
        if (e.Index < 0) return;
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
        Rectangle text = e.Bounds;
        if (ItemColor != null)
        {
            int size = e.Bounds.Height - 8;
            using (var fill = new SolidBrush(ItemColor(e.Index))) e.Graphics.FillRectangle(fill, e.Bounds.X + 4, e.Bounds.Y + 4, size, size);
            text = Rectangle.FromLTRB(e.Bounds.X + size + 6, e.Bounds.Y, e.Bounds.Right, e.Bounds.Bottom);
        }
        using (var format = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center })
            e.Graphics.DrawString((string)Items[e.Index], Font, Brushes.Black, text, format);
    }
}

class SmoothMenuRenderer : ToolStripProfessionalRenderer
{
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
        using (var brush = new SolidBrush(e.Item.Enabled ? Color.Black : Color.Gray))
        using (var format = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center })
            e.Graphics.DrawString(e.Text, e.TextFont, brush, new RectangleF(e.TextRectangle.X, 0, e.TextRectangle.Width + 20, e.Item.Height), format);
    }
}
