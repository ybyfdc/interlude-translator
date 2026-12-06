using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Translumo.Infrastructure.Language;
using Translumo.Translation.Configuration;

namespace Translumo.Translation.Llm
{
    /// <summary>使用 OpenAI 兼容接口的翻译器。</summary>
    public sealed class LlmTranslator : BaseTranslator<LlmContainer>, IBatchTranslator
    {
        private readonly LlmContainer _container = new(isPrimary: true);

        private string ApiKey => TranslationConfiguration.Translator == Translators.ChatGPT
            ? TranslationConfiguration.OpenAiApiKey : TranslationConfiguration.LlmApiKey;
        private string OpenAiModel => TranslationConfiguration.Translator == Translators.ChatGPT
            ? TranslationConfiguration.OpenAiModel : null;

        public LlmTranslator(TranslationConfiguration translationConfiguration, LanguageService languageService, ILogger logger)
            : base(translationConfiguration, languageService, logger)
        {
        }

        public override Task<string> TranslateTextAsync(string sourceText) =>
            TranslateTextAsync(sourceText, CancellationToken.None);

        public Task<string> TranslateTextAsync(string sourceText, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(sourceText)) return Task.FromResult(string.Empty);
            if (SourceLangDescriptor.Language == TargetLangDescriptor.Language) return Task.FromResult(sourceText);

            // A rejected key/model/empty response cannot be fixed by retrying the same request.
            // Report the first failure promptly so background users can correct the setting.
            return _container.Client.TranslateAsync(TranslationConfiguration.Translator, ApiKey,
                sourceText, SourceLangDescriptor.Language.ToString(), TargetLangDescriptor.Language.ToString(), cancellationToken, OpenAiModel);
        }

        public Task<IReadOnlyList<string>> TranslateLinesAsync(IReadOnlyList<string> sourceLines,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LlmProtocol.ValidateSourceLines(sourceLines);
            if (sourceLines.Count == 0) return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
            if (SourceLangDescriptor.Language == TargetLangDescriptor.Language)
            {
                var unchanged = new string[sourceLines.Count];
                for (var index = 0; index < unchanged.Length; index++) unchanged[index] = sourceLines[index];
                return Task.FromResult<IReadOnlyList<string>>(unchanged);
            }

            return _container.Client.TranslateLinesAsync(TranslationConfiguration.Translator, ApiKey,
                sourceLines, SourceLangDescriptor.Language.ToString(), TargetLangDescriptor.Language.ToString(), cancellationToken, OpenAiModel);
        }

        protected override Task<string> TranslateTextInternal(LlmContainer container, string sourceText) =>
            container.Client.TranslateAsync(TranslationConfiguration.Translator, ApiKey,
                sourceText, SourceLangDescriptor.Language.ToString(), TargetLangDescriptor.Language.ToString(), openAiModel: OpenAiModel);

        protected override IList<LlmContainer> CreateContainers(TranslationConfiguration configuration) =>
            new List<LlmContainer> { _container };
    }
}
