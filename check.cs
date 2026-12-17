#:project src
#:package Jellyfin.Controller@12.4.0
#:property PublishAot=false
#:property AssemblyName=MediaBrowser.Providers
using System.Reflection;
using Jellyfin.Plugin.OriginalTitle;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using MediaBrowser.Providers.Plugins.Tmdb;

var failures = 0;
void Check(bool ok, string what)
{
    if (!ok)
    {
        failures++;
        Console.WriteLine($"FAIL: {what}");
    }
}

foreach (var (title, latin) in new[]
{
    ("The Dark Knight", true), ("El laberinto del fauno", true), ("Le Fabuleux Destin d'Amélie Poulain", true),
    ("Mùa hè chiều thẳng đứng", true), ("Kış Uykusu", true), ("Ølstykke Æon Œdipe", true), ("1917", true), ("", true),
    ("千と千尋の神隠し", false), ("기생충", false), ("Сталкер", false), ("Shall we ダンス?", false),
    ("Ζορμπάς", false), ("दंगल", false), ("𠀋𡈽", false),
})
{
    Check(Title.IsLatin(title) == latin, $"IsLatin(\"{title}\") should be {latin}");
}

var tmdb = DispatchProxy.Create<IProviderManager, FakeTmdb>();
var fake = (FakeTmdb)(object)tmdb;
var services = new Services();
var provider = new OriginalTitleProvider(tmdb, services);

async Task Expect(string what, BaseItem item, string expectedName, ItemUpdateType expectedResult, int expectedCalls, params RemoteSearchResult[] answers)
{
    fake.Answers = new(answers);
    fake.Queries.Clear();
    var result = item switch
    {
        Movie movie => await provider.FetchAsync(movie, null!, CancellationToken.None),
        Series series => await provider.FetchAsync(series, null!, CancellationToken.None),
        BoxSet collection => await provider.FetchAsync(collection, null!, CancellationToken.None),
        _ => throw new ArgumentException(what),
    };
    Check(
        item.Name == expectedName && result == expectedResult && fake.Queries.Count == expectedCalls,
        $"{what}: got (\"{item.Name}\", {result}, {fake.Queries.Count} call(s)), expected (\"{expectedName}\", {expectedResult}, {expectedCalls})");
}

static T Item<T>(string name, string? original, string? tmdbId = null)
    where T : BaseItem, new()
{
    var item = new T { Name = name, OriginalTitle = original };
    if (tmdbId is not null)
    {
        item.SetProviderId(MetadataProvider.Tmdb, tmdbId);
    }

    return item;
}

static RemoteSearchResult En(string name, string tmdbId)
{
    var result = new RemoteSearchResult { Name = name };
    result.SetProviderId(MetadataProvider.Tmdb, tmdbId);
    return result;
}

Check(provider is IHasItemChangeMonitor monitor && monitor.HasChanged(Item<Movie>("Le Voyage de Chihiro", "千と千尋の神隠し", "129"), null!), "runs on incremental refreshes");

await Expect("latin original", Item<Movie>("The Dark Knight : Le Chevalier noir", " The Dark Knight ", "155"), "The Dark Knight", ItemUpdateType.MetadataDownload, 0);
await Expect("already original", Item<Movie>("The Dark Knight", "The Dark Knight", "155"), "The Dark Knight", ItemUpdateType.None, 0);
await Expect("no original title", Item<Movie>("Titre local", null, "1"), "Titre local", ItemUpdateType.None, 0);

var lockedName = Item<Movie>("Le Labyrinthe de Pan", "El laberinto del fauno", "1417");
lockedName.LockedFields = [MetadataField.Name];
await Expect("locked name", lockedName, "Le Labyrinthe de Pan", ItemUpdateType.None, 0);

var lockedItem = Item<Movie>("Le Labyrinthe de Pan", "El laberinto del fauno", "1417");
lockedItem.IsLocked = true;
await Expect("locked item", lockedItem, "Le Labyrinthe de Pan", ItemUpdateType.None, 0);

await Expect("non-latin → english", Item<Movie>("Le Voyage de Chihiro", "千と千尋の神隠し", "129"), "Spirited Away", ItemUpdateType.MetadataDownload, 1, En("Spirited Away", "129"));
var query = fake.Queries.Single();
Check(
    query.Provider == "TheMovieDb" && query.Language == "en" && query.IncludeDisabled && query.Ids.Count == 1 && query.Ids.GetValueOrDefault("Tmdb") == "129",
    $"english lookup query: {query.Provider} {query.Language} {query.IncludeDisabled} [{string.Join(", ", query.Ids)}]");

await Expect("series", Item<Series>("L'Attaque des Titans", "進撃の巨人", "1429"), "Attack on Titan", ItemUpdateType.MetadataDownload, 1, En("Attack on Titan", "1429"));
await Expect("no tmdb id", Item<Movie>("Le Voyage de Chihiro", "千と千尋の神隠し"), "Le Voyage de Chihiro", ItemUpdateType.None, 0);
await Expect("no english translation", Item<Movie>("Le Voyage de Chihiro", "千と千尋の神隠し", "129"), "Le Voyage de Chihiro", ItemUpdateType.None, 1, En("千と千尋の神隠し", "129"));
await Expect("foreign id ignored", Item<Movie>("Le Voyage de Chihiro", "千と千尋の神隠し", "129"), "Le Voyage de Chihiro", ItemUpdateType.None, 1, En("Spirited Away 2", "999"));
await Expect("tmdb down", Item<Movie>("Le Voyage de Chihiro", "千と千尋の神隠し", "129"), "Le Voyage de Chihiro", ItemUpdateType.None, 1);

