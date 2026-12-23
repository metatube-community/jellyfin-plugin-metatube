using Jellyfin.Plugin.MetaTube.Extensions;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
#if __EMBY__
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Logging;

#else
using Microsoft.Extensions.Logging;
#endif

namespace Jellyfin.Plugin.MetaTube.Providers;

public class MovieImageProvider : BaseProvider, IRemoteImageProvider, IHasOrder
{
#if __EMBY__
    public MovieImageProvider(ILogManager logManager) : base(logManager.CreateLogger<MovieImageProvider>())
#else
    public MovieImageProvider(ILogger<MovieImageProvider> logger) : base(logger)
#endif
    {
    }

#if __EMBY__
    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, LibraryOptions libraryOptions,
        CancellationToken cancellationToken)
#else
    public async Task<IEnumerable<RemoteImageInfo>> GetImages(BaseItem item, CancellationToken cancellationToken)
#endif
    {
        var pid = item.GetPid(Plugin.ProviderId);
        Metadata.MovieInfo m = null;

        if (!string.IsNullOrWhiteSpace(pid.Id) && !string.IsNullOrWhiteSpace(pid.Provider))
        {
            try
            {
                m = await ApiClient.GetMovieInfoAsync(pid.Provider, pid.Id, cancellationToken);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                Logger.Warn("Get movie info failed for {0}: {1}; falling back to search by name",
                    pid.ToString(), e.Message);
            }
        }

        if (m is null)
        {
            Logger.Info("Search for movie: {0}", item.Name);
            var searchResults = await ApiClient.SearchMovieAsync(item.Name, string.Empty, cancellationToken);

            if (Configuration.EnableMovieProviderFilter)
            {
                if (Configuration.GetMovieProviderFilter() is { } filter && filter.Any())
                {
                    // Filter out mismatched results.
                    searchResults.RemoveAll(x => !filter.Contains(x.Provider, StringComparer.OrdinalIgnoreCase));
                    // Reorder results by stable sort.
                    searchResults = searchResults.OrderBy(
                        x => filter.FindIndex(s => s.Equals(x.Provider, StringComparison.OrdinalIgnoreCase))).ToList();
                }
                else
                {
                    Logger.Warn("Movie provider filter enabled but never used");
                }
            }

            var firstResult = searchResults.FirstOrDefault();
            if (firstResult is null)
                return Enumerable.Empty<RemoteImageInfo>();

            pid = new Jellyfin.Plugin.MetaTube.Helpers.ProviderId
            {
                Provider = firstResult.Provider,
                Id = Uri.EscapeDataString(firstResult.Id),
                Position = pid.Position
            };
            Logger.Info("Get movie info: {0}", pid.ToString());
            m = await ApiClient.GetMovieInfoAsync(pid.Provider, pid.Id, cancellationToken);
        }

        var images = new List<RemoteImageInfo>
        {
            new()
            {
                ProviderName = Name,
                Type = ImageType.Primary,
                Url = ApiClient.GetPrimaryImageApiUrl(m.Provider, m.Id, pid.Position ?? -1)
            },
            new()
            {
                ProviderName = Name,
                Type = ImageType.Thumb,
                Url = ApiClient.GetThumbImageApiUrl(m.Provider, m.Id)
            },
            new()
            {
                ProviderName = Name,
                Type = ImageType.Backdrop,
                Url = ApiClient.GetBackdropImageApiUrl(m.Provider, m.Id)
            }
        };

        foreach (var imageUrl in m.PreviewImages ?? Enumerable.Empty<string>())
        {
            images.Add(new RemoteImageInfo
            {
                ProviderName = Name,
                Type = ImageType.Primary,
                Url = ApiClient.GetPrimaryImageApiUrl(m.Provider, m.Id, imageUrl, pid.Position ?? -1)
            });

            images.Add(new RemoteImageInfo
            {
                ProviderName = Name,
                Type = ImageType.Thumb,
                Url = ApiClient.GetThumbImageApiUrl(m.Provider, m.Id, imageUrl)
            });

            images.Add(new RemoteImageInfo
            {
                ProviderName = Name,
                Type = ImageType.Backdrop,
                Url = ApiClient.GetBackdropImageApiUrl(m.Provider, m.Id, imageUrl)
            });
        }

        return images;
    }

    public bool Supports(BaseItem item)
    {
        return item is Movie;
    }

    public IEnumerable<ImageType> GetSupportedImages(BaseItem item)
    {
        return new List<ImageType>
        {
            ImageType.Primary,
            ImageType.Thumb,
            ImageType.Backdrop
        };
    }
}
