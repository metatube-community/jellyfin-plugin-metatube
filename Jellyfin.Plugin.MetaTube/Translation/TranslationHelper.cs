using System.Collections.Specialized;
using Jellyfin.Plugin.MetaTube.Configuration;
using Jellyfin.Plugin.MetaTube.Metadata;

namespace Jellyfin.Plugin.MetaTube.Translation;

public static class TranslationHelper
{
    private const string AutoLanguageCode = "auto";
    private const string JapaneseLanguageCode = "ja";

    private static readonly SemaphoreSlim Semaphore = new(1);

    private static readonly Dictionary<TranslationEngine, EngineOptions> Engines = new()
    {
        // Limit Baidu API request rate to 1 rps.
        [TranslationEngine.Baidu] = new EngineOptions(1000, c => new NameValueCollection
        {
            { "baidu-app-id", c.BaiduAppId },
            { "baidu-app-key", c.BaiduAppKey }
        }),
        // Limit Google API request rate to 10 rps.
        [TranslationEngine.Google] = new EngineOptions(100, c => new NameValueCollection
        {
            { "google-api-key", c.GoogleApiKey },
            { "google-api-url", c.GoogleApiUrl }
        }),
        [TranslationEngine.GoogleFree] = new EngineOptions(100, _ => new NameValueCollection()),
        [TranslationEngine.DeepL] = new EngineOptions(100, c => new NameValueCollection
        {
            { "deepl-api-key", c.DeepLApiKey },
            { "deepl-api-url", c.DeepLApiUrl }
        }),
        [TranslationEngine.OpenAi] = new EngineOptions(1000, c => new NameValueCollection
        {
            { "openai-api-key", c.OpenAiApiKey },
            { "openai-api-url", c.OpenAiApiUrl },
            { "openai-model", c.OpenAiModel }
        })
    };

    private static PluginConfiguration Configuration => Plugin.Instance.Configuration;

    private static async Task<string> TranslateAsync(string q, string from, string to, PluginConfiguration config,
        CancellationToken cancellationToken)
    {
        var engine = config.TranslationEngine;
        if (!Engines.TryGetValue(engine, out var options))
            throw new ArgumentException($"Invalid translation engine: {engine}");

        var nv = options.BuildParameters(config);

        await Semaphore.WaitAsync(cancellationToken);

        try
        {
            async Task<string> TranslateWithDelay()
            {
                await Task.Delay(options.MillisecondsDelay, cancellationToken);
                return (await ApiClient
                    .TranslateAsync(q, from, to, engine.ToString(), nv, cancellationToken)
                    .ConfigureAwait(false)).TranslatedText;
            }

            return await RetryAsync(TranslateWithDelay, 5, cancellationToken);
        }
        finally
        {
            Semaphore.Release();
        }
    }

    public static async Task TranslateAsync(MovieInfo m, string to, CancellationToken cancellationToken)
    {
        if (string.Equals(to, JapaneseLanguageCode, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"language not allowed: {to}");

        // Read the configuration once so the mode, engine and parameters stay consistent across fields.
        var config = Configuration;

        if (config.TranslationMode is TranslationMode.Title or TranslationMode.Both && !string.IsNullOrWhiteSpace(m.Title))
            m.Title = await TranslateAsync(m.Title, AutoLanguageCode, to, config, cancellationToken);

        if (config.TranslationMode is TranslationMode.Summary or TranslationMode.Both && !string.IsNullOrWhiteSpace(m.Summary))
            m.Summary = await TranslateAsync(m.Summary, AutoLanguageCode, to, config, cancellationToken);
    }

    private static async Task<T> RetryAsync<T>(Func<Task<T>> func, int maxAttempts,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await func();
            }
            catch when (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
            {
            }

            // Exponential backoff.
            await Task.Delay(TimeSpan.FromMilliseconds(500 * (1 << (attempt - 1))), cancellationToken);
        }
    }

    private sealed record EngineOptions(
        int MillisecondsDelay,
        Func<PluginConfiguration, NameValueCollection> BuildParameters);
}