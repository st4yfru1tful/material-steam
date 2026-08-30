using System.Windows.Controls;

namespace MaterialSteam.App.Views;

public partial class LibraryView : System.Windows.Controls.UserControl
{
    public LibraryView() => InitializeComponent();
    public void FocusSearch() { LibrarySearchBox.Focus(); LibrarySearchBox.SelectAll(); }
}
