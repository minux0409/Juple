namespace Juple.UnitTests.Admin;

/// <summary>
/// Purpose limitation: records kept only because the law requires it are written at account deletion, purged by retention and
/// read by the owner's retention views and classification. A new reader of them has to be added here on purpose.
/// </summary>
public sealed class LegalRecordPurposeTests
{
    [Fact]
    public void OnlyDeletionRetentionAndTheOwnersViewsTouchLegalRecords()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Juple.sln")))
        {
            directory = directory.Parent;
        }

        var source = Path.Combine(directory!.FullName, "src");
        var users = Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains("Migrations") && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                && File.ReadAllText(path).Contains(".LegalRecords", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["AccountDeletionStore.cs", "AdminAccessLogStore.cs", "AdminRetentionReadStore.cs", "RetentionStore.cs"], users);
    }
}
