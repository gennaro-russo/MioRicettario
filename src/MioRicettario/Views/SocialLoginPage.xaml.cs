namespace MioRicettario.Views;

/// <summary>Accesso a Instagram o Facebook dentro l'app (query "site": instagram | facebook).</summary>
public partial class SocialLoginPage : ContentPage, IQueryAttributable
{
    private string _url = InstagramUrl;
    private const string InstagramUrl = "https://www.instagram.com/accounts/login/";
    private const string FacebookUrl = "https://m.facebook.com/login/";

    public SocialLoginPage()
    {
        InitializeComponent();
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        var facebook = query.TryGetValue("site", out var s) && string.Equals(s?.ToString(), "facebook", StringComparison.OrdinalIgnoreCase);
        _url = facebook ? FacebookUrl : InstagramUrl;
        Title = facebook ? "Accedi a Facebook" : "Accedi a Instagram";
        LoginView.Source = new UrlWebViewSource { Url = _url };
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        LoginView.Source ??= new UrlWebViewSource { Url = _url };
    }

    /// <summary>Ignoro i tentativi della pagina di aprire l'app di Instagram/Facebook (intent://, instagram://…).</summary>
    private void OnNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (!e.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !e.Url.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
            e.Cancel = true;
    }

    private void OnReloadClicked(object? sender, EventArgs e) => LoginView.Source = new UrlWebViewSource { Url = _url };

    private async void OnDoneClicked(object? sender, EventArgs e)
    {
#if ANDROID
        // Salvo subito i cookie della sessione, così il lettore dei post li trova.
        Android.Webkit.CookieManager.Instance?.Flush();
#endif
        await Shell.Current.GoToAsync("..");
    }
}
