using System.Xml.Linq;

namespace Zipflare.Domain.Tests;

public class NoticesTests
{
    [Fact]
    public void Every_shipped_package_is_listed_with_its_version()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Zipflare.slnx")))
            root = root.Parent!;
        var notices = File.ReadAllText(Path.Combine(root.FullName, "THIRD-PARTY-NOTICES.txt"));
        var packages = new[] { "Domain", "Cli", "Gui" }
            .SelectMany(name => XDocument.Load(Path.Combine(root.FullName, "src", $"Zipflare.{name}", $"Zipflare.{name}.csproj")).Descendants("PackageReference"))
            .Select(reference => (Id: (string)reference.Attribute("Include")!, Version: (string)reference.Attribute("Version")!));

        // Avalonia.* travel under the one Avalonia section, at the same version.
        Assert.All(packages, p => Assert.Contains($"{(p.Id.StartsWith("Avalonia.") ? "Avalonia" : p.Id)} {p.Version} (MIT)", notices));
    }
}
