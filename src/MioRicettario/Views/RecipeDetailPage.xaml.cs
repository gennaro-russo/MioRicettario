using System.ComponentModel;
using MioRicettario.Core.Video;
using MioRicettario.Services;
using MioRicettario.ViewModels;

namespace MioRicettario.Views;

/// <summary>
/// Dettaglio ricetta con il video affiancato: sopra al testo con il telefono in verticale,
/// a sinistra del testo con il telefono in orizzontale.
/// </summary>
public partial class RecipeDetailPage : ContentPage
{
    private readonly RecipeDetailViewModel _vm;
    private readonly SettingsService _settings;
    private VideoContent? _video;
    private bool? _lastLandscape;

    private readonly SocialWebViewReader _reader;

    public RecipeDetailPage(RecipeDetailViewModel vm, SettingsService settings, SocialWebViewReader reader)
    {
        _reader = reader;
        InitializeComponent();
        BindingContext = _vm = vm;
        _settings = settings;
        _vm.VideoChanged += (_, video) => LoadVideo(video);
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        SizeChanged += (_, _) => UpdateLayout(force: false);
    }

    private bool _fullscreen;

    /// <summary>Indietro con il video a tutto schermo: esce dal tutto schermo invece di chiudere la ricetta.</summary>
    protected override bool OnBackButtonPressed()
    {
#if ANDROID
        if (Platforms.Droid.FullscreenChromeClient.ExitFullscreen()) return true;
#endif
        if (_fullscreen) { SetFullscreen(false); return true; }
        return base.OnBackButtonPressed();
    }

    private void OnFullscreenClicked(object? sender, EventArgs e) => SetFullscreen(!_fullscreen);

    /// <summary>Video a tutto schermo: niente barre, niente testo, il telefono si può ruotare.</summary>
    private void SetFullscreen(bool on)
    {
        _fullscreen = on;
        Shell.SetNavBarIsVisible(this, !on);
        Shell.SetTabBarIsVisible(this, !on);
        ContentArea.IsVisible = !on;
        FullscreenButton.Text = on ? "✕" : "⛶";
#if ANDROID
        Platforms.Droid.FullscreenChromeClient.SetImmersive(on);
#endif
        UpdateLayout(force: true);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _reader.Attach(ReaderWebView);
        await _vm.LoadAsync();
    }

    protected override async void OnDisappearing()
    {
        base.OnDisappearing();
        if (_fullscreen) SetFullscreen(false);
        _reader.Detach(ReaderWebView);
        // Metto in pausa il video quando si passa ad un'altra pagina (es. modalità cucina).
        try { await VideoView.EvaluateJavaScriptAsync("document.querySelectorAll('video').forEach(function(v){v.pause();})"); }
        catch (Exception) { }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecipeDetailViewModel.IsVideoVisible)) UpdateLayout(force: true);
    }

    private void LoadVideo(VideoContent? video)
    {
        _video = video;
        if (video is null)
        {
            VideoView.Source = null;
        }
        else if (video.Html is not null)
        {
            VideoView.Source = new HtmlWebViewSource { Html = video.Html, BaseUrl = video.BaseUrl };
        }
        else if (video.Url is not null)
        {
            VideoView.Source = new UrlWebViewSource { Url = video.Url };
        }
        UpdateLayout(force: true);
    }

    private void UpdateLayout(bool force)
    {
        if (Width <= 0 || Height <= 0) return;
        var landscape = Width > Height;
        if (!force && _lastLandscape == landscape) { ResizeVideoRow(landscape); return; }
        _lastLandscape = landscape;

        var showVideo = _video is not null && _vm.IsVideoVisible;
        VideoArea.IsVisible = showVideo;

        Root.RowDefinitions.Clear();
        Root.ColumnDefinitions.Clear();

        if (_fullscreen && showVideo)
        {
            Grid.SetRow(VideoArea, 0); Grid.SetColumn(VideoArea, 0);
            return;
        }

        if (!showVideo)
        {
            Grid.SetRow(ContentArea, 0);
            Grid.SetColumn(ContentArea, 0);
            return;
        }

        if (landscape)
        {
            Root.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1.1, GridUnitType.Star)));
            Root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetRow(VideoArea, 0); Grid.SetColumn(VideoArea, 0);
            Grid.SetRow(ContentArea, 0); Grid.SetColumn(ContentArea, 1);
        }
        else
        {
            Root.RowDefinitions.Add(new RowDefinition(new GridLength(VideoHeight())));
            Root.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            Grid.SetRow(VideoArea, 0); Grid.SetColumn(VideoArea, 0);
            Grid.SetRow(ContentArea, 1); Grid.SetColumn(ContentArea, 0);
        }
    }

    private void ResizeVideoRow(bool landscape)
    {
        if (!landscape && Root.RowDefinitions.Count == 2)
            Root.RowDefinitions[0].Height = new GridLength(VideoHeight());
    }

    /// <summary>Altezza del video in verticale: 16:9 per i video classici, più alto per i reel, entro il limite impostato.</summary>
    private double VideoHeight()
    {
        var isVertical = _video?.Url?.Contains("instagram.com", StringComparison.OrdinalIgnoreCase) == true;
        var natural = isVertical ? Width * 1.25 : Width * 9 / 16;
        return Math.Min(natural, Height * _settings.VideoHeightRatio);
    }

    /// <summary>I link toccati nel video (es. il profilo Instagram) si aprono nell'app esterna.</summary>
    private void OnVideoNavigating(object? sender, WebNavigatingEventArgs e) =>
        ExternalLinks.HandleNavigating(sender, e, () => _video?.Url);

    private void OnIngredientTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject { BindingContext: IngredientItem item } && item.IsItem)
            item.IsChecked = !item.IsChecked;
    }
}
