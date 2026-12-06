using System.Drawing;
using Translumo.Infrastructure.Language;
using Translumo.OCR;
using Translumo.Processing.TextProcessing;

var passed = 0;
void Check(bool condition, string message = "Assertion failed")
{
    if (!condition) throw new Exception(message);
}
void Run(string name, Action scenario)
{
    try { scenario(); }
    catch (Exception ex) { throw new Exception("FAIL " + name, ex); }
    passed++;
    Console.WriteLine("PASS " + name);
}
OcrTextLine Line(string text, float x, float y, float width = 100, float height = 20) =>
    new() { Text = text, BoundingRect = new RectangleF(x, y, width, height), BackgroundColor = Color.Black };
OcrTextLine[] Merge(params OcrTextLine[][] groups) => OcrResultCombiner.Combine(groups);

Run("A lower-priority result restores the independent small footer", () =>
{
    var primary = new[] { Line("Latest from our changelog", 15, 20, 370, 30), Line("AI Scan for pull requests", 80, 580, 600, 30) };
    var footer = Line("View changelog", 80, 649, 190, 22);
    var merged = Merge(primary, new[] { Line(primary[0].Text, 16, 21, 368, 29), Line(primary[1].Text, 80, 580, 600, 30), footer });
    Check(merged.Length == 3 && merged.Contains(footer));
});
Run("One wide supplemental line cannot duplicate eight primary buttons", () =>
{
    var primary = Enumerable.Range(0, 8).Select(index => Line("Button " + index, 20 + index * 110, 100, 70, 20)).ToArray();
    var merged = Merge(primary, new[] { Line("Button 0 Button 1 Button 2 Button 3 Button 4 Button 5 Button 6 Button 7", 20, 99, 840, 22) });
    Check(merged.Length == 8 && primary.All(line => merged.Contains(line)));
});
Run("Different words on the same row remain independent", () =>
{
    var primary = Line("Ask", 20, 100, 40);
    var additional = Line("All repositories", 200, 100, 170);
    Check(Merge(new[] { primary }, new[] { additional }).SequenceEqual(new[] { primary, additional }));
});
Run("The same text at different positions is retained", () =>
{
    var first = Line("Open", 20, 100);
    var second = Line("Open", 20, 200);
    Check(Merge(new[] { first }, new[] { second }).Length == 2);
});
Run("A control-sized LayoutRect cannot swallow a separate footer", () =>
{
    var main = Line("Latest from our changelog", 15, 20, 370, 30);
    main.LayoutRect = new RectangleF(0, 0, 1000, 800);
    var footer = Line("View changelog", 80, 649, 190, 22);
    Check(Merge(new[] { main }, new[] { footer }).Length == 2);
});
Run("Primary line references and all metadata survive merging", () =>
{
    var primary = Line("Ask", 20, 100, 40);
    primary.LayoutRect = new RectangleF(5, 90, 100, 40);
    primary.IsCompact = true;
    primary.IsLink = true;
    primary.BackgroundColor = Color.FromArgb(12, 34, 56);
    var duplicate = Line("ASK", 19, 99, 42, 22);
    duplicate.LayoutRect = new RectangleF(0, 0, 999, 999);
    var merged = Merge(new[] { primary }, new[] { duplicate });
    Check(merged.Length == 1 && ReferenceEquals(merged[0], primary));
    Check(merged[0].LayoutRect == new RectangleF(5, 90, 100, 40) && merged[0].IsCompact && merged[0].IsLink
        && merged[0].BackgroundColor == Color.FromArgb(12, 34, 56));
});
Run("All valid primary segments survive even when their own boxes overlap", () =>
{
    var primary = new[] { Line("First", 20, 100), Line("Second", 25, 100) };
    Check(Merge(primary).SequenceEqual(primary));
});
Run("Invalid text and non-finite or non-positive geometry are discarded", () =>
{
    var invalid = new[]
    {
        null, Line(" ", 0, 0), Line(null, 0, 0), Line("NaN x", float.NaN, 0),
        Line("Infinite y", 0, float.PositiveInfinity), Line("Infinite width", 0, 0, float.PositiveInfinity),
        Line("NaN height", 0, 0, 10, float.NaN), Line("Zero width", 0, 0, 0),
        Line("Negative height", 0, 0, 10, -1), Line("Overflow right", float.MaxValue, 0, float.MaxValue),
        Line("Overflow bottom", 0, float.MaxValue, 10, float.MaxValue)
    };
    var valid = Line("Valid", 20, 20);
    Check(Merge(invalid, new[] { valid }).SequenceEqual(new[] { valid }));
});
Run("Empty or null earlier results fall back to the first usable group", () =>
{
    var fallback = new[] { Line("One", 20, 100), Line("Two", 25, 100) };
    Check(Merge(null, Array.Empty<OcrTextLine>(), new[] { Line("", 0, 0) }, fallback).SequenceEqual(fallback));
    Check(OcrResultCombiner.Combine(null).Length == 0);
});
Run("Supplemental duplicates are suppressed across later results", () =>
{
    var primary = Line("Heading", 20, 20);
    var footer = Line("View changelog", 80, 649, 190, 22);
    var merged = Merge(new[] { primary }, new[] { footer }, new[] { Line("View changelog ->", 79, 648, 210, 24) });
    Check(merged.Length == 2 && ReferenceEquals(merged[1], footer));
});
Run("Touching edges and tiny incidental overlap do not discard independent words", () =>
{
    var primary = Line("Left", 20, 100, 100, 20);
    Check(Merge(new[] { primary }, new[] { Line("Touching", 120, 100) }).Length == 2);
    Check(Merge(new[] { primary }, new[] { Line("One pixel overlap", 119, 100) }).Length == 2);
    Check(Merge(new[] { primary }, new[] { Line("Next row", 20, 119) }).Length == 2);
});
Run("The combiner leaves source arrays and original object fields unchanged", () =>
{
    var lower = Line("Footer", 20, 200);
    var upper = Line("Heading", 20, 20);
    var source = new[] { lower, upper };
    var additional = new[] { Line("Extra", 220, 20) };
    var originalBounds = source.Select(line => line.BoundingRect).ToArray();
    var originalText = source.Select(line => line.Text).ToArray();
    var merged = Merge(source, additional);
    Check(source.SequenceEqual(new[] { lower, upper }) && additional.Length == 1);
    Check(source.Select(line => line.BoundingRect).SequenceEqual(originalBounds));
    Check(source.Select(line => line.Text).SequenceEqual(originalText));
    Check(ReferenceEquals(merged[0], upper) && ReferenceEquals(merged[2], lower));
});

