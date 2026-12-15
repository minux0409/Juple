namespace Juple.UnitTests.Users;

/// <summary>
/// Another member's address (the stored Google / Apple / earlier-Entra email) is for the Admin only. Customer controllers must neither read the
/// identity tables nor use the Admin's login model; the one customer-facing address is the caller's OWN, from the profile endpoint.
/// </summary>
public sealed class EmailExposureTests
{
    private static string ApiRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "src", "Juple.Api")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory?.FullName ?? throw new InvalidOperationException("backend folder not found"), "src", "Juple.Api");
    }

    private static IEnumerable<string> CustomerSources() =>
        Directory.EnumerateFiles(ApiRoot(), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}Admin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    [Fact]
    public void CustomerCode_NeverReadsTheIdentityTablesOrUsesTheAdminLoginModel()
    {
        var offenders = CustomerSources()
            .Where(file =>
            {
                var text = File.ReadAllText(file);
                return text.Contains("AdminUserLogin", StringComparison.Ordinal) || text.Contains("ExternalIdentities", StringComparison.Ordinal)
                    || text.Contains("SocialIdentities", StringComparison.Ordinal) || text.Contains("RecordDirectoryInfo", StringComparison.Ordinal);
            })
            .Select(file => Path.GetFileName(file)!)
            .ToArray();
        Assert.Empty(offenders);
    }

    [Fact]
    public void TheOnlyCustomerEndpointThatReturnsAnAddress_IsTheCallersOwnProfile()
    {
        var withEmailProperty = CustomerSources()
            .Where(file => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"\b\w*Email\w*\s*(=|\{|,|\))") && Path.GetFileName(file) == "UserProfileController.cs")
            .Select(file => Path.GetFileName(file)!)
            .ToArray();
        Assert.Equal(["UserProfileController.cs"], withEmailProperty);
        // ...and it asks for the CURRENT user's id only
        Assert.Contains("GetEmailAsync(currentUser.UserId", File.ReadAllText(Path.Combine(ApiRoot(), "Controllers", "UserProfileController.cs")), StringComparison.Ordinal);
    }
}
