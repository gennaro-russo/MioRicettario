using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class MenusPage : ContentPage
{
    private readonly MenusViewModel _vm;

    public MenusPage(MenusViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
        SizeChanged += (_, _) =>
        {
            // Tablet: schede su più colonne.
            var span = Width >= 700 ? Math.Clamp((int)(Width / 380), 2, 3) : 1;
            if (MenuList.ItemsLayout is GridItemsLayout g && g.Span == span) return;
            MenuList.ItemsLayout = span == 1 ? new LinearItemsLayout(ItemsLayoutOrientation.Vertical) : new GridItemsLayout(span, ItemsLayoutOrientation.Vertical);
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        try { await _vm.LoadAsync(); }
        catch (Exception ex) { await DisplayAlertAsync("Menu", ex.Message, "OK"); }
    }
}
