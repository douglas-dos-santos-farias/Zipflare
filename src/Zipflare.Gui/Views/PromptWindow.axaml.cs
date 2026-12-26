using Avalonia.Controls;

namespace Zipflare.Gui.Views;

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
        ShowError(error);
        Yes.Click += (_, _) =>
        {
            if (password && string.IsNullOrEmpty(Password.Text))
            {
                ShowError("Enter the password.");
                Password.Focus();
                return;
            }

            Close(Password.Text ?? "");
        };
        No.Click += (_, _) => Close(null);
        Opened += (_, _) => (password ? (Control)Password : No).Focus();
    }

    private void ShowError(string? error)
    {
        Error.Text = error;
        Error.IsVisible = error is not null;
    }
}
