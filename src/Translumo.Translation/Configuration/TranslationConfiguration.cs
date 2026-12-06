using Translumo.Infrastructure.Language;
using Translumo.Utils;

namespace Translumo.Translation.Configuration
{
    public class TranslationConfiguration : BindableBase
    {
        public const string DefaultOpenAiModel = "gpt-6-luna";

        public static TranslationConfiguration Default => new TranslationConfiguration()
        {
            TranslateFromLang = Languages.English,
            TranslateToLang = Languages.Chinese,
            Translator = Translators.Google,
            DeeplApiKey = string.Empty,
            YandexApiKey = string.Empty,
            LlmApiKey = string.Empty
        };

        public Languages TranslateFromLang
        {
            get => _translateFromLang;
            set
            {
                SetProperty(ref _translateFromLang, value);
            }
        }

        public Languages TranslateToLang
        {
            get => _translateToLang;
            set
            {
                SetProperty(ref _translateToLang, value);
            }
        }

        public Translators Translator
        {
            get => _translator;
            set
            {
                SetProperty(ref _translator, value);
            }
        }

        public string DeeplApiKey
        {
            get => _deeplApiKey;
            set
            {
                SetProperty(ref _deeplApiKey, value);
            }
        }

        public string YandexApiKey
        {
            get => _yandexApiKey;
            set
            {
                SetProperty(ref _yandexApiKey, value);
            }
        }

        public string LlmApiKey
        {
            get => _llmApiKey;
            set
            {
                SetProperty(ref _llmApiKey, value);
            }
        }

        public string OpenAiApiKey
        {
            get => _openAiApiKey;
            set => SetProperty(ref _openAiApiKey, value);
        }

        public string OpenAiModel
        {
            get => _openAiModel;
            set => SetProperty(ref _openAiModel, value);
        }


        private Languages _translateFromLang;
        private Languages _translateToLang;
        private Translators _translator;
        private string _deeplApiKey = string.Empty;
        private string _yandexApiKey = string.Empty;
        private string _llmApiKey = string.Empty;
        private string _openAiApiKey = string.Empty;
        private string _openAiModel = DefaultOpenAiModel;
    }
}
