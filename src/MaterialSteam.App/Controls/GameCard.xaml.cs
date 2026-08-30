using System.Windows;
using System.Windows.Controls;
using MaterialSteam.App.ViewModels;

namespace MaterialSteam.App.Controls;

public partial class GameCard : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.Register(
        nameof(Shell), typeof(ShellViewModel), typeof(GameCard), new PropertyMetadata(null));

    public GameCard() => InitializeComponent();

    public ShellViewModel? Shell
    {
        get => (ShellViewModel?)GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }
}
