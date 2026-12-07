using MioRicettario.ViewModels;

namespace MioRicettario.Views;

public partial class EditRecipePage : ContentPage
{
    public EditRecipePage(EditRecipeViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}
