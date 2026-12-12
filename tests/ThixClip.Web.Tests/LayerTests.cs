using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using ThixClip.Web.Hosting;

namespace ThixClip.Web.Tests;

/// <summary>
/// The rules of the layers (MatDesign docs/PRODUCT-MODULES.md, section 1a), each a test that fails: the product (ThixClip.Web) knows nothing of its
/// host, only the contract ThixClip shares with it; the adapter (ThixClip.CloudModule) knows the module SDK and the product, nothing
/// else of MatCloud; the business layer and the data never see a request; nothing of the host is shipped with the packages.
/// </summary>
public sealed partial class LayerTests
{
    /// <summary>What of MatCloud the product may know: the contract (the copy in ThixClip.Contract, assembly MatCloud.Contract).</summary>
    private static readonly string[] ProductMayKnow = ["MatCloud.Contract"];

    [Fact]
    public void TheProductReferencesNothingOfMatCloudButTheContract()
    {
        var references = typeof(ClipWeb).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.Contains("MatCloud.Contract", references);
        Assert.DoesNotContain(references, name => name.StartsWith("MatCloud", StringComparison.Ordinal) && !ProductMayKnow.Contains(name));
        Assert.DoesNotContain(references, name => name.StartsWith("ThixClip.", StringComparison.Ordinal) && name != "ThixClip.Web");
    }

    [Fact]
    public void TheProductsSourcesNameNoHost()
    {
        var offending = Sources("src/ThixClip.Web")
            .SelectMany(file => File.ReadLines(file).Select((line, i) => (file, line, number: i + 1)))
            .Where(x => HostNamespace().IsMatch(x.line))
            .Select(x => $"{Path.GetFileName(x.file)}:{x.number}: {x.line.Trim()}")
            .ToList();
        Assert.True(offending.Count == 0, "ThixClip.Web names its host:\n" + string.Join('\n', offending));
    }

    [Fact]
    public void TheBusinessLayerAndTheDataNeverSeeARequest()
    {
        var offending = Sources("src/ThixClip.Web/Business").Concat(Sources("src/ThixClip.Web/Data"))
            .Where(file => File.ReadAllText(file) is var text && (text.Contains("HttpContext", StringComparison.Ordinal) || text.Contains("using Microsoft.AspNetCore", StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .ToList();
        Assert.True(offending.Count == 0, "HttpContext or ASP.NET Core below the pages: " + string.Join(", ", offending));
    }

    [Fact]
    public void TheAdapterReferencesOnlyTheSdkAndTheProduct()
    {
        var project = XDocument.Load(Path.Combine(Repository.Root, "src", "ThixClip.CloudModule", "ThixClip.CloudModule.csproj"));
        var projects = project.Descendants("ProjectReference").Select(r => Path.GetFileNameWithoutExtension(((string)r.Attribute("Include")!).Replace('\\', '/'))).Order().ToList();
        var packages = project.Descendants("PackageReference").Select(r => (string)r.Attribute("Include")!).ToList();
        Assert.Equal(["ThixClip.Web"], projects);
        Assert.Equal(["MatCloud.Modules"], packages);

        var offending = Sources("src/ThixClip.CloudModule")
            .SelectMany(file => File.ReadLines(file).Where(line => line.TrimStart().StartsWith("using MatCloud.", StringComparison.Ordinal) && !AdapterNamespace().IsMatch(line)))
            .ToList();
        Assert.True(offending.Count == 0, "the adapter uses more of MatCloud than the SDK:\n" + string.Join('\n', offending));
    }

    [Fact]
    public void WhatTheHostSuppliesIsNeverShipped()
    {
        // the host supplies MatCloud.Contract and MatCloud.Modules: compiled against, PrivateAssets="all", so neither is in a package of ThixClip
        foreach (var name in new[] { "ThixClip.Web", "ThixClip.CloudModule" })
        {
            var project = XDocument.Load(Path.Combine(Repository.Root, "src", name, name + ".csproj"));
            var supplied = project.Descendants().Where(e => e.Name.LocalName is "ProjectReference" or "PackageReference")
                .Where(e => ((string)e.Attribute("Include")!).Contains("Contract", StringComparison.Ordinal) || (string)e.Attribute("Include")! == "MatCloud.Modules");
            Assert.All(supplied, e => Assert.Equal("all", (string?)e.Attribute("PrivateAssets")));
        }
    }

    [Fact]
    public void TheMigrationsKeepTheirHistoryInTheSchemaClip()
    {
        using var db = Data.ClipDatabase.Open("Host=localhost;Database=none");
        var options = db.GetService<IDbContextOptions>();
        var relational = options.Extensions.OfType<RelationalOptionsExtension>().Single();
        Assert.Equal(("__EFMigrationsHistory", "clip"), (relational.MigrationsHistoryTableName, relational.MigrationsHistoryTableSchema));
        Assert.Equal("clip", db.Model.GetDefaultSchema());
    }

    [Fact]
    public void TheProductKeepsNoCopyOfMatUisRazorHelpers()
    {
        // the form field, the button row, the toolbar, the pager, the empty state, icons and dates are MatUi's (package MatUi, MatDesign docs/RAZOR.md)
        var assembly = typeof(ClipWeb).Assembly;
        Assert.Contains(assembly.GetReferencedAssemblies(), a => a.Name == "MatUi");
        Assert.DoesNotContain(assembly.GetTypes(), t => typeof(Microsoft.AspNetCore.Razor.TagHelpers.ITagHelper).IsAssignableFrom(t));
        string[] helpers = ["ToolbarModel", "PagerModel", "EmptyStateModel", "FilterField", "SortOption", "Choice", "ListQuery", "UiDates", "UiHtml"];
        Assert.DoesNotContain(assembly.GetTypes(), t => helpers.Contains(t.Name));
    }

    [Fact]
    public void ThePagesLiveUnderClipAndOnlyTheMenuIsShared()
    {
        // a host serves many libraries: Pages/_ViewStart.cshtml or Pages/_ViewImports.cshtml, a page or a partial at a path another library has,
        // would collide (MatCloud's ModuleRuleTests). Everything of ThixClip is in Pages/Clip; the menu the host's layout renders by its name is shared.
        var pages = Path.Combine(Repository.Root, "src", "ThixClip.Web", "Pages");
        var files = Directory.EnumerateFiles(pages, "*.cshtml", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(pages, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith("Clip/", StringComparison.Ordinal))
            .ToList();
        Assert.Equal(["Shared/" + ClipWeb.MenuPartial + ".cshtml"], files);
    }

    /// <summary>A using, a type or a page directive of the host: MatCloud.Core, MatCloud.Modules, MatCloud.Apps …, or the host's tag helpers.</summary>
    [GeneratedRegex(@"\bMatCloud\.(Core|Modules|Apps|Tests)\b|@addTagHelper \*, MatCloud|<mc-")]
    private static partial Regex HostNamespace();

    [GeneratedRegex(@"using MatCloud\.Modules(\.[A-Za-z]+)?;")]
    private static partial Regex AdapterNamespace();

    private static IEnumerable<string> Sources(string folder)
        => Directory.EnumerateFiles(Path.Combine(Repository.Root, folder), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal) || f.EndsWith(".js", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}

/// <summary>The folder of the repository (where ThixClip.slnx is).</summary>
public static class Repository
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ThixClip.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("ThixClip.slnx not found above " + AppContext.BaseDirectory);
    }
}
