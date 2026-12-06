using System.ComponentModel;
using System.Drawing;
using System.Threading.Tasks;
namespace Translumo.Infrastructure { public enum TextTypes { Info } }
namespace Translumo.OCR
{
    public class OcrEnginesFactory
    {
        public object[] Engines { get; set; } = new[] { new object() };
        public IEnumerable<object> GetEngines(object conf, Translumo.Infrastructure.Language.Languages lang) => Engines;
    }
    public class OcrTextLine { public RectangleF BoundingRect {get;set;} public RectangleF? LayoutRect {get;set;} public bool IsCompact {get;set;} public string Text {get;set;} public Color BackgroundColor {get;set;} public bool IsLink {get;set;} public float SourceTextHeight {get;set;} public int SourceLineCount {get;set;}=1; public RectangleF[] SourceRects {get;set;} public byte[] BackgroundPatch {get;set;} public Color ForegroundColor {get;set;} }
}
namespace Translumo.OCR.Configuration
{
    public class OcrGeneralConfiguration { public event PropertyChangedEventHandler PropertyChanged; public object OcrConfigurations => null; }
}
namespace Translumo.Processing.Configuration { public class TextProcessingConfiguration {} }
namespace Translumo.TTS { public class TtsFactory {} public class TtsConfiguration {} }
namespace Translumo.Translation.Configuration
{
    public class TranslationConfiguration
    {
        public event PropertyChangedEventHandler PropertyChanged;
        private Translumo.Infrastructure.Language.Languages _from, _to;
        private int _translator;
        private string _llmApiKey = "";
        public Translumo.Infrastructure.Language.Languages TranslateFromLang { get => _from; set { if (_from == value) return; _from = value; Changed(nameof(TranslateFromLang)); } }
        public Translumo.Infrastructure.Language.Languages TranslateToLang { get => _to; set { if (_to == value) return; _to = value; Changed(nameof(TranslateToLang)); } }
        public int Translator { get => _translator; set { if (_translator == value) return; _translator = value; Changed(nameof(Translator)); } }
        public string LlmApiKey { get => _llmApiKey; set { if (_llmApiKey == value) return; _llmApiKey = value; Changed(nameof(LlmApiKey)); } }
        private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
}
namespace Translumo.Translation
{
    public interface ITranslator { Task<string> TranslateTextAsync(string text); }
    public interface IBatchTranslator
    {
        Task<IReadOnlyList<string>> TranslateLinesAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default);
    }
    public class TranslatorFactory
    {
        public ITranslator Translator;
        public ITranslator CreateTranslator(Configuration.TranslationConfiguration conf) => Translator;
    }
}
namespace Translumo.Processing.Interfaces
{
    public interface ICapturerFactory { IScreenCapturer CreateCapturer(bool reliable); }
    public interface IChatTextMediator { void SendText(string text, bool success); void SendText(string text, Translumo.Infrastructure.TextTypes type); }
}
namespace Translumo.Processing.TextProcessing
{
    public class TextResultCacheService {}
    public class TextDetectionProvider
    {
        public Translumo.Infrastructure.Language.Languages Language {get;set;}
        public int Count;
        public Func<Task<TextDetectionResult>> Detect;
        public Func<object, Task<TextDetectionResult>> DetectEngine;
        public Task<TextDetectionResult> GetTextAsync(object engine, byte[] image)
        {
            Interlocked.Increment(ref Count);
            return DetectEngine != null ? DetectEngine(engine) : Detect();
        }
    }
    public class TextDetectionResult : IComparable
    {
        public Translumo.OCR.OcrTextLine[] Lines {get;set;}
        public float Score {get;set;}
        public object SourceEngine {get;set;}
        public int CompareTo(object obj) => obj is TextDetectionResult other ? Score.CompareTo(other.Score) : 1;
    }
}