var client = new TmdbClientManager();
client.Languages["119"] = ["en", "en", "en"];
client.Languages["52888"] = ["fr", "fr"];
client.Languages["619537"] = ["en", "ko", "ko"];
client.Languages["23026"] = ["ja"];
client.Languages["1"] = [];
services.Client = client;

await Expect("collection in english", Item<BoxSet>("Le Seigneur des anneaux - Saga", null, "119"), "The Lord of the Rings Collection", ItemUpdateType.MetadataDownload, 1, En("The Lord of the Rings Collection", "119"));
query = fake.Queries.Single();
Check(query.Provider == "TheMovieDb" && query.Language == "en" && query.Ids.GetValueOrDefault("Tmdb") == "119", $"collection lookup query: {query.Provider} {query.Language} [{string.Join(", ", query.Ids)}]");
Check(client.Requests.SequenceEqual(["119:en"]), $"collection client requests: {string.Join(", ", client.Requests)}");

await Expect("collection in french", Item<BoxSet>("Les Visiteurs - Saga", null, "52888"), "Les Visiteurs - Saga", ItemUpdateType.None, 1, En("Les Visiteurs - Saga", "52888"));
Check(fake.Queries.Single().Language == "fr", $"french collection lookup language: {fake.Queries.Single().Language}");

await Expect("collection majority language, non-latin → english", Item<BoxSet>("Dernier train pour Busan - Saga", null, "619537"), "Train to Busan Collection", ItemUpdateType.MetadataDownload, 2, En("부산행 시리즈", "619537"), En("Train to Busan Collection", "619537"));
Check(fake.Queries.Select(q => q.Language).SequenceEqual(["ko", "en"]), $"busan lookup languages: {string.Join(", ", fake.Queries.Select(q => q.Language))}");

await Expect("collection without english translation", Item<BoxSet>("Ghost in the Shell - Saga", null, "23026"), "Ghost in the Shell - Saga", ItemUpdateType.None, 2, En("GHOST IN THE SHELL シリーズ", "23026"), En("GHOST IN THE SHELL シリーズ", "23026"));
await Expect("collection without parts", Item<BoxSet>("Collection vide", null, "1"), "Collection vide", ItemUpdateType.None, 0);
await Expect("collection unknown to tmdb", Item<BoxSet>("Collection inconnue", null, "2"), "Collection inconnue", ItemUpdateType.None, 0);
await Expect("collection without tmdb id", Item<BoxSet>("Marvel Universe", null), "Marvel Universe", ItemUpdateType.None, 0);

var lockedCollection = Item<BoxSet>("Le Seigneur des anneaux - Saga", null, "119");
lockedCollection.LockedFields = [MetadataField.Name];
await Expect("locked collection", lockedCollection, "Le Seigneur des anneaux - Saga", ItemUpdateType.None, 1, En("The Lord of the Rings Collection", "119"));

client.Fail = true;
await Expect("tmdb client error", Item<BoxSet>("Le Seigneur des anneaux - Saga", null, "119"), "Le Seigneur des anneaux - Saga", ItemUpdateType.None, 0);

services.Client = null;
await Expect("no tmdb client", Item<BoxSet>("Le Seigneur des anneaux - Saga", null, "119"), "Le Seigneur des anneaux - Saga", ItemUpdateType.None, 0);

Console.WriteLine(failures == 0 ? "OK" : $"{failures} failure(s)");
return failures == 0 ? 0 : 1;

public record Query(string? Provider, string? Language, bool IncludeDisabled, Dictionary<string, string> Ids)
{
    public static Query From<T>(RemoteSearchQuery<T> query)
        where T : ItemLookupInfo
        => new(query.SearchProviderName, query.SearchInfo.MetadataLanguage, query.IncludeDisabledProviders, new(query.SearchInfo.ProviderIds));
}

public class FakeTmdb : DispatchProxy
{
    public Queue<RemoteSearchResult> Answers { get; set; } = [];

    public List<Query> Queries { get; } = [];

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name != nameof(IProviderManager.GetRemoteSearchResults))
        {
            throw new NotSupportedException(targetMethod?.Name);
        }

        Queries.Add(args![0] switch
        {
            RemoteSearchQuery<MovieInfo> movie => Query.From(movie),
            RemoteSearchQuery<SeriesInfo> series => Query.From(series),
            RemoteSearchQuery<BoxSetInfo> collection => Query.From(collection),
            var other => throw new NotSupportedException(other?.GetType().Name),
        });
        return Task.FromResult<IEnumerable<RemoteSearchResult>>(Answers.TryDequeue(out var answer) ? [answer] : []);
    }
}

public class Services : IServiceProvider
{
    public object? Client { get; set; }

    public object? GetService(Type serviceType) => serviceType.IsInstanceOfType(Client) ? Client : null;
}

namespace MediaBrowser.Providers.Plugins.Tmdb
{
    public record Part(string? OriginalLanguage);

    public record Collection(List<Part> Parts);

    public class TmdbClientManager
    {
        public Dictionary<string, string[]> Languages { get; } = [];

        public List<string> Requests { get; } = [];

        public bool Fail { get; set; }

        public Task<Collection?> GetCollectionAsync(int tmdbId, string? language, string? imageLanguages, string? countryCode, CancellationToken cancellationToken)
        {
            Requests.Add($"{tmdbId}:{language}");
            return Fail
                ? Task.FromException<Collection?>(new HttpRequestException("tmdb down"))
                : Task.FromResult(Languages.TryGetValue($"{tmdbId}", out var languages) ? new Collection([.. languages.Select(l => new Part(l))]) : null);
        }
    }
}
