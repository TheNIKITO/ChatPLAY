using System.Drawing.Drawing2D;

namespace ChatPLAY;

/// <summary>Ícone desenhado no próprio programa: quadrado vermelho com um balão de chat.</summary>
public static class Icone
{
    public static GraphicsPath Arredondado(RectangleF r, float raio)
    {
        var d = raio * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Bitmap Desenhar(int t)
    {
        var bmp = new Bitmap(t, t);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using (var fundo = Arredondado(new RectangleF(0, 0, t - 1, t - 1), t * 0.22f))
        using (var vermelho = new SolidBrush(Color.FromArgb(0xe5, 0x38, 0x3b)))
            g.FillPath(vermelho, fundo);

        // Balão de chat branco com rabinho.
        var b = new RectangleF(t * 0.18f, t * 0.2f, t * 0.64f, t * 0.46f);
        using var branco = new SolidBrush(Color.White);
        using (var balao = Arredondado(b, t * 0.12f)) g.FillPath(branco, balao);
        g.FillPolygon(branco, new[]
        {
            new PointF(t * 0.30f, b.Bottom - 1),
            new PointF(t * 0.28f, t * 0.82f),
            new PointF(t * 0.48f, b.Bottom - 1),
        });

        // Três pontinhos.
        using var escuro = new SolidBrush(Color.FromArgb(0xe5, 0x38, 0x3b));
        var r = t * 0.065f;
        for (var i = 0; i < 3; i++)
        {
            var cx = b.X + b.Width * (0.27f + i * 0.23f);
            var cy = b.Y + b.Height / 2;
            g.FillEllipse(escuro, cx - r, cy - r, r * 2, r * 2);
        }
        return bmp;
    }

    public static Icon Criar(int t)
    {
        using var bmp = Desenhar(t);
        return Icon.FromHandle(bmp.GetHicon());
    }
}
