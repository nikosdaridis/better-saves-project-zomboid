using System.Globalization;

namespace BetterSaves.Tests.GameIntegration;

/// <summary>
/// Reads where the elements of UserInterfaceStandIn.lua stand and what they drew in its last frame.
/// </summary>
internal static class ElementReader
{
    // The kinds of drawing that UserInterfaceStandIn.lua records.
    public const string PICTURE_DRAWING = "picture";
    public const string RECT_DRAWING = "rect";

    private const char FIELD_SEPARATOR = '\t';

    public static Box ReadBox(ModScriptHost mod, string element)
    {
        string box = mod.Evaluate(
            $$"""
            local element = {{element}}
            local x, y = 0, 0
            local current = element
            while current do
                x = x + (current.x or 0)
                y = y + (current.y or 0)
                current = current.parent
            end
            return table.concat({ x, y, element.width, element.height }, "{{FIELD_SEPARATOR}}")
            """).String;
        return ToBox([.. box.Split(FIELD_SEPARATOR).Select(ToNumber)]);
    }

    public static List<Box> ReadDrawnBoxes(ModScriptHost mod, string kind) =>
    [
        .. mod.Evaluate(
            $$"""
            local lines = {}
            for _, drawing in ipairs(TestUi.drawings) do
                if drawing.kind == "{{kind}}" then
                    lines[#lines + 1] = table.concat({ drawing.x, drawing.y, drawing.width, drawing.height }, "{{FIELD_SEPARATOR}}")
                end
            end
            return table.concat(lines, "\n")
            """).String
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => ToBox([.. line.Split(FIELD_SEPARATOR).Select(ToNumber)]))
    ];

    public static List<ElementText> ReadDrawnTexts(ModScriptHost mod)
    {
        string drawings = mod.Evaluate(
            $$"""
            local lines = {}
            for _, drawing in ipairs(TestUi.drawings) do
                if drawing.kind == "text" then
                    lines[#lines + 1] = table.concat({
                        drawing.text, drawing.ownerType,
                        drawing.x, drawing.y, drawing.width, drawing.height,
                        drawing.ownerX, drawing.ownerY, drawing.ownerWidth, drawing.ownerHeight,
                    }, "{{FIELD_SEPARATOR}}")
                end
            end
            return table.concat(lines, "\n")
            """).String;

        List<ElementText> texts = [];
        foreach (string line in drawings.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Split(FIELD_SEPARATOR);
            double[] numbers = [.. fields.Skip(2).Select(ToNumber)];
            texts.Add(new ElementText(fields[0], fields[1], ToBox(numbers.AsSpan(0, 4)), ToBox(numbers.AsSpan(4))));
        }
        return texts;
    }

    /// <summary>
    /// Reads the buttons that are shown in the element, each with the width of its title.
    /// </summary>
    public static List<ButtonText> ReadButtons(ModScriptHost mod, string element) =>
    [
        .. mod.Evaluate(
            $$"""
            local lines = {}
            for _, child in ipairs({{element}}.children) do
                if child.Type == "ISButton" and child:isVisible() then
                    lines[#lines + 1] = table.concat({
                        child.title, child.tooltip or "",
                        getTextManager():MeasureStringX(UIFont.Small, child.title), child.width,
                    }, "{{FIELD_SEPARATOR}}")
                end
            end
            return table.concat(lines, "\n")
            """).String
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.Split(FIELD_SEPARATOR))
            .Select(static fields => new ButtonText(fields[0], fields[1], ToNumber(fields[2]), ToNumber(fields[3])))
    ];

    private static double ToNumber(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    private static Box ToBox(ReadOnlySpan<double> numbers) => new(numbers[0], numbers[1], numbers[2], numbers[3]);
}

/// <summary>
/// The owner is the element that drew the text.
/// </summary>
internal sealed record ElementText(string Text, string OwnerType, Box Box, Box Owner);

internal sealed record ButtonText(string Title, string Tooltip, double TitleWidth, double Width);

internal sealed record Box(double X, double Y, double Width, double Height)
{
    public const double TOLERANCE = 0.001;

    public double Right => X + Width;

    public double Bottom => Y + Height;

    public bool IsOnWholeDots => double.IsInteger(X) && double.IsInteger(Y);

    public bool Contains(Box other) =>
        other.X >= X - TOLERANCE && other.Right <= Right + TOLERANCE && other.Y >= Y - TOLERANCE && other.Bottom <= Bottom + TOLERANCE;

    public bool Overlaps(Box other) =>
        other.X < Right - TOLERANCE && X < other.Right - TOLERANCE && other.Y < Bottom - TOLERANCE && Y < other.Bottom - TOLERANCE;
}
