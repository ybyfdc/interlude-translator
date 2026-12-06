namespace Translumo.Translation.Llm
{
    public sealed class LlmContainer : TranslationContainer
    {
        internal LlmApiClient Client { get; } = new();

        public LlmContainer(bool isPrimary = false) : base(isPrimary)
        {
        }
    }
}
