using Android.Graphics;
using Android.Graphics.Pdf;
using Android.Text;
using MioRicettario.Core.Models;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace MioRicettario.Platforms.Droid;

/// <summary>
/// Crea il PDF stampabile di una ricetta (A4) con le API native di Android (PdfDocument),
/// senza librerie esterne. Impagina i blocchi di <see cref="RecipeDocument"/> andando a capo e
/// cambiando pagina quando serve.
/// </summary>
public static class RecipePdfRenderer
{
    // A4 in punti tipografici (1/72 di pollice).
    private const int PageWidth = 595;
    private const int PageHeight = 842;
    private const int Margin = 48;
    private const int ContentWidth = PageWidth - 2 * Margin;

    private static readonly Color Primary = Color.ParseColor("#C8452E");
    private static readonly Color PrimaryDark = Color.ParseColor("#9E3220");
    private static readonly Color Saffron = Color.ParseColor("#F2A900");
    private static readonly Color SaffronLight = Color.ParseColor("#FFF1C7");
    private static readonly Color Text = Color.ParseColor("#2A211D");
    private static readonly Color Muted = Color.ParseColor("#7A6B63");

    public static void Render(Recipe recipe, int? servings, Bitmap? photo, string outputPath)
    {
        var blocks = RecipeDocument.Build(recipe, servings);
        using var pdf = new PdfDocument();
        var pageNumber = 0;
        PdfDocument.Page? page = null;
        Canvas? canvas = null;
        float y = 0;

        void NewPage()
        {
            if (page is not null) { DrawPageNumber(canvas!, pageNumber); pdf.FinishPage(page); }
            pageNumber++;
            page = pdf.StartPage(new PdfDocument.PageInfo.Builder(PageWidth, PageHeight, pageNumber).Create());
            canvas = page!.Canvas;
            y = Margin;
        }

        void Ensure(float height)
        {
            if (y + height > PageHeight - Margin - 20) NewPage();
        }

        NewPage();

        foreach (var b in blocks)
        {
            switch (b.Kind)
            {
                case DocBlockKind.Title:
                {
                    var layout = Layout(b.Text, 24, Text, bold: true, ContentWidth);
                    Draw(canvas!, layout, Margin, y);
                    y += layout.Height + 6;
                    // Linea decorativa sotto il titolo.
                    using var line = new Paint { Color = Primary, StrokeWidth = 3 };
                    canvas!.DrawLine(Margin, y, Margin + 80, y, line);
                    y += 14;

                    if (photo is not null)
                    {
                        var h = Math.Min(220f, ContentWidth * photo.Height / (float)photo.Width);
                        var w = h * photo.Width / photo.Height;
                        Ensure(h + 12);
                        canvas!.DrawBitmap(photo, null, new RectF(Margin, y, Margin + w, y + h), new Paint { FilterBitmap = true });
                        y += h + 12;
                    }
                    break;
                }
                case DocBlockKind.Info:
                case DocBlockKind.Classification:
                {
                    var layout = Layout(b.Text, 10.5f, b.Kind == DocBlockKind.Info ? Muted : Primary, bold: b.Kind == DocBlockKind.Classification, ContentWidth);
                    Ensure(layout.Height);
                    Draw(canvas!, layout, Margin, y);
                    y += layout.Height + 4;
                    break;
                }
                case DocBlockKind.Paragraph:
                {
                    var layout = Layout(b.Text, 11, Text, bold: false, ContentWidth);
                    Ensure(layout.Height);
                    Draw(canvas!, layout, Margin, y);
                    y += layout.Height + 6;
                    break;
                }
                case DocBlockKind.SectionTitle:
                {
                    y += 10;
                    var layout = Layout(b.Text.ToUpperInvariant(), 12, Primary, bold: true, ContentWidth);
                    Ensure(layout.Height + 40); // non lascio un titolo da solo in fondo alla pagina
                    Draw(canvas!, layout, Margin, y);
                    y += layout.Height + 2;
                    using var line = new Paint { Color = Color.ParseColor("#EADBD0"), StrokeWidth = 1 };
                    canvas!.DrawLine(Margin, y, PageWidth - Margin, y, line);
                    y += 8;
                    break;
                }
                case DocBlockKind.PartTitle:
                {
                    y += 4;
                    var layout = Layout(b.Text, 11.5f, PrimaryDark, bold: true, ContentWidth - 16);
                    Ensure(layout.Height + 34);
                    using var bg = new Paint { Color = SaffronLight };
                    canvas!.DrawRoundRect(new RectF(Margin, y - 3, PageWidth - Margin, y + layout.Height + 3), 5, 5, bg);
                    using var bar = new Paint { Color = Saffron };
                    canvas.DrawRect(new RectF(Margin, y - 3, Margin + 4, y + layout.Height + 3), bar);
                    Draw(canvas!, layout, Margin + 12, y);
                    y += layout.Height + 9;
                    break;
                }
                case DocBlockKind.Bullet:
                {
                    var indent = 10 + b.Indent * 16;
                    var layout = Layout(b.Text, 11, Text, bold: false, ContentWidth - indent - 12);
                    Ensure(layout.Height);
                    using var dot = new Paint { Color = Saffron, AntiAlias = true };
                    canvas!.DrawCircle(Margin + indent + 2, y + 7, 2.4f, dot);
                    Draw(canvas!, layout, Margin + indent + 12, y);
                    y += layout.Height + 3;
                    break;
                }
                case DocBlockKind.Numbered:
                {
                    var indent = b.Indent * 16;
                    var layout = Layout(b.Text, 11, Text, bold: false, ContentWidth - indent - 26);
                    Ensure(layout.Height);
                    using var circle = new Paint { Color = Saffron, AntiAlias = true };
                    canvas!.DrawCircle(Margin + indent + 9, y + 7, 8.5f, circle);
                    using var num = new Paint { Color = Color.Black, TextSize = 9.5f, AntiAlias = true, TextAlign = Paint.Align.Center };
                    num.SetTypeface(Typeface.Create(Typeface.Default, TypefaceStyle.Bold));
                    canvas.DrawText(b.Number.ToString(), Margin + indent + 9, y + 10.5f, num);
                    Draw(canvas!, layout, Margin + indent + 26, y);
                    y += layout.Height + 7;

                    // Foto del passaggio, sotto il testo.
                    if (RecipePhotos.FromDataUri(b.Photo) is { } bytes &&
                        BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length) is { } stepPhoto)
                    {
                        var maxW = ContentWidth - indent - 26f;
                        var h = Math.Min(170f, maxW * stepPhoto.Height / stepPhoto.Width);
                        var w = h * stepPhoto.Width / stepPhoto.Height;
                        Ensure(h + 8);
                        canvas!.DrawBitmap(stepPhoto, null, new RectF(Margin + indent + 26, y, Margin + indent + 26 + w, y + h), new Paint { FilterBitmap = true });
                        y += h + 10;
                        stepPhoto.Dispose();
                    }
                    break;
                }
                case DocBlockKind.Footer:
                {
                    y += 14;
                    var layout = Layout(b.Text, 8.5f, Muted, bold: false, ContentWidth);
                    Ensure(layout.Height);
                    Draw(canvas!, layout, Margin, y);
                    y += layout.Height;
                    break;
                }
            }
        }

        DrawPageNumber(canvas!, pageNumber);
        pdf.FinishPage(page);

        using var stream = File.Create(outputPath);
        pdf.WriteTo(stream);
    }

    private static StaticLayout Layout(string text, float size, Color color, bool bold, int width)
    {
        var paint = new TextPaint(PaintFlags.AntiAlias) { Color = color, TextSize = size };
        if (bold) paint.SetTypeface(Typeface.Create(Typeface.Default, TypefaceStyle.Bold));
        return StaticLayout.Builder.Obtain(text, 0, text.Length, paint, Math.Max(width, 50))
            .SetLineSpacing(0, 1.15f)
            .SetIncludePad(false)
            .Build();
    }

    private static void Draw(Canvas canvas, StaticLayout layout, float x, float y)
    {
        canvas.Save();
        canvas.Translate(x, y);
        layout.Draw(canvas);
        canvas.Restore();
    }

    private static void DrawPageNumber(Canvas canvas, int number)
    {
        using var p = new Paint { Color = Muted, TextSize = 8.5f, AntiAlias = true, TextAlign = Paint.Align.Right };
        canvas.DrawText(number.ToString(), PageWidth - Margin, PageHeight - Margin / 2f, p);
    }
}
