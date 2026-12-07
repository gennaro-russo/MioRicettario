using Android.OS;
using Android.Print;

namespace MioRicettario.Platforms.Droid;

/// <summary>Passa un PDF già pronto al servizio di stampa di Android (stampanti di rete, "Salva come PDF").</summary>
public sealed class PdfPrintAdapter(string pdfPath, string jobName) : PrintDocumentAdapter
{
    public override void OnLayout(PrintAttributes? oldAttributes, PrintAttributes? newAttributes,
        CancellationSignal? cancellationSignal, LayoutResultCallback? callback, Bundle? extras)
    {
        if (cancellationSignal?.IsCanceled == true)
        {
            callback?.OnLayoutCancelled();
            return;
        }
        var info = new PrintDocumentInfo.Builder(jobName)
            .SetContentType(PrintContentType.Document)
            .Build();
        callback?.OnLayoutFinished(info, true);
    }

    public override void OnWrite(PageRange[]? pages, ParcelFileDescriptor? destination,
        CancellationSignal? cancellationSignal, WriteResultCallback? callback)
    {
        try
        {
            using var input = File.OpenRead(pdfPath);
            using var output = new Java.IO.FileOutputStream(destination!.FileDescriptor);
            var buffer = new byte[16 * 1024];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                output.Write(buffer, 0, read);
            callback?.OnWriteFinished([PageRange.AllPages!]);
        }
        catch (Exception ex)
        {
            callback?.OnWriteFailed(ex.Message);
        }
    }
}
