using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class MenuDetailPage : ContentPage
{
    private readonly MenuDetailViewModel _vm;

    public MenuDetailPage(MenuDetailViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try { await _vm.LoadAsync(); }
        catch (Exception ex) { await DisplayAlertAsync("Menu", ex.Message, "OK"); }
    }

    protected override async void OnDisappearing()
    {
        base.OnDisappearing();
        try { await _vm.SaveTextAsync(); }
        catch (Exception) { /* il menu potrebbe essere stato eliminato */ }
    }
}
