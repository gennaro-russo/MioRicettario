using MioRicettario.Services;
using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class WhatsAppImportPage : ContentPage
{
    private readonly WhatsAppImportViewModel _vm;
    private readonly SocialWebViewReader _reader;

    public WhatsAppImportPage(WhatsAppImportViewModel vm, SocialWebViewReader reader)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        _reader = reader;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _reader.Attach(ReaderWebView);
        await _vm.OnAppearingAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _reader.Detach(ReaderWebView);
    }
}
