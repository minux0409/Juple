using System.Globalization;
using Azure.Storage.Blobs;
using Juple.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Juple.Infrastructure.Users.ContentTransfer;

/// <summary>
/// The one-shot runtime mode <c>--transfer-account-content</c> (same image as the API, started by hand as a Container Apps Job execution; never an
/// HTTP endpoint). Default is a dry run. Output carries codes, counts and ids only. Exit codes: 0 done / dry run clean, 2 stopped by a check, 1 failure.
/// </summary>
public static class AccountContentTransferCommand
{
    public static async Task<int> RunAsync(string[] args, IServiceProvider services, TextWriter output, TimeProvider? clock = null)
    {
        string? Value(string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JupleDbContext>();
        var blobs = new AzureAccountTransferBlobStore(scope.ServiceProvider.GetRequiredService<BlobContainerClient>());
        var options = int.TryParse(Value("--drain-seconds"), NumberStyles.None, CultureInfo.InvariantCulture, out var drain)
            ? new AccountContentTransferOptions { WriteDrainTimeout = TimeSpan.FromSeconds(Math.Clamp(drain, 0, 600)) }
            : new AccountContentTransferOptions();
        var service = new AccountContentTransferService(db, blobs, clock ?? TimeProvider.System, options);

        // Only ever by naming it: the new account may hold an admin grant (the operator moving to a new sign-in). The earlier account never may.
        var allowOperatorTarget = args.Contains("--allow-operator-target", StringComparer.Ordinal);
        TransferReport report;
        if (Value("--recover") is { } recoverId && long.TryParse(recoverId, NumberStyles.None, CultureInfo.InvariantCulture, out var recover))
        {
            report = await service.RecoverAsync(recover);
        }
        else if (Value("--verify") is { } verifyId && long.TryParse(verifyId, NumberStyles.None, CultureInfo.InvariantCulture, out var verify))
        {
            report = await service.InspectAsync(verify);
        }
        else if (Value("--rollback") is { } rollbackId && long.TryParse(rollbackId, NumberStyles.None, CultureInfo.InvariantCulture, out var rollback))
        {
            report = await service.RollbackAsync(rollback, Value("--note") ?? string.Empty, allowOperatorTarget: allowOperatorTarget);
        }
        else if (args.Contains("--execute", StringComparer.Ordinal))
        {
            report = await service.ExecuteAsync(Value("--from") ?? string.Empty, Value("--to") ?? string.Empty, Value("--note") ?? string.Empty, Value("--confirm-hash") ?? string.Empty, allowOperatorTarget: allowOperatorTarget);
        }
        else
        {
            report = await service.DryRunAsync(Value("--from") ?? string.Empty, Value("--to") ?? string.Empty, allowOperatorTarget: allowOperatorTarget);
        }

        Print(report, output);
        return report.Outcome switch
        {
            TransferOutcome.Aborted => 2,
            TransferOutcome.Failed => 1,
            _ => 0,
        };
    }

    public static void Print(TransferReport report, TextWriter output)
    {
        output.WriteLine($"transfer.outcome {report.Outcome}");
        if (report.TransferId is { } id)
        {
            output.WriteLine($"transfer.id {id}");
        }

        foreach (var code in report.Aborts)
        {
            output.WriteLine($"transfer.stop {code}");
        }

        foreach (var warning in report.Warnings)
        {
            output.WriteLine($"transfer.warning {warning}");
        }

        foreach (var count in report.Counts)
        {
            output.WriteLine($"transfer.rows {count.Table}.{count.Column} moved={count.Moved} leftWithEarlierAccount={count.Skipped}");
        }

        if (report.BlobFiles > 0 || report.BlobBytes > 0)
        {
            output.WriteLine($"transfer.blobs files={report.BlobFiles} bytes={report.BlobBytes}");
        }

        foreach (var note in report.Notes)
        {
            output.WriteLine($"transfer.note {note}");
        }

        if (report.PlanHash is { } hash)
        {
            output.WriteLine($"transfer.planHash {hash}");
        }
    }
}
