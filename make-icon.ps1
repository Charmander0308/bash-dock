param([string]$Out = "$PSScriptRoot\BashDock.ico", [string]$Preview)
Add-Type -ReferencedAssemblies System.Drawing @'
using System; using System.IO; using System.Drawing; using System.Drawing.Drawing2D; using System.Drawing.Imaging;
public static class Ico {
  static GraphicsPath Round(RectangleF r, float rad) {
    var p = new GraphicsPath(); float d = rad * 2;
    p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
    p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
    p.CloseFigure(); return p; }
  public static Bitmap Draw(int size) {
    var b = new Bitmap(size, size, PixelFormat.Format32bppArgb); float s = size / 256f;
    using (var g = Graphics.FromImage(b)) {
      g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
      var bg = new RectangleF(8 * s, 8 * s, 240 * s, 240 * s);
      using (var path = Round(bg, 52 * s))
      using (var br = new SolidBrush(Color.FromArgb(0xFF, 0xD2, 0x3F)))
        g.FillPath(br, path);
      var dark = Color.FromArgb(48, 48, 54);
      // 2x2 pane outlines, the top-left pane filled with a yellow prompt
      for (int row = 0; row < 2; row++) for (int col = 0; col < 2; col++) {
        float x = (46 + col * 86) * s, y = (46 + row * 86) * s;
        if (row == 0 && col == 0) {
          using (var path = Round(new RectangleF(x, y, 78 * s, 78 * s), 14 * s)) using (var br = new SolidBrush(dark)) g.FillPath(br, path);
          using (var pen = new Pen(Color.FromArgb(0xFF, 0xD2, 0x3F), 9 * s)) {
            pen.StartCap = pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
            float px = x + 20 * s, py = y + 36 * s, u = 12 * s;
            g.DrawLines(pen, new[] { new PointF(px, py - u), new PointF(px + u, py), new PointF(px, py + u) });
            g.DrawLine(pen, px + u * 1.8f, py + u, px + u * 3.2f, py + u);
          }
        }
        else using (var path = Round(new RectangleF(x + 4.5f * s, y + 4.5f * s, 69 * s, 69 * s), 11 * s)) using (var pen = new Pen(dark, 9 * s)) g.DrawPath(pen, path);
      }
    }
    return b; }
  // 256px entry as PNG, smaller ones as 32-bit DIB so every reader (csc, Explorer) accepts them
  public static void Save(string path, int[] sizes, string preview) {
    var data = new byte[sizes.Length][];
    for (int k = 0; k < sizes.Length; k++) {
      int n = sizes[k];
      using (var bmp = Draw(n)) using (var ms = new MemoryStream()) {
        if (n == 256) { bmp.Save(ms, ImageFormat.Png); if (!string.IsNullOrEmpty(preview)) bmp.Save(preview, ImageFormat.Png); }
        else {
          var w = new BinaryWriter(ms); int mask = ((n + 31) / 32) * 4;
          w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(n * n * 4 + mask * n);
          w.Write(0); w.Write(0); w.Write(0); w.Write(0);
          for (int y = n - 1; y >= 0; y--) for (int x = 0; x < n; x++) { var c = bmp.GetPixel(x, y); w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A); }
          w.Write(new byte[mask * n]);
        }
        data[k] = ms.ToArray();
      }
    }
    using (var f = new BinaryWriter(File.Create(path))) {
      f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length);
      int off = 6 + 16 * sizes.Length;
      for (int k = 0; k < sizes.Length; k++) {
        int n = sizes[k]; f.Write((byte)(n == 256 ? 0 : n)); f.Write((byte)(n == 256 ? 0 : n)); f.Write((byte)0); f.Write((byte)0);
        f.Write((short)1); f.Write((short)32); f.Write(data[k].Length); f.Write(off); off += data[k].Length; }
      foreach (var d in data) f.Write(d);
    }
  }
}
'@
[Ico]::Save($Out, [int[]](16, 20, 24, 32, 40, 48, 64, 256), $Preview)
