using Avalonia.Controls;

namespace Turbozip.Gui.Views;

/// <summary>The one modal: a password, or a yes or no. Closes with null when the user gives up.</summary>
public partial class PromptWindow : Window
{
    // For the XAML loader.
    public PromptWindow() => InitializeComponent();

    public PromptWindow(string heading, string accept, bool password, string? error = null)
        : this()
    {
        Heading.Text = heading;
        Yes.Content = accept;
        Password.IsVisible = PasswordLabel.IsVisible = password;
        Error.Text = error;
        Error.IsVisible = error is not null;
        Yes.Click += (_, _) => Close(password ? Password.Text ?? "" : "");
        No.Click += (_, _) => Close(null);
        Opened += (_, _) => (password ? (Control)Password : No).Focus();
    }
}
