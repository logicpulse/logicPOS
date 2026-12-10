using LogicPOS.Core.BackOffice;

namespace LogicPOS.Core.Tests.BackOffice;

public sealed class ListingImageCacheTests
{
    [Fact]
    public async Task Same_article_requested_twice_loads_once()
    {
        var cache = new ListingImageCache<string>();
        var articleId = Guid.NewGuid();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loads = 0;

        var first = cache.GetOrLoadAsync(articleId, async _ =>
        {
            Interlocked.Increment(ref loads);
            await release.Task;
            return "image";
        });
        var second = cache.GetOrLoadAsync(articleId, _ =>
        {
            Interlocked.Increment(ref loads);
            return Task.FromResult<string?>("other");
        });

        release.SetResult();

        Assert.Equal("image", await first);
        Assert.Equal("image", await second);
        Assert.Equal(1, loads);
    }

    [Fact]
    public async Task Different_articles_each_load_once()
    {
        var cache = new ListingImageCache<string>();
        var loads = 0;

        var first = await cache.GetOrLoadAsync(Guid.NewGuid(), Load);
        var second = await cache.GetOrLoadAsync(Guid.NewGuid(), Load);

        Assert.Equal("image", first);
        Assert.Equal("image", second);
        Assert.Equal(2, loads);

        Task<string?> Load(Guid _)
        {
            Interlocked.Increment(ref loads);
            return Task.FromResult<string?>("image");
        }
    }

    [Fact]
    public async Task Missing_image_stays_placeholder_without_throwing()
    {
        var cache = new ListingImageCache<string>();
        var articleId = Guid.NewGuid();
        var loads = 0;

        var missing = await cache.GetOrLoadAsync(articleId, _ =>
        {
            loads++;
            return Task.FromResult<string?>(null);
        });
        var again = await cache.GetOrLoadAsync(articleId, _ =>
        {
            loads++;
            return Task.FromResult<string?>("late");
        });

        Assert.Null(missing);
        Assert.Null(again);
        Assert.Equal(1, loads);

        var brokenId = Guid.NewGuid();
        var broken = await cache.GetOrLoadAsync(brokenId, _ => throw new InvalidOperationException("missing"));
        var brokenAgain = await cache.GetOrLoadAsync(brokenId, _ =>
        {
            loads++;
            return Task.FromResult<string?>("late");
        });

        Assert.Null(broken);
        Assert.Null(brokenAgain);
        Assert.Equal(1, loads);
    }
}
