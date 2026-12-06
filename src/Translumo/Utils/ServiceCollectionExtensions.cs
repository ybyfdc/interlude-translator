using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Translumo.Configuration;
using Translumo.HotKeys;
using Translumo.OCR.Configuration;
using Translumo.Translation.Configuration;
using Translumo.TTS;

namespace Translumo.Utils
{
    public static class ServiceCollectionExtensions
    {
        public static void AddConfigurationStorage(this ServiceCollection serviceCollection)
        {
            serviceCollection.AddSingleton<ConfigurationStorage>(sc =>
            {
                var confStorage = new ConfigurationStorage(sc, sc.GetRequiredService<ILogger<ConfigurationStorage>>());
                confStorage.RegisterConfiguration<ChatWindowConfiguration>();
                confStorage.RegisterConfiguration<OcrGeneralConfiguration>();
                confStorage.RegisterConfiguration<TranslationConfiguration>();
                confStorage.RegisterConfiguration<TtsConfiguration>();
                confStorage.RegisterConfiguration<SystemConfiguration>();
                confStorage.RegisterConfiguration<HotKeysConfiguration>();

                return confStorage;
            });
        }
    }
}
