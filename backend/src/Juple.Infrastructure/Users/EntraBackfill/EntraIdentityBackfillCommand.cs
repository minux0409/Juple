using System.Globalization;
using Juple.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Juple.Infrastructure.Users.EntraBackfill;

/// <summary>
/// The one-shot runtime mode <c>--backfill-entra-identities</c> (same image as the API, started by hand as a Container Apps Job execution; never
/// an HTTP endpoint). Dry run by default; <c>--execute</c> writes. Output is counts and a failure code only. Exit codes: 0 done / dry run clean, 1 failure.
/// </summary>
public static class EntraIdentityBackfillCommand
{
    public static async Task<int> RunAsync(string[] args, IServiceProvider services, TextWriter output)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JupleDbContext>();
        var lister = scope.ServiceProvider.GetService<IEntraUserLister>();
        var options = scope.ServiceProvider.GetRequiredService<Juple.Application.Users.DeleteAccount.EntraAccountDeletionOptions>();
        if (lister is null)
        {
            await output.WriteLineAsync("backfill.failed directoryNotConfigured");
            return 1;
        }

        var report = await new EntraIdentityBackfillService(db, lister, options).RunAsync(args.Contains("--execute", StringComparer.Ordinal));
        var inv = CultureInfo.InvariantCulture;
        await output.WriteLineAsync($"backfill.outcome {report.Outcome}" + (report.FailureCode is null ? string.Empty : " code=" + report.FailureCode));
        await output.WriteLineAsync(string.Create(inv,
            $"backfill.counts directoryUsers={report.DirectoryUsers} unreadable={report.DirectoryUsersUnreadable} rowsInTenant={report.RowsInTenant} matched={report.Matched} " +
            $"notInDirectory={report.NotInDirectory} wouldChange={report.WouldChange} changed={report.Changed} unchanged={report.Unchanged} " +
            $"providerNotConfirmed={report.ProviderNotConfirmed} emailNotAvailable={report.EmailNotAvailable} directoryOnly={report.DirectoryOnly} " +
            $"rowsOfOtherTenants={report.RowsOfOtherTenants} rowsOfJupleSignIn={report.RowsOfJupleSignIn}"));
        return report.Outcome == BackfillOutcome.Failed ? 1 : 0;
    }
}
