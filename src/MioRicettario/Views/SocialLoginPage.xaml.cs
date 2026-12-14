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

    // ---------- Modalità "prendi il testo dal post" ----------

    private static TaskCompletionSource<string?>? _pick;
    private bool _pickMode;

    /// <summary>Apre il post in questa pagina e restituisce il testo scelto dall'utente (null se torna indietro).</summary>
    public static async Task<string?> PickTextAsync(string postUrl, bool facebook)
    {
        _pick?.TrySetResult(null);
        _pick = new TaskCompletionSource<string?>();
        await Shell.Current.GoToAsync($"{nameof(SocialLoginPage)}?site={(facebook ? "facebook" : "instagram")}&url={Uri.EscapeDataString(postUrl)}");
        return await _pick.Task;
    }

    // Testo selezionato dall'utente oppure, se non ha selezionato niente, il blocco di testo più lungo visibile (dopo aver aperto «Altro»).
    private const string PickScript =
        "(function(){try{var sel=(window.getSelection&&window.getSelection().toString()||'').trim();if(sel.length>20)return btoa(unescape(encodeURIComponent(sel)));" +
        "document.querySelectorAll('div[role=button],span[role=button]').forEach(function(b){var t=(b.innerText||'').trim().toLowerCase();if(t==='altro'||t==='see more'||t==='mostra altro'||t==='…altro'||t==='more'){try{b.click();}catch(e){}}});" +
        "var best='';document.querySelectorAll('[data-ad-preview=\"message\"],[data-ad-comet-preview=\"message\"],h1,article,div[dir=auto],span[dir=auto],p').forEach(function(e){var t=(e.innerText||'').trim();if(t.length>best.length&&t.length<15000)best=t;});" +
        "return btoa(unescape(encodeURIComponent(best)));}catch(e){return '';}})()";

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("url", out var postUrl) && postUrl is string u && u.Length > 0)
        {
            _pickMode = true;
            _url = Uri.UnescapeDataString(u);
            Title = "Prendi il testo dal post";
            HintLabel.Text = "Se il testo è tagliato tocca «Altro» nella pagina. Puoi anche selezionare solo la parte con la ricetta (tieni premuto e trascina). Poi tocca «Usa questo testo».";
            DoneButton.Text = "Usa questo testo";
            LoginView.Source = new UrlWebViewSource { Url = _url };
            return;
        }

        var facebook = query.TryGetValue("site", out var s) && string.Equals(s?.ToString(), "facebook", StringComparison.OrdinalIgnoreCase);
        _url = facebook ? FacebookUrl : InstagramUrl;
        Title = facebook ? "Accedi a Facebook" : "Accedi a Instagram";
        LoginView.Source = new UrlWebViewSource { Url = _url };
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (_pickMode) { _pick?.TrySetResult(null); _pick = null; }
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
        if (_pickMode)
        {
            string? text = null;
            try
            {
                var raw = await LoginView.EvaluateJavaScriptAsync(PickScript);
                raw = raw?.Trim().Trim('"').Replace("\\n", "").Replace("\\/", "/");
                if (!string.IsNullOrEmpty(raw)) text = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(raw));
            }
            catch (Exception) { /* pagina non leggibile */ }

            if (string.IsNullOrWhiteSpace(text) || text.Length < 30)
            {
                await DisplayAlertAsync("Prendi il testo", "Non trovo il testo del post in questa pagina. Se vedi la pagina di accesso, entra con il tuo account e riprova.", "OK");
                return;
            }
#if ANDROID
            Android.Webkit.CookieManager.Instance?.Flush();
#endif
            _pick?.TrySetResult(text);
            _pick = null;
            await Shell.Current.GoToAsync("..");
            return;
        }

#if ANDROID
        // Salvo subito i cookie della sessione, così il lettore dei post li trova.
        Android.Webkit.CookieManager.Instance?.Flush();
#endif
        await Shell.Current.GoToAsync("..");
    }
}
