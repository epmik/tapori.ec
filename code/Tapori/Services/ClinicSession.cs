using Raven.Client.Documents;
using Raven.Client.Documents.Session;
using Raven.Client.Exceptions;
using Tapori.Domain;

namespace Tapori.Services;

public interface IClinicSession
{
    Task<T?> Get<T>(Guid id) where T : Entity;
    Task<T[]> All<T>() where T : Entity;
    Task Add<T>(T record) where T : Entity;
    void Remove(Entity record);
    Task Save(bool structural = true);
}

public sealed class ClinicSession(IDocumentStore store) : IClinicSession, IDisposable
{
    private const string RevisionId = "tapori/clinic-revision";
    private readonly IAsyncDocumentSession session = store.OpenAsyncSession(new Raven.Client.Documents.Session.SessionOptions
    {
        OptimisticConcurrencyMode = OptimisticConcurrencyMode.Writes
    });
    private readonly Dictionary<Type, Array> collections = [];
    private ClinicRevision? revision;

    private static string Prefix<T>() => $"tapori/{typeof(T).Name.ToLowerInvariant()}/";

    // Read the revision before checking availability or uniqueness. Every structural
    // write updates it in the same batch, including inserts with different IDs.
    private async Task Begin()
    {
        if (revision is not null)
            return;
        revision = await session.LoadAsync<ClinicRevision>(RevisionId);
        if (revision is null)
        {
            revision = new ClinicRevision();
            await session.StoreAsync(revision, RevisionId);
        }
    }

    public async Task<T?> Get<T>(Guid id) where T : Entity
    {
        await Begin();
        return await session.LoadAsync<T>($"{Prefix<T>()}{id:N}");
    }

    public async Task<T[]> All<T>() where T : Entity
    {
        await Begin();
        if (!collections.TryGetValue(typeof(T), out var records))
        {
            records = (await session.Advanced.LoadStartingWithAsync<T>(Prefix<T>(), pageSize: int.MaxValue)).ToArray();
            collections.Add(typeof(T), records);
        }
        return (T[])records;
    }

    public async Task Add<T>(T record) where T : Entity
    {
        await Begin();
        await session.StoreAsync(record, $"{Prefix<T>()}{record.Uid:N}");
    }

    public void Remove(Entity record) => session.Delete(record);

    public async Task Save(bool structural = true)
    {
        await Begin();
        if (structural)
            revision!.Revision = Guid.NewGuid();
        try
        {
            await session.SaveChangesAsync();
        }
        catch (ConcurrencyException)
        {
            throw new RuleViolation("changed");
        }
    }

    public void Dispose() => session.Dispose();

    private sealed class ClinicRevision
    {
        public Guid Revision { get; set; }
    }
}

public static class Records
{
    public static async Task<T> Require<T>(this IClinicSession db, Guid id, Guid? version = null) where T : Entity
    {
        var item = await db.Get<T>(id);
        if (item is null || (version.HasValue && item.Version != version))
            throw new RuleViolation("changed");
        return item;
    }

}
