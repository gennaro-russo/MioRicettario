using MioRicettario.ViewModels;

namespace MioRicettario.Views;

/// <summary>Modalità cucina: lo schermo resta acceso finché la pagina è aperta.</summary>
public partial class CookingModePage : ContentPage
{
    private readonly CookingModeViewModel _vm;
    private bool _loaded;

    public CookingModePage(CookingModeViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        _vm.VideoReady += (_, video) =>
        {
            if (video?.Html is not null) VideoView.Source = new HtmlWebViewSource { Html = video.Html, BaseUrl = video.BaseUrl };
            else if (video?.Url is not null) VideoView.Source = new UrlWebViewSource { Url = video.Url };
            _videoUrl = video?.Url;
        };

        // Scorrimento orizzontale per cambiare passaggio.
        var left = new SwipeGestureRecognizer { Direction = SwipeDirection.Left };
        left.Swiped += (_, _) => { if (_vm.NextCommand.CanExecute(null)) _vm.NextCommand.Execute(null); };
        var right = new SwipeGestureRecognizer { Direction = SwipeDirection.Right };
        right.Swiped += (_, _) => { if (_vm.PreviousCommand.CanExecute(null)) _vm.PreviousCommand.Execute(null); };
        Content.GestureRecognizers.Add(left);
        Content.GestureRecognizers.Add(right);
    }

    private string? _videoUrl;

    private void OnVideoNavigating(object? sender, WebNavigatingEventArgs e) =>
        MioRicettario.Services.ExternalLinks.HandleNavigating(sender, e, () => _videoUrl);

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        DeviceDisplay.Current.KeepScreenOn = true;
        if (!_loaded)
        {
            _loaded = true;
            await _vm.LoadAsync();
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        DeviceDisplay.Current.KeepScreenOn = false;
    }
}
