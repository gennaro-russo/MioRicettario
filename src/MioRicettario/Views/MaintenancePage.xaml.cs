using MioRicettario.Services;
using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class MaintenancePage : ContentPage
{
    private readonly MaintenanceViewModel _vm;
    private readonly SocialWebViewReader _reader;

    public MaintenancePage(MaintenanceViewModel vm, SocialWebViewReader reader)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        _reader = reader;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _reader.Attach(ReaderWebView);
        if (!_vm.IsBusy) await _vm.LoadAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _reader.Detach(ReaderWebView);
    }
}
