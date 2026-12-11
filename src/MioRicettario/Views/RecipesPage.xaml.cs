using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class RecipesPage : ContentPage
{
    private readonly RecipesViewModel _vm;

    public RecipesPage(RecipesViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        SizeChanged += (_, _) => AdaptLayout();
    }

    private int _span = -1;

    /// <summary>Telefono: elenco a righe. Schermi larghi (tablet): griglia di schede con la foto grande, 2–5 colonne.</summary>
    private void AdaptLayout()
    {
        if (Width <= 0) return;
        var span = Width >= 600 ? Math.Clamp((int)(Width / 280), 2, 5) : 1;
        if (span == _span) return;
        _span = span;
        if (span == 1)
        {
            RecipeList.ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical);
            RecipeList.ItemTemplate = (DataTemplate)Resources["RowTemplate"];
        }
        else
        {
            RecipeList.ItemsLayout = new GridItemsLayout(span, ItemsLayoutOrientation.Vertical);
            RecipeList.ItemTemplate = (DataTemplate)Resources["CardTemplate"];
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.LoadAsync();
    }
}
