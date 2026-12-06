using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using Translumo.Translation.Exceptions;

namespace Translumo.Translation.Llm
{
    internal sealed class LlmApiClient
    {
        private static readonly HttpClient SharedClient = new() { Timeout = TimeSpan.FromSeconds(60) };
        private readonly HttpClient _client;

        internal LlmApiClient() : this(SharedClient) { }
        internal LlmApiClient(HttpClient client) => _client = client;

        internal async Task<string> TranslateAsync(Translators engine, string apiKey, string sourceText,
            string sourceLanguage, string targetLanguage, CancellationToken cancellationToken = default,
            string openAiModel = null)
        {
            var body = await SendAsync(engine, apiKey, LlmProtocol.CreateRequest(engine, sourceText, sourceLanguage, targetLanguage, openAiModel),
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var translation = LlmProtocol.ParseTranslation(body);
            if (IsUntranslatedParagraph(sourceText, translation, sourceLanguage, targetLanguage))
                throw new TranslationException(string.Equals(sourceText.Trim(), translation.Trim(), StringComparison.Ordinal)
                    ? "翻译服务原样返回了较长中文段落，未完成目标语言翻译，请重试。"
                    : "翻译服务仍夹带未翻译的中文内容，请重试。");
            return translation;
        }

        internal async Task<IReadOnlyList<string>> TranslateLinesAsync(Translators engine, string apiKey,
            IReadOnlyList<string> sourceLines, string sourceLanguage, string targetLanguage,
            CancellationToken cancellationToken = default, string openAiModel = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LlmProtocol.ValidateSourceLines(sourceLines);
            if (sourceLines.Count == 0) return Array.Empty<string>();
            var expectedCount = sourceLines.Count;

            var request = LlmProtocol.CreateBatchRequest(engine, sourceLines, sourceLanguage, targetLanguage, openAiModel);
            var body = await SendAsync(engine, apiKey, request,
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<string> translations;
            try { translations = LlmProtocol.ParseTranslations(body, expectedCount); }
            catch (InvalidBatchTranslationException)
            {
                // Models can return a valid JSON object with the wrong item count.
                // Retry this format failure once; HTTP failures and truncated answers
                // keep their original behavior, and cancellation always takes priority.
                cancellationToken.ThrowIfCancellationRequested();
                body = await SendAsync(engine, apiKey, request, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                translations = LlmProtocol.ParseTranslations(body, expectedCount);
            }
            var results = translations.ToArray();
            for (int index = 0; index < results.Length; index++)
                if (IsUntranslatedParagraph(sourceLines[index], results[index], sourceLanguage, targetLanguage))
                    results[index] = await TranslateAsync(engine, apiKey, sourceLines[index], sourceLanguage, targetLanguage, cancellationToken, openAiModel).ConfigureAwait(false);
            return results;
        }

        private static bool IsUntranslatedParagraph(string original, string translated, string sourceLanguage, string targetLanguage)
            => sourceLanguage.Equals("Chinese", StringComparison.OrdinalIgnoreCase)
                && !targetLanguage.Equals("Chinese", StringComparison.OrdinalIgnoreCase)
                && original.Count(c => c is >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff') >= 12
                && (string.Equals(original.Trim(), translated.Trim(), StringComparison.Ordinal)
                    || targetLanguage is not ("Japanese" or "Chinese")
                        && translated.Any(c => c is >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff'));

        private async Task<string> SendAsync(Translators engine, string apiKey, string requestBody,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new TranslationException("尚未填写 API 密钥，请先在语言设置中添加所选翻译源的密钥。");

            var trimmedKey = apiKey.Trim();
            if (trimmedKey.IndexOfAny(new[] { '\r', '\n', ' ', '\t' }) >= 0)
                throw new TranslationException("API 密钥格式不正确，请粘贴完整密钥并去掉空格或换行。");

            var (baseUrl, _) = LlmProtocol.GetEndpoint(engine);
            using var request = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/chat/completions");
            // Headers belong to this request. Concurrent screenshots or settings changes cannot mix API keys.
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", trimmedKey);
            request.Headers.UserAgent.ParseAdd("Translumo");
            request.Content = new StringContent(requestBody, Encoding.UTF8, "application/json");

            try
            {
                using var response = await _client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    throw new TranslationException(LlmProtocol.DescribeFailure(response.StatusCode));

                return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TranslationException("翻译服务响应超时（60 秒），请检查网络或缩小截图区域后重试。");
            }
            catch (HttpRequestException)
            {
                throw new TranslationException("无法连接翻译服务，请检查网络、代理设置与服务状态后重试。");
            }
        }
    }
}
