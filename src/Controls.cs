using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace FieldSim
{
    internal static class Palette
    {
        internal static readonly Color Paper = Color.FromArgb(245,248,248), Ink = Color.FromArgb(29,48,56),
            Muted = Color.FromArgb(73,94,104), Line = Color.FromArgb(207,220,223), Teal = Color.FromArgb(7,112,103),
            Navy = Color.FromArgb(22,44,52), Mint = Color.FromArgb(226,245,239);
        internal static readonly float DpiScale = ReadDpiScale();
        private static float ReadDpiScale()
        {
            using (var graphics = Graphics.FromHwnd(IntPtr.Zero)) return graphics.DpiX / 96f;
        }
        internal static int Px(int logical)
        {
            return (int)Math.Round(logical * DpiScale, MidpointRounding.AwayFromZero);
        }
        internal static Font Font(float size, bool bold = false) { return new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular); }
        internal static void Round(Graphics g, Rectangle r, int radius, Color fill, Color edge)
        {
            if (r.Width < 2 || r.Height < 2) return;
            int d = Math.Min(radius * 2, Math.Min(r.Height, r.Width));
            using (var path = new GraphicsPath())
            {
                path.AddArc(r.X, r.Y, d, d, 180, 90); path.AddArc(r.Right-d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right-d, r.Bottom-d, d, d, 0, 90); path.AddArc(r.X, r.Bottom-d, d, d, 90, 90);
                path.CloseFigure(); g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (edge.A != 0) using (var p = new Pen(edge)) g.DrawPath(p, path);
            }
        }
        internal static void Text(Graphics g, string s, Font f, Rectangle r, Color c, bool center = false)
        {
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            TextRenderer.DrawText(g, s, f, r, c, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping |
                (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
        }
        internal static Label Label(string s, float size, Color color, bool bold = false)
        {
            return new Label { Text = s, Font = Font(size, bold), ForeColor = color, AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.Transparent };
        }
        internal static void Icon(Graphics g, string kind, int x, int y, int size, Color color)
        {
            var state = g.Save(); g.TranslateTransform(x,y); g.ScaleTransform(size/24f,size/24f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(color,1.65f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                if (kind == "devices")
                {
                    g.DrawRectangle(p,3,3,18,7); g.DrawRectangle(p,3,14,18,7);
                    g.DrawLine(p,6,6.5f,10,6.5f); g.DrawLine(p,6,17.5f,10,17.5f);
                    g.DrawEllipse(p,17,6,1,1); g.DrawEllipse(p,17,17,1,1);
                }
                else if (kind == "monitor") { g.DrawLines(p,new[]{new Point(2,13),new Point(7,13),new Point(10,5),new Point(14,20),new Point(17,11),new Point(22,11)}); }
                else if (kind == "logs") { g.DrawRectangle(p,4,2,16,20); for(int i=7;i<=17;i+=5) g.DrawLine(p,8,i,16,i); }
                else if (kind == "link") { g.DrawRectangle(p,8,2,8,6); g.DrawLine(p,12,8,12,12); g.DrawLine(p,5,12,19,12); g.DrawLine(p,5,12,5,16); g.DrawLine(p,19,12,19,16); g.DrawRectangle(p,2,16,6,5); g.DrawRectangle(p,16,16,6,5); }
                else if (kind == "plus") { g.DrawLine(p,12,4,12,20); g.DrawLine(p,4,12,20,12); }
                else if (kind == "arrow") { g.DrawLine(p,4,12,19,12); g.DrawLines(p,new[]{new Point(14,7),new Point(19,12),new Point(14,17)}); }
                else if (kind == "logo")
                {
                    g.DrawLines(p,new[]{new Point(3,17),new Point(3,8),new Point(12,3),new Point(21,8),new Point(21,17),new Point(12,22),new Point(3,17)});
                    g.DrawLines(p,new[]{ new Point(3,8),new Point(12,13),new Point(21,8)}); g.DrawLine(p,12,13,12,22);
                    g.DrawLine(p,8,5.5f,17,10.5f);
                }
            }
            g.Restore(state);
        }
    }
    internal sealed class FlatAction : Button
    {
        readonly Color face, ink, edge;
        readonly string glyph;
        bool hover;
        internal FlatAction(string caption, Color fill, Color text, Color border, string icon)
        {
            Text = caption; face = fill; ink = text; edge = border; glyph = icon;
            Cursor = Cursors.Hand; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
            Font = Palette.Font(10,true); SetStyle(ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(Parent == null ? BackColor : Parent.BackColor);
            Color background = !Enabled ? Palette.Paper : hover ? ControlPaint.Dark(face,.055f) : face;
            Color foreground = Enabled ? ink : Palette.Muted;
            Palette.Round(g, new Rectangle(0,0,Width-1,Height-1),Palette.Px(6),background,edge);
            int iconSize = glyph == null ? 0 : Palette.Px(16);
            int iconSpace = glyph == null ? 0 : Palette.Px(22);
            int textWidth = TextRenderer.MeasureText(g, Text, Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            textWidth = Math.Max(0, Math.Min(textWidth + 1, Width - iconSpace - 2 * Palette.Px(4)));
            int start = (Width - textWidth - iconSpace) / 2;
            if(glyph!=null) Palette.Icon(g,glyph,start,(Height-iconSize)/2,iconSize,foreground);
            Palette.Text(g,Text,Font,new Rectangle(start+iconSpace,0,textWidth,Height),foreground,true);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-Palette.Px(4),-Palette.Px(4)),ink,face);
        }
    }
    internal sealed class RailButton : Button
    {
        internal bool Active;
        readonly string icon;
        internal RailButton(string caption,string icon)
        {
            Text=caption; this.icon=icon; Cursor=Cursors.Hand; Font=Palette.Font(10.5f,true);
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0; SetStyle(ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(Palette.Navy);
            var color=Active?Color.White:Color.FromArgb(202,218,221);
            if(Active || ClientRectangle.Contains(PointToClient(Cursor.Position)))
                Palette.Round(g,new Rectangle(0,0,Width-1,Height-1),Palette.Px(7),Active?Color.FromArgb(39,83,86):Color.FromArgb(30,59,67),Color.Transparent);
            int iconSize=Palette.Px(20);
            Palette.Icon(g,icon,Palette.Px(15),(Height-iconSize)/2,iconSize,Active?Color.FromArgb(109,228,197):color);
            Palette.Text(g,Text,Font,new Rectangle(Palette.Px(48),0,Width-Palette.Px(52),Height),color);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-Palette.Px(4),-Palette.Px(4)),color,Palette.Navy);
        }
    }
    internal sealed class Card : Panel
    {
        internal Card() { BackColor=Color.White; DoubleBuffered=true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using(var p=new Pen(Palette.Line)) e.Graphics.DrawRectangle(p,0,0,Width-1,Height-1);
        }
    }
    internal sealed class Metric : Control
    {
        readonly string caption,icon; readonly Color accent,tint;
        readonly Font small=Palette.Font(10.5f), big=new Font("Segoe UI",27,FontStyle.Bold);
        string value="0";
        internal Metric(string caption,string icon,Color accent,Color tint)
        { this.caption=caption; this.icon=icon; this.accent=accent; this.tint=tint; DoubleBuffered=true; }
        internal void Set(int n) { string s=n.ToString(); if(s!=value) { value=s; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(Palette.Paper);
            Palette.Round(g,new Rectangle(0,0,Width-1,Height-1),Palette.Px(8),Color.White,Palette.Line);
            Palette.Text(g,caption,small,new Rectangle(Palette.Px(17),Palette.Px(10),Width-Palette.Px(69),Palette.Px(25)),Palette.Muted);
            Palette.Text(g,value,big,new Rectangle(Palette.Px(16),Palette.Px(32),Width-Palette.Px(72),Palette.Px(51)),Palette.Ink);
            Palette.Round(g,new Rectangle(Width-Palette.Px(54),Palette.Px(20),Palette.Px(36),Palette.Px(36)),Palette.Px(10),tint,Color.Transparent);
            Palette.Icon(g,icon,Width-Palette.Px(46),Palette.Px(28),Palette.Px(20),accent);
        }
        protected override void Dispose(bool disposing) { if(disposing){small.Dispose();big.Dispose();} base.Dispose(disposing); }
    }
    internal sealed class SimGrid : DataGridView
    {
        internal SimGrid()
        {
            DoubleBuffered=true; BackgroundColor=Color.White; BorderStyle=BorderStyle.None; RowHeadersVisible=false;
            AllowUserToAddRows=false; AllowUserToDeleteRows=false; AllowUserToResizeRows=false;
            ReadOnly=true; MultiSelect=false; SelectionMode=DataGridViewSelectionMode.FullRowSelect;
            CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal; GridColor=Palette.Line;
            EnableHeadersVisualStyles=false; ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
            ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle { BackColor=Palette.Paper, ForeColor=Palette.Muted, Font=Palette.Font(9.5f,true),
                SelectionBackColor=Palette.Paper, SelectionForeColor=Palette.Muted, Padding=new Padding(Palette.Px(8),0,0,0) };
            DefaultCellStyle=new DataGridViewCellStyle { BackColor=Color.White, ForeColor=Palette.Ink, Font=Palette.Font(11), SelectionBackColor=Color.FromArgb(226,243,239),
                SelectionForeColor=Palette.Ink, Padding=new Padding(Palette.Px(8),0,0,0) };
            ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            ColumnHeadersHeight=Palette.Px(35); RowTemplate.Height=Palette.Px(43); AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        }
        internal void Col(string key,string caption,int weight)
        {
            Columns.Add(new DataGridViewTextBoxColumn { Name=key, HeaderText=caption,FillWeight=weight,MinimumWidth=Palette.Px(40),
                SortMode=DataGridViewColumnSortMode.NotSortable });
        }
    }
}