TextDetectionResult Detection(float score, int confidence = 10, string text = "ordinary") =>
    new(new StubEngine(confidence), new LanguageDescriptor { Language = Languages.English })
    { ValidityScore = score, Text = text };

Run("Comparison handles null validated text, fallback text and missing engines", () =>
{
    var first = Detection(4);
    var second = Detection(4, text: "enhanced");
    Check(first.ValidatedText == null && first.CompareTo(second) == 0);
    first.Text = null;
    second.Text = null;
    Check(first.CompareTo(second) == 0 && first.CompareTo(null) == 1);
    Check(new TextDetectionResult(null, null).CompareTo(new TextDetectionResult(null, null)) == 0);
});
Run("Equal score and confidence compare equally and keep stable priority", () =>
{
    var first = Detection(4);
    var second = Detection(4);
    Check(first.CompareTo(second) == 0 && second.CompareTo(first) == 0);
    Check(new[] { first, second }.OrderByDescending(result => result).SequenceEqual(new[] { first, second }));
});
Run("Non-finite OCR validity scores rank below finite results", () =>
{
    var finite = Detection(0);
    foreach (var score in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
    {
        var invalid = Detection(score, 100);
        Check(invalid.CompareTo(finite) < 0 && finite.CompareTo(invalid) > 0);
        Check(ReferenceEquals(new[] { invalid, finite }.OrderByDescending(result => result).First(), finite));
    }
});
Run("Normal comparisons prefer validity then confidence for otherwise equal text", () =>
{
    Check(Detection(5, 1).CompareTo(Detection(4, 100)) > 0);
    Check(Detection(4, 20).CompareTo(Detection(4, 10)) > 0);
    Check(Detection(4, 10).CompareTo(Detection(4, 20)) < 0);
});

Console.WriteLine($"Passed {passed} OCR merge regression checks.");

sealed class StubEngine(int confidence) : IOCREngine
{
    public byte PrimaryPriority => 0;
    public bool SecondaryPrimaryCheck => false;
    public int Confidence => confidence;
    public Languages DetectionLanguage => Languages.English;
    public string[] GetTextLines(byte[] image) => throw new NotSupportedException("Comparison tests never execute OCR.");
    public OcrTextLine[] GetTextLinesWithRects(byte[] image) => throw new NotSupportedException("Comparison tests never execute OCR.");
}
