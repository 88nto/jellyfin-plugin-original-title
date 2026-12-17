using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.OriginalTitle;

public class OriginalTitleProvider(IProviderManager providerManager, IServiceProvider services)
    : ICustomMetadataProvider<Movie>, ICustomMetadataProvider<Series>, ICustomMetadataProvider<BoxSet>, IHasItemChangeMonitor
{
    public string Name => "Original Title";

    public bool HasChanged(BaseItem item, IDirectoryService directoryService) => true;

    public Task<ItemUpdateType> FetchAsync(Movie item, MetadataRefreshOptions options, CancellationToken cancellationToken)
        => ApplyAsync<Movie, MovieInfo>(item, item.OriginalTitle, cancellationToken);

    public Task<ItemUpdateType> FetchAsync(Series item, MetadataRefreshOptions options, CancellationToken cancellationToken)
        => ApplyAsync<Series, SeriesInfo>(item, item.OriginalTitle, cancellationToken);

    public async Task<ItemUpdateType> FetchAsync(BoxSet item, MetadataRefreshOptions options, CancellationToken cancellationToken)
    {
        var language = await CollectionLanguageAsync(item, cancellationToken).ConfigureAwait(false);
        var original = language is null ? null : await TitleAsync<BoxSet, BoxSetInfo>(item, language, cancellationToken).ConfigureAwait(false);
        return await ApplyAsync<BoxSet, BoxSetInfo>(item, original, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ItemUpdateType> ApplyAsync<TItem, TInfo>(TItem item, string? original, CancellationToken cancellationToken)
        where TItem : BaseItem, new()
        where TInfo : ItemLookupInfo, new()
    {
        original = original?.Trim();
        if (string.IsNullOrEmpty(original) || item.IsLocked || item.LockedFields.Contains(MetadataField.Name))
        {
            return ItemUpdateType.None;
        }

        var title = Title.IsLatin(original) ? original : await TitleAsync<TItem, TInfo>(item, "en", cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(title) || !Title.IsLatin(title) || title == item.Name)
        {
            return ItemUpdateType.None;
        }

        item.Name = title;
        return ItemUpdateType.MetadataDownload;
    }

    private async Task<string?> TitleAsync<TItem, TInfo>(TItem item, string language, CancellationToken cancellationToken)
        where TItem : BaseItem, new()
        where TInfo : ItemLookupInfo, new()
    {
        var tmdbId = item.GetProviderId(MetadataProvider.Tmdb);
        if (string.IsNullOrEmpty(tmdbId))
        {
            return null;
        }

        var info = new TInfo { MetadataLanguage = language };
        info.SetProviderId(MetadataProvider.Tmdb, tmdbId);
        var results = await providerManager.GetRemoteSearchResults<TItem, TInfo>(
            new RemoteSearchQuery<TInfo> { SearchInfo = info, SearchProviderName = "TheMovieDb", IncludeDisabledProviders = true },
            cancellationToken).ConfigureAwait(false);

        return results.FirstOrDefault(r => r.GetProviderId(MetadataProvider.Tmdb) == tmdbId)?.Name?.Trim();
    }

    private async Task<string?> CollectionLanguageAsync(BoxSet item, CancellationToken cancellationToken)
    {
        if (!int.TryParse(item.GetProviderId(MetadataProvider.Tmdb), out var tmdbId)
            || Type.GetType("MediaBrowser.Providers.Plugins.Tmdb.TmdbClientManager, MediaBrowser.Providers") is not { } type
            || services.GetService(type) is not { } tmdb)
        {
            return null;
        }

        try
        {
            var collection = await ((dynamic)tmdb).GetCollectionAsync(tmdbId, "en", null, null, cancellationToken);
            IEnumerable<object> parts = collection?.Parts ?? Enumerable.Empty<object>();
            return parts.Select(p => (string?)((dynamic)p).OriginalLanguage).OfType<string>().GroupBy(l => l).MaxBy(g => g.Count())?.Key;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }
}
