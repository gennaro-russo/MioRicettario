using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class MenuRecipePickerPage : ContentPage
{
    private readonly MenuRecipePickerViewModel _vm;

    public MenuRecipePickerPage(MenuRecipePickerViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try { await _vm.LoadAsync(); }
        catch (Exception ex) { await DisplayAlertAsync("Ricette", ex.Message, "OK"); }
    }
}
