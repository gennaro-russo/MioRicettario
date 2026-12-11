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
        StepLabel.GestureRecognizers.Add(left);
        StepLabel.GestureRecognizers.Add(right);
        SizeChanged += (_, _) => AdaptLayout();
    }

    private bool? _wide;

    /// <summary>
    /// Tablet in orizzontale (larghezza ≥ 900): passaggio grande a sinistra, video e ingredienti da spuntare a destra.
    /// Telefono: tutto in colonna come prima.
    /// </summary>
    private void AdaptLayout()
    {
        if (Width <= 0) return;
        var wide = Width >= 900 && Width > Height;
        var tablet = Math.Min(Width, Height) >= 600;
        StepLabel.FontSize = tablet ? 34 : 26;
        PrevButton.HeightRequest = NextButton.HeightRequest = tablet ? 80 : 64;
        if (_wide == wide) return;
        _wide = wide;
        _vm.IsWide = wide;

        Root.ColumnDefinitions.Clear();
        if (wide)
        {
            Root.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(2, GridUnitType.Star)));
            Root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(Side, 1);
            Side.IsVisible = true;
            IngredientsButton.IsVisible = false;
            IngredientsBox.IsVisible = false;
            // Il video passa nella colonna laterale, sopra agli ingredienti.
            VideoBox.Content = null;
            VideoBox.IsVisible = false;
            SideVideoHost.Content = VideoView;
            SideVideoHost.HeightRequest = Math.Round(Height * 0.42);
            SideVideoHost.IsVisible = _vm.HasVideo;
        }
        else
        {
            Root.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Side.IsVisible = false;
            IngredientsButton.IsVisible = true;
            IngredientsBox.SetBinding(IsVisibleProperty, static (CookingModeViewModel v) => v.ShowIngredients);
            SideVideoHost.Content = null;
            VideoBox.Content = VideoView;
            VideoBox.SetBinding(IsVisibleProperty, static (CookingModeViewModel v) => v.ShowVideo);
        }
    }

    private void OnIngredientTapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject { BindingContext: IngredientItem item } && item.IsItem)
            item.IsChecked = !item.IsChecked;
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
