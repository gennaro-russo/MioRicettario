using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class RecipesPage : ContentPage
{
    private readonly RecipesViewModel _vm;

    public RecipesPage(RecipesViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.LoadAsync();
    }
}
