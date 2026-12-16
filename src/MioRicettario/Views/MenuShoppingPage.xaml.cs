using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class MenuShoppingPage : ContentPage
{
    private readonly MenuShoppingViewModel _vm;

    public MenuShoppingPage(MenuShoppingViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try { await _vm.LoadAsync(); }
        catch (Exception ex) { await DisplayAlertAsync("Spesa del menu", ex.Message, "OK"); }
    }
}
