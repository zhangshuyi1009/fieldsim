using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace FieldSim
{
    internal static class Palette
    {
        internal static readonly Color Paper = Color.FromArgb(245,248,248), Ink = Color.FromArgb(29,48,56),
            Muted = Color.FromArgb(90,111,120), Line = Color.FromArgb(220,229,231), Teal = Color.FromArgb(8,127,117),
            Navy = Color.FromArgb(22,44,52), Mint = Color.FromArgb(226,245,239);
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
            TextRenderer.DrawText(g, s, f, r, c, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | (center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));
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
            Font = Palette.Font(9.5f,true); SetStyle(ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(Parent.BackColor);
            Palette.Round(g,new Rectangle(0,0,Width-1,Height-1),6,hover ? ControlPaint.Dark(face,.055f) : face,edge);
            int w=TextRenderer.MeasureText(Text,Font).Width, start=(Width-w-(glyph==null?0:22))/2;
            if(glyph!=null) Palette.Icon(g,glyph,start,(Height-16)/2,16,ink);
            Palette.Text(g,Text,Font,new Rectangle(start+(glyph==null?0:22),0,w+1,Height),ink);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-8,Height-8),ink,face);
        }
    }
    internal sealed class RailButton : Button
    {
        internal bool Active;
        readonly string icon;
        internal RailButton(string caption,string icon)
        {
            Text=caption; this.icon=icon; Cursor=Cursors.Hand; Font=Palette.Font(10,true);
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0; SetStyle(ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(Palette.Navy);
            var color=Active?Color.White:Color.FromArgb(181,202,206);
            if(Active || ClientRectangle.Contains(PointToClient(Cursor.Position)))
                Palette.Round(g,new Rectangle(0,0,Width-1,Height-1),7,Active?Color.FromArgb(39,83,86):Color.FromArgb(30,59,67),Color.Transparent);
            Palette.Icon(g,icon,15,(Height-20)/2,20,Active?Color.FromArgb(109,228,197):color);
            Palette.Text(g,Text,Font,new Rectangle(47,0,Width-51,Height),color);
            if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-8,Height-8),color,Palette.Navy);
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
        readonly Font small=Palette.Font(10), big=new Font("Segoe UI",27,FontStyle.Bold);
        string value="0";
        internal Metric(string caption,string icon,Color accent,Color tint)
        { this.caption=caption; this.icon=icon; this.accent=accent; this.tint=tint; DoubleBuffered=true; }
        internal void Set(int n) { string s=n.ToString(); if(s!=value) { value=s; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics; g.Clear(Palette.Paper);
            Palette.Round(g,new Rectangle(0,0,Width-1,Height-1),8,Color.White,Palette.Line);
            Palette.Text(g,caption,small,new Rectangle(15,11,Width-75,23),Palette.Muted);
            Palette.Text(g,value,big,new Rectangle(13,32,Width-72,51),Palette.Ink);
            Palette.Round(g,new Rectangle(Width-56,20,36,36),10,tint,Color.Transparent);
            Palette.Icon(g,icon,Width-48,28,20,accent);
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
            ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle { BackColor=Palette.Paper, ForeColor=Palette.Muted, Font=Palette.Font(9),
                SelectionBackColor=Palette.Paper, SelectionForeColor=Palette.Muted, Padding=new Padding(8,0,0,0) };
            DefaultCellStyle=new DataGridViewCellStyle { BackColor=Color.White, ForeColor=Palette.Ink, Font=Palette.Font(9.5f), SelectionBackColor=Color.FromArgb(236,247,245),
                SelectionForeColor=Palette.Ink, Padding=new Padding(8,0,0,0) };
            ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            ColumnHeadersHeight=33; RowTemplate.Height=43; AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        }
        internal void Col(string key,string caption,int weight)
        {
            Columns.Add(new DataGridViewTextBoxColumn { Name=key, HeaderText=caption,FillWeight=weight,MinimumWidth=40,
                SortMode=DataGridViewColumnSortMode.NotSortable });
        }
    }
}
