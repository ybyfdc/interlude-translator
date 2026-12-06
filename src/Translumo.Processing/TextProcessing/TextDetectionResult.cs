using System;
using Translumo.Infrastructure.Language;
using Translumo.OCR;

namespace Translumo.Processing.TextProcessing
{
    public class TextDetectionResult : IComparable
    {
        public string Text { get; set; }

        public string ValidatedText { get; set; }

        public float ValidityScore { get; set; }

        /// <summary>
        /// 识别出的每一行文字及其在截图中的位置框（相对截图左上角）。
        /// 不支持位置的引擎（如 EasyOCR）元素 BoundingRect 为 Empty。
        /// </summary>
        public OcrTextLine[] Lines { get; set; }

        public IOCREngine SourceEngine { get; }

        public LanguageDescriptor Language { get; }

        private const float LONG_SCORE_THRESHOLD = 3.81f;
        private const float EQUAL_TOLERANCE = 0.001f;

        public TextDetectionResult(IOCREngine engine, LanguageDescriptor languageDescriptor)
        {
            SourceEngine = engine;
            Language = languageDescriptor;
        }

        public int CompareTo(object obj)
        {
            var anotherResult = obj as TextDetectionResult;
            if (anotherResult == null)
            {
                return 1;
            }
            
            var thisLength = (ValidatedText ?? Text ?? string.Empty).Length;
            var otherLength = (anotherResult.ValidatedText ?? anotherResult.Text ?? string.Empty).Length;
            var shorterLength = Math.Min(thisLength, otherLength);
            var longerLength = Math.Max(thisLength, otherLength);
            var thisScore = float.IsFinite(ValidityScore) ? ValidityScore : float.MinValue;
            var otherScore = float.IsFinite(anotherResult.ValidityScore) ? anotherResult.ValidityScore : float.MinValue;

            var multiplicator = Math.Max(2.5 - shorterLength, 0) + 2;
            if (shorterLength > 0 && longerLength / (double)shorterLength >= multiplicator)
            {
                if (longerLength == thisLength && thisScore >= LONG_SCORE_THRESHOLD)
                {
                    return 1;
                }

                if (longerLength == otherLength && otherScore >= LONG_SCORE_THRESHOLD)
                {
                    return -1;
                }
            }

            if (Math.Abs((double)thisScore - otherScore) < EQUAL_TOLERANCE)
            {
                return (SourceEngine?.Confidence ?? 0).CompareTo(anotherResult.SourceEngine?.Confidence ?? 0);
            }

            return thisScore.CompareTo(otherScore);
        }
    }
}
