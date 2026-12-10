namespace LogicPOS.Core.BackOffice;

/// <summary>
/// One load per article for the lifetime of an open listing. Null is the placeholder.
/// </summary>
public sealed class ListingImageCache<T> where T : class
{
    private readonly Dictionary<Guid, Task<T?>> _loads = new();

    public Task<T?> GetOrLoadAsync(Guid articleId, Func<Guid, Task<T?>> load)
    {
        if (_loads.TryGetValue(articleId, out var pending))
        {
            return pending;
        }

        var task = LoadOnceAsync(articleId, load);
        _loads[articleId] = task;
        return task;
    }

    public void Clear() => _loads.Clear();

    private static async Task<T?> LoadOnceAsync(Guid articleId, Func<Guid, Task<T?>> load)
    {
        try
        {
            return await load(articleId).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }
}
