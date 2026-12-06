using Translumo.Infrastructure.Language;

namespace Translumo.OCR
{
    public interface IOCREngine
    {
        byte PrimaryPriority { get; }
        bool SecondaryPrimaryCheck { get; }
        int Confidence { get; }
        Languages DetectionLanguage { get; }

        string[] GetTextLines(byte[] image);

        /// <summary>
        /// 与 GetTextLines 相同，但同时返回每一行在截图中的位置框。
        /// 不支持位置的引擎可返回 RectangleF.Empty。
        /// </summary>
        OcrTextLine[] GetTextLinesWithRects(byte[] image);
    }
}
