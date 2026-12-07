using MioRicettario.Core.Models;
using MioRicettario.Core.Sync;
using Xunit;

namespace MioRicettario.Core.Tests;

public class SyncEngineTests
{
    private sealed class FakeLocal : ISyncLocalStore
    {
        public Dictionary<Guid, Recipe> Items { get; } = [];
        public Task<IReadOnlyList<Recipe>> GetAllIncludingDeletedAsync() => Task.FromResult<IReadOnlyList<Recipe>>(Items.Values.Select(r => r.Clone()).ToList());
        public Task SaveFromRemoteAsync(Recipe recipe) { Items[recipe.Id] = recipe; return Task.CompletedTask; }
        public Task SetRemoteIdAsync(Guid recipeId, string remoteId) { Items[recipeId].RemoteId = remoteId; return Task.CompletedTask; }
    }

    private sealed class FakeRemote : ISyncRemote
    {
        public Dictionary<string, Recipe> Files { get; } = [];
        private int _next;
        public Task<IReadOnlyList<RemoteRecipeInfo>> ListAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<RemoteRecipeInfo>>(Files.Select(f => new RemoteRecipeInfo(f.Key, f.Value.Id, f.Value.UpdatedAtUtc)).ToList());
        public Task<Recipe> DownloadAsync(string remoteId, CancellationToken ct) => Task.FromResult(Files[remoteId].Clone());
        public Task<string> UploadAsync(Recipe recipe, string? remoteId, CancellationToken ct)
        {
            var id = remoteId ?? $"f{++_next}";
            Files[id] = recipe.Clone();
            return Task.FromResult(id);
        }
    }

    [Fact]
    public async Task NewestVersionWins_InBothDirections()
    {
        var local = new FakeLocal();
        var remote = new FakeRemote();
        var t0 = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        var onlyLocal = new Recipe { Title = "Solo locale", UpdatedAtUtc = t0 };
        var onlyRemote = new Recipe { Title = "Solo remota", UpdatedAtUtc = t0 };
        var localNewer = new Recipe { Title = "Locale nuova", UpdatedAtUtc = t0.AddHours(1) };
        var remoteNewer = new Recipe { Title = "Remota vecchia", UpdatedAtUtc = t0 };

        local.Items[onlyLocal.Id] = onlyLocal;
        local.Items[localNewer.Id] = localNewer;
        local.Items[remoteNewer.Id] = remoteNewer;

        remote.Files["a"] = onlyRemote;
        var oldCopy = localNewer.Clone(); oldCopy.Title = "Locale vecchia"; oldCopy.UpdatedAtUtc = t0;
        remote.Files["b"] = oldCopy;
        var newCopy = remoteNewer.Clone(); newCopy.Title = "Remota nuova"; newCopy.UpdatedAtUtc = t0.AddHours(2);
        remote.Files["c"] = newCopy;

        var report = await new SyncEngine(local, remote).SyncAsync();

        Assert.Empty(report.Errors);
        Assert.Equal(2, report.Uploaded);    // solo locale + locale più nuova
        Assert.Equal(2, report.Downloaded);  // solo remota + remota più nuova
        Assert.Equal("Locale nuova", remote.Files["b"].Title);
        Assert.Equal("Remota nuova", local.Items[remoteNewer.Id].Title);
        Assert.True(local.Items.ContainsKey(onlyRemote.Id));
        Assert.Equal(4, remote.Files.Count);

        var second = await new SyncEngine(local, remote).SyncAsync();
        Assert.Equal(0, second.Uploaded + second.Downloaded);
    }

    [Fact]
    public async Task Deletion_IsPropagated()
    {
        var local = new FakeLocal();
        var remote = new FakeRemote();
        var r = new Recipe { Title = "Da eliminare", UpdatedAtUtc = DateTime.UtcNow.AddDays(-1) };
        remote.Files["x"] = r.Clone();

        var deleted = r.Clone();
        deleted.IsDeleted = true;
        deleted.Touch();
        local.Items[r.Id] = deleted;

        await new SyncEngine(local, remote).SyncAsync();
        Assert.True(remote.Files["x"].IsDeleted);
    }
}
