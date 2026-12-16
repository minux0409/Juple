using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Juple.Application.Images;
using Juple.Application.Items;
using Juple.Domain.Identity;
using Juple.Domain.Users;
using Juple.Infrastructure.Images;
using Juple.Infrastructure.Persistence;
using Juple.Infrastructure.Users.ContentTransfer;
using Juple.IntegrationTests.TestSupport;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Juple.IntegrationTests.Users;

/// <summary>
/// Writes running at the same time as Execute / Rollback: real HTTP requests through the API's own pipeline (filters, controllers, one
/// DbContext per request) against the real database and Azurite. Only the token check is replaced, and a gate holds a chosen upload in
/// the middle of its Blob writes.
/// </summary>
public sealed partial class AccountContentTransferIntegrationTests
{
    private static readonly byte[] Png = CreatePhoto();

    private static byte[] CreatePhoto()
    {
        using var bitmap = new SkiaSharp.SKBitmap(8, 8);
        bitmap.Erase(new SkiaSharp.SKColor(18, 80, 180));
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Stops the next thumbnail upload (the second Blob of an image, just before the row is written) until released.</summary>
    private sealed class BlobGate : HttpPipelinePolicy
    {
        private TaskCompletionSource? _reached;
        private TaskCompletionSource? _release;

        public Task Reached => _reached!.Task.WaitAsync(TimeSpan.FromSeconds(20));

        public void Arm()
        {
            _reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public void Release() => _release!.TrySetResult();

        public override async ValueTask ProcessAsync(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
        {
            if (_reached is { Task.IsCompleted: false } && message.Request.Method == RequestMethod.Put
                && message.Request.Uri.Path.EndsWith(".thumb.webp", StringComparison.Ordinal))
            {
                _reached.TrySetResult();
                await _release!.Task;
            }

            await ProcessNextAsync(message, pipeline);
        }

        public override void Process(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline) => ProcessNext(message, pipeline);
    }

    private static BlobContainerClient GatedContainer(BlobGate gate)
    {
        var options = new BlobClientOptions();
        options.AddPolicy(gate, HttpPipelinePosition.PerCall);
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__BlobStorage") ?? "UseDevelopmentStorage=true";
        return new BlobServiceClient(connection, options).GetBlobContainerClient("item-images");
    }

    private static WebApplicationFactory<Program> ApiHost(BlobGate gate) => new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Terms:EnforceAcceptance", "false");
        builder.UseSetting("Authentication:Juple:Mode", "Disabled");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(GatedContainer(gate));
            // The test caller names its identity in a header; everything after authentication is the real pipeline.
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options => options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var caller = context.Request.Headers["X-Test-Caller"].ToString().Split(':');
                    if (caller.Length == 2)
                    {
                        context.Principal = new ClaimsPrincipal(new ClaimsIdentity(
                            [
                            new Claim("tid", caller[0]), new Claim("oid", caller[1]), new Claim("scp", "access_as_user"),
                            // What a Juple-issued token carries instead (its policies ignore "scp").
                            new Claim(OpenIddict.Abstractions.OpenIddictConstants.Claims.Private.Scope, Juple.Api.Authentication.JupleTokens.ApiScope),
                        ], "test"));
                        context.Success();
                    }

                    return Task.CompletedTask;
                },
            });
        });
    });

    private async Task<HttpClient> ClientAsync(WebApplicationFactory<Program> host, long userId)
    {
        var identity = await _db.ExternalIdentities.AsNoTracking().SingleAsync(row => row.UserId == userId);
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-Caller", $"{identity.TenantId}:{identity.ObjectId}");
        return client;
    }

    private sealed record Race(
        (long Id, string Code) Old, (long Id, string Code) New, (long Id, string Code) Member,
        long Collection, long ItemWithImage, long ItemPlain, long MemberItem, (string Main, string Thumb, byte[] Bytes) Image);

    private async Task<Race> SeedRaceAsync()
    {
        var old = await NewEarlierAccountAsync();
        var @new = await NewSocialAccountAsync();
        // A real social account is also reachable through its Juple identity (that is what the API resolves a token to).
        _db.ExternalIdentities.Add(new ExternalIdentity(@new.Id, JupleIdentity.TenantId, Guid.NewGuid(), DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        var member = await NewEarlierAccountAsync();
        var collection = await NewCollectionAsync(old.Id);
        _db.CollectionCollaborators.Add(new Juple.Domain.Collections.CollectionCollaborator(
            collection, member.Id, Juple.Domain.Collections.CollectionCollaboratorRole.Contributor, old.Id, DateTimeOffset.UtcNow));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var withImage = await NewLinkAsync(old.Id, collection);
        var plain = await NewLinkAsync(old.Id, collection);
        var image = await AddImageAsync(old.Id, withImage);
        var memberItem = await NewLinkAsync(member.Id);
        return new Race(old, @new, member, collection, withImage, plain, memberItem, image);
    }

    private static Task<HttpResponseMessage> UploadImageAsync(HttpClient client, long itemId, HttpContent? file = null)
    {
        var form = new MultipartFormDataContent { { file ?? new ByteArrayContent(Png), "file", "photo.png" } };
        return client.PostAsync($"/api/v1/items/{itemId}/images", form);
    }

    private static Task<HttpResponseMessage> RenameAsync(HttpClient client, long itemId) =>
        client.PutAsJsonAsync($"/api/v1/items/{itemId}/details", new { title = "renamed " + Guid.NewGuid().ToString("N")[..6], memo = (string?)null });

    private AccountContentTransferService RaceService(JupleDbContext db, TimeSpan? drain = null, Func<Task>? rollbackChecked = null, IAccountTransferBlobStore? store = null) =>
        new(db, store ?? NewStore(), _clock, new AccountContentTransferOptions { WriteDrainTimeout = drain ?? TimeSpan.FromSeconds(30), RollbackContentChecked = rollbackChecked });

    private async Task<long> ExecutedAsync(Race race)
    {
        await using var db = NewContext();
        var dry = await RaceService(db).DryRunAsync(race.Old.Code, race.New.Code);
        var done = await RaceService(db).ExecuteAsync(race.Old.Code, race.New.Code, "consent", dry.PlanHash!);
        Assert.Equal(TransferOutcome.Completed, done.Outcome);
        return done.TransferId!.Value;
    }

    private static async Task AssertStillWaitingAsync(Task work) =>
        Assert.False(await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(2))) == work, "it did not wait");

    private async Task<long> OwnerOfAsync(long itemId) => await ScalarAsync("SELECT UserId AS Value FROM items.Items WHERE Id = @p0", itemId);

    /// <summary>Every image row of these accounts sits under its owner's prefix and both of its files exist.</summary>
    private async Task AssertImagesReadableAsync(params long[] userIds)
    {
        foreach (var userId in userIds)
        {
            var names = await _db.Database.SqlQueryRaw<string>(
                "SELECT ii.BlobName AS Value FROM images.ItemImages ii JOIN items.Items i ON i.Id = ii.ItemId WHERE i.UserId = {0}", userId).ToListAsync();
            foreach (var name in names)
            {
                Assert.StartsWith($"items/{userId}/", name);
                Assert.True(await BlobExistsAsync(name));
                Assert.True(await BlobExistsAsync(name.Replace(".main.webp", ".thumb.webp")));
            }
        }
    }

    [Fact]
    public async Task An_upload_in_flight_holds_back_Execute_and_the_stale_plan_is_refused()
    {
        var race = await SeedRaceAsync();
        var gate = new BlobGate();
        await using var host = ApiHost(gate);
        var old = await ClientAsync(host, race.Old.Id);
        var @new = await ClientAsync(host, race.New.Id);
        var member = await ClientAsync(host, race.Member.Id);
        await using var db = NewContext();
        var dry = await RaceService(db).DryRunAsync(race.Old.Code, race.New.Code);

        gate.Arm();
        var upload = UploadImageAsync(old, race.ItemPlain);
        await gate.Reached;
        var execute = RaceService(db).ExecuteAsync(race.Old.Code, race.New.Code, "consent", dry.PlanHash!);
        await AssertStillWaitingAsync(execute);

        // Recorded and waiting: nothing new starts for either account, others are not touched.
        Assert.Equal(HttpStatusCode.Locked, (await RenameAsync(old, race.ItemWithImage)).StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await @new.PostAsJsonAsync("/api/v1/collections", new { name = "during" })).StatusCode);
        Assert.True((await RenameAsync(member, race.MemberItem)).IsSuccessStatusCode);
        Assert.Equal(race.Old.Id, await OwnerOfAsync(race.ItemPlain));

        gate.Release();
        Assert.Equal(HttpStatusCode.Created, (await upload).StatusCode);
        var report = await execute;
        Assert.Equal(TransferOutcome.Aborted, report.Outcome);
        Assert.Equal(race.Old.Id, await OwnerOfAsync(race.ItemPlain));
        await AssertImagesReadableAsync(race.Old.Id, race.New.Id);
        Assert.True((await RenameAsync(old, race.ItemWithImage)).IsSuccessStatusCode);

        // A fresh dry run includes the photo that just arrived, and it moves with its link.
        await ExecutedAsync(race);
        Assert.Equal(race.New.Id, await OwnerOfAsync(race.ItemPlain));
        await AssertImagesReadableAsync(race.Old.Id, race.New.Id);
    }

    [Fact]
    public async Task An_upload_in_flight_holds_back_Rollback_which_then_refuses()
    {
        var race = await SeedRaceAsync();
        var transferId = await ExecutedAsync(race);
        var gate = new BlobGate();
        await using var host = ApiHost(gate);
        var @new = await ClientAsync(host, race.New.Id);
        await using var db = NewContext();

        gate.Arm();
        var upload = UploadImageAsync(@new, race.ItemPlain);
        await gate.Reached;
        var rollback = RaceService(db).RollbackAsync(transferId, "undo");
        await AssertStillWaitingAsync(rollback);
        // A change arriving while the rollback waits for its turn does not slip in ahead of it.
        Assert.Equal(HttpStatusCode.Locked, (await RenameAsync(@new, race.ItemWithImage)).StatusCode);

        gate.Release();
        Assert.Equal(HttpStatusCode.Created, (await upload).StatusCode);
        var report = await rollback;
        Assert.Equal(TransferOutcome.Aborted, report.Outcome);
        Assert.Contains("rollbackBlockedByLaterChanges", report.Aborts);
        Assert.Equal(race.New.Id, await OwnerOfAsync(race.ItemPlain));
        await AssertImagesReadableAsync(race.Old.Id, race.New.Id);
        Assert.True((await RenameAsync(@new, race.ItemWithImage)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task While_Rollback_works_both_accounts_are_refused_and_a_members_write_waits_for_it()
    {
        var race = await SeedRaceAsync();
        var transferId = await ExecutedAsync(race);
        await using var host = ApiHost(new BlobGate());
        var old = await ClientAsync(host, race.Old.Id);
        var @new = await ClientAsync(host, race.New.Id);
        var member = await ClientAsync(host, race.Member.Id);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var db = NewContext();

        var rollback = RaceService(db, rollbackChecked: async () =>
        {
            reached.SetResult();
            await release.Task;
        }).RollbackAsync(transferId, "undo");
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(HttpStatusCode.Locked, (await RenameAsync(@new, race.ItemPlain)).StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await UploadImageAsync(@new, race.ItemPlain)).StatusCode);
        Assert.Equal(HttpStatusCode.Locked, (await @new.PutAsync($"/api/v1/collections/{race.Collection}/items/{race.ItemPlain}", null)).StatusCode);
        // The earlier account is restricted anyway; this path the restriction allows, so only the transfer protection refuses it.
        Assert.Equal(HttpStatusCode.Locked, (await old.PutAsJsonAsync("/api/v1/users/me/collection-lock", new { password = Password })).StatusCode);
        await using (var other = NewContext())
        {
            Assert.Null(await new AccountTransferGuard(other).TryBeginWriteAsync(race.Old.Id));   // the admin deletion path
        }

        Assert.True(await InProgressAsync(race.New.Id));
        // Another member of the handed-over Collection is not refused, but cannot change it in the middle of the rollback.
        var memberAdd = member.PutAsync($"/api/v1/collections/{race.Collection}/items/{race.MemberItem}", null);
        await AssertStillWaitingAsync(memberAdd);

        release.SetResult();
        Assert.Equal(TransferOutcome.RolledBack, (await rollback).Outcome);
        Assert.True((await memberAdd).IsSuccessStatusCode);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM collections.CollectionItems WHERE CollectionId = @p0 AND ItemId = @p1", race.Collection, race.MemberItem));

        Assert.Equal(HttpStatusCode.Created, (await UploadImageAsync(old, race.ItemPlain)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RenameAsync(@new, race.ItemPlain)).StatusCode);
        await AssertImagesReadableAsync(race.Old.Id, race.New.Id);
        Assert.False(await InProgressAsync(race.New.Id));
        await ExecutedAsync(race);   // and it can be run again
    }

    /// <summary>A request body that stops half way, like a slow phone upload.</summary>
    private sealed class StalledContent(byte[] bytes, Task release) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
        {
            await stream.WriteAsync(bytes.AsMemory(0, 10));
            await stream.FlushAsync();
            await release;
            await stream.WriteAsync(bytes.AsMemory(10));
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task A_request_that_finishes_arriving_after_the_ownership_changed_writes_nothing()
    {
        var race = await SeedRaceAsync();
        var transferId = await ExecutedAsync(race);
        await using var host = ApiHost(new BlobGate());
        var @new = await ClientAsync(host, race.New.Id);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var db = NewContext();

        var upload = UploadImageAsync(@new, race.ItemPlain, new StalledContent(Png, release.Task));
        await AssertStillWaitingAsync(upload);
        Assert.Equal(TransferOutcome.RolledBack, (await RaceService(db).RollbackAsync(transferId, "undo")).Outcome);
        release.SetResult();

        Assert.Equal(HttpStatusCode.NotFound, (await upload).StatusCode);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT_BIG(*) AS Value FROM images.ItemImages WHERE ItemId = @p0", race.ItemPlain));
        Assert.DoesNotContain(await BlobNamesAsync(race.New.Id), name => name.StartsWith($"items/{race.New.Id}/{race.ItemPlain}/", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_image_row_is_not_written_once_the_owner_or_transfer_state_changed_and_only_its_own_blobs_are_removed(bool ownerChanges)
    {
        var race = await SeedRaceAsync();
        var gate = new BlobGate();
        var before = await BlobNamesAsync(race.Old.Id);
        await using var db = NewContext();
        // Without the request filter (as on an API revision that does not take the lock): the check inside the write transaction is what is left.
        var store = new ItemImageStore(db, TestBlobContainerClientFactory.Service, GatedContainer(gate), TestBlobContainerClientFactory.CreateUserDelegationKeyCache(), NullLogger<ItemImageStore>.Instance);
        var normalized = ItemImageNormalizer.Normalize(Png);

        gate.Arm();
        var upload = store.UploadAsync(race.Old.Id, race.ItemWithImage, normalized, DateTimeOffset.UtcNow);
        await gate.Reached;
        if (ownerChanges)
        {
            await ExecAsync("UPDATE items.Items SET UserId = {0} WHERE Id = {1}", race.New.Id, race.ItemWithImage);
        }
        else
        {
            _db.AccountContentTransfers.Add(new AccountContentTransfer(race.Old.Id, race.Old.Code, race.New.Id, race.New.Code, "test", _clock.Now, _clock.Now.AddMinutes(30)));
            await _db.SaveChangesAsync();
            _db.ChangeTracker.Clear();
        }

        gate.Release();
        await Assert.ThrowsAsync<ItemNotFoundException>(() => upload);

        Assert.Equal(before, await BlobNamesAsync(race.Old.Id));
        Assert.Equal(race.Image.Main, await IdsAsync("BlobName", "images.ItemImages", "ItemId = @p0", race.ItemWithImage));
        await ExecAsync("UPDATE items.Items SET UserId = {0} WHERE Id = {1}", race.Old.Id, race.ItemWithImage);
    }

    [Fact]
    public async Task A_members_change_not_yet_committed_when_Rollback_starts_is_waited_for_and_refuses_it()
    {
        var race = await SeedRaceAsync();
        var transferId = await ExecutedAsync(race);
        await using var memberDb = NewContext();
        await using var db = NewContext();
        await using var memberTransaction = await memberDb.Database.BeginTransactionAsync();
        await memberDb.Database.ExecuteSqlRawAsync(
            "UPDATE collections.CollectionItems SET AddedAtUtc = DATEADD(SECOND, 1, AddedAtUtc) WHERE CollectionId = {0} AND ItemId = {1}", race.Collection, race.ItemPlain);

        var rollback = RaceService(db).RollbackAsync(transferId, "undo");
        await AssertStillWaitingAsync(rollback);
        await memberTransaction.CommitAsync();

        var report = await rollback;
        Assert.Equal(TransferOutcome.Aborted, report.Outcome);
        Assert.Contains("rollbackBlockedByLaterChanges", report.Aborts);
        Assert.Equal(race.New.Id, await OwnerOfAsync(race.ItemPlain));
    }

    [Fact]
    public async Task A_run_that_gives_up_or_fails_leaves_no_protection_behind()
    {
        var race = await SeedRaceAsync();
        var gate = new BlobGate();
        await using var host = ApiHost(gate);
        var old = await ClientAsync(host, race.Old.Id);
        var @new = await ClientAsync(host, race.New.Id);
        await using var db = NewContext();
        var dry = await RaceService(db).DryRunAsync(race.Old.Code, race.New.Code);

        // A request that does not finish within the limit: Execute stops, nothing moved.
        gate.Arm();
        var upload = UploadImageAsync(old, race.ItemPlain);
        await gate.Reached;
        var gaveUp = await RaceService(db, TimeSpan.FromSeconds(2)).ExecuteAsync(race.Old.Code, race.New.Code, "consent", dry.PlanHash!);
        Assert.Contains("accountWritesStillInFlight", gaveUp.Aborts);
        Assert.Equal(race.Old.Id, await OwnerOfAsync(race.ItemPlain));
        gate.Release();
        Assert.Equal(HttpStatusCode.Created, (await upload).StatusCode);

        // A failing copy.
        dry = await RaceService(db).DryRunAsync(race.Old.Code, race.New.Code);
        var store = NewStore();
        store.BeforeCopy = _ => throw new IOException("copy failed");
        Assert.Equal(TransferOutcome.Failed, (await RaceService(db, store: store).ExecuteAsync(race.Old.Code, race.New.Code, "consent", dry.PlanHash!)).Outcome);
        Assert.True((await RenameAsync(old, race.ItemPlain)).IsSuccessStatusCode);
        Assert.True((await @new.PostAsJsonAsync("/api/v1/collections", new { name = "after failure" })).IsSuccessStatusCode);
    }

    [Fact]
    public async Task A_dead_operator_session_frees_the_locks_and_Recover_ends_a_crashed_run()
    {
        var race = await SeedRaceAsync();
        await using var host = ApiHost(new BlobGate());
        var old = await ClientAsync(host, race.Old.Id);
        var transfer = new AccountContentTransfer(race.Old.Id, race.Old.Code, race.New.Id, race.New.Code, "crashed", _clock.Now.AddHours(-2), _clock.Now.AddHours(-1));
        _db.AccountContentTransfers.Add(transfer);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        await using var operatorDb = new JupleDbContext(new DbContextOptionsBuilder<JupleDbContext>().UseSqlServer(_connectionString + ";Pooling=false").Options);
        var held = await AccountWriteLease.TryAcquireAsync(operatorDb, [race.Old.Id, race.New.Id], exclusive: true, TimeSpan.FromSeconds(5));
        Assert.NotNull(held);
        await using var db = NewContext();

        // Lease expired but the process is alive (it holds the locks): not recovered under its feet.
        Assert.Contains("transferStillRunning", (await RaceService(db, TimeSpan.FromSeconds(2)).RecoverAsync(transfer.Id)).Aborts);
        Assert.Equal(HttpStatusCode.Locked, (await RenameAsync(old, race.ItemPlain)).StatusCode);

        // The process dies: the database drops its locks by itself. The Running record still protects the half-done run...
        await operatorDb.Database.GetDbConnection().CloseAsync();
        Assert.Equal(HttpStatusCode.Locked, (await RenameAsync(old, race.ItemPlain)).StatusCode);
        // ...until recovery ends it.
        Assert.Equal(TransferOutcome.Recovered, (await RaceService(db).RecoverAsync(transfer.Id)).Outcome);
        Assert.True((await RenameAsync(old, race.ItemPlain)).IsSuccessStatusCode);
        Assert.False(await InProgressAsync(race.New.Id));
    }
}
