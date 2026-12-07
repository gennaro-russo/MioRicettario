using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class TaxonomyPage : ContentPage
{
    private readonly TaxonomyViewModel _vm;

    public TaxonomyPage(TaxonomyViewModel vm)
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
