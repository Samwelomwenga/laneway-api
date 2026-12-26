namespace Laneway.Api;

public static class TextCut
{
    public static string CutTo(this string text, int length)
    {
        ArgumentNullException.ThrowIfNull(text);

        return text.Length <= length
            ? text
            : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }
}
