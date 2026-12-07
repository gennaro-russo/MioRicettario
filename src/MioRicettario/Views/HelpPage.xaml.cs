namespace MioRicettario.Views;

/// <summary>Guida integrata. Query "section" (google, condiviso, ai, social, whatsapp, controllo) apre il capitolo.</summary>
public partial class HelpPage : ContentPage, IQueryAttributable
{
    private const string BaseUrl = "https://mioricettario.app/guida/";

    public HelpPage()
    {
        InitializeComponent();
        HelpView.Source = new HtmlWebViewSource { Html = HelpContent.Html, BaseUrl = BaseUrl };
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("section", out var s) && s is string section && section.Length > 0)
        {
            var html = HelpContent.Html.Replace("</body>",
                $"<script>window.addEventListener('load',function(){{var e=document.getElementById('{section}');if(e)e.scrollIntoView();}});</script></body>");
            HelpView.Source = new HtmlWebViewSource { Html = html, BaseUrl = BaseUrl };
        }
    }

    /// <summary>I link verso siti esterni si aprono nel browser; quelli interni (#sezione) restano qui.</summary>
    private async void OnNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (e.Url.StartsWith(BaseUrl, StringComparison.OrdinalIgnoreCase) || e.Url.StartsWith("about:") || e.Url.StartsWith("data:"))
            return;
        if (e.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            await Launcher.Default.OpenAsync(new Uri(e.Url));
        }
    }
}
