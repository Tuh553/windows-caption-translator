namespace WindowsCaptionTranslator.Models;

public sealed class AppSettings
{
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";

    public string Model { get; set; } = "gpt-4o-mini";

    public double FontSize { get; set; } = 32;

    public string TextColor { get; set; } = "#FFFFFFFF";

    public string BackgroundColor { get; set; } = "#CC000000";

    public double BackgroundOpacity { get; set; } = 0.65;

    public double WindowLeft { get; set; } = double.NaN;

    public double WindowTop { get; set; } = double.NaN;

    public double WindowWidth { get; set; } = 900;

    public bool IsLocked { get; set; }

    public string PauseHotkey { get; set; } = "Ctrl+Alt+Space";

    public string VisibilityHotkey { get; set; } = "Ctrl+Alt+H";

    public static AppSettings CreateDefault() => new();

    public void Normalize()
    {
        BaseUrl = string.IsNullOrWhiteSpace(BaseUrl)
            ? "https://api.openai.com/v1"
            : BaseUrl.Trim().TrimEnd('/');
        Model = string.IsNullOrWhiteSpace(Model) ? "gpt-4o-mini" : Model.Trim();
        FontSize = Math.Clamp(FontSize, 14, 96);
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0, 1);
        WindowWidth = Math.Clamp(WindowWidth, 320, 2400);
        TextColor = NormalizeColor(TextColor, "#FFFFFFFF");
        BackgroundColor = NormalizeColor(BackgroundColor, "#CC000000");
    }

    private static string NormalizeColor(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var candidate = value.Trim();
        if (candidate.Length is not (7 or 9) || candidate[0] != '#' ||
            !candidate.AsSpan(1).ToString().All(Uri.IsHexDigit))
        {
            return fallback;
        }

        return candidate.ToUpperInvariant();
    }
}
