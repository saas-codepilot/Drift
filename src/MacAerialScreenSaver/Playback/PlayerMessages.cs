using System.Text.Json;

namespace MacAerialScreenSaver.Playback;

/// <summary>What the crossfade page tells the app.</summary>
internal abstract record PlayerMessage;

/// <summary>The page wants the next video. <see cref="Purpose"/> is echoed back: "front" (play now) or "standby" (preload).</summary>
internal sealed record NeedMessage(string Purpose) : PlayerMessage;

/// <summary>A video is now visible and playing.</summary>
/// <summary>Width and Height are the real decoded size of the video as the browser reports it (0 when unknown).</summary>
internal sealed record PlayingMessage(string Id, int Width = 0, int Height = 0) : PlayerMessage;

internal sealed record ItemErrorMessage(string Id, int Code, string Text) : PlayerMessage;

/// <summary>The user did something (mouse, key, touch). The app decides whether the grace period has passed.</summary>
internal sealed record InputMessage(string Kind) : PlayerMessage;

internal sealed record LogMessage(string Text) : PlayerMessage;

internal sealed record FatalMessage(string Text) : PlayerMessage;

/// <summary>Measured by the page while a clip plays: the real frame rate and how many frames the browser had to drop (-1 = not available).</summary>
internal sealed record StatsMessage(string Id, double Fps, int Dropped, int Total) : PlayerMessage;

internal static class PlayerMessageParser
{
    /// <summary>Parses one JSON message. Returns null for anything unknown or damaged; never throws.</summary>
    public static PlayerMessage? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "type") is not string type)
            {
                return null;
            }

            return type switch
            {
                "need" => new NeedMessage(Str(root, "purpose") == "standby" ? "standby" : "front"),
                "playing" => Str(root, "id") is string id ? new PlayingMessage(id, Int(root, "w"), Int(root, "h")) : null,
                "itemError" => new ItemErrorMessage(Str(root, "id") ?? "", Int(root, "code"), Str(root, "text") ?? "unknown error"),
                "input" => new InputMessage(Str(root, "kind") ?? "unknown"),
                "log" => new LogMessage(Str(root, "text") ?? ""),
                "fatal" => new FatalMessage(Str(root, "text") ?? "unknown error"),
                "stats" => Str(root, "id") is string sid ? new StatsMessage(sid, Num(root, "fps"), Int(root, "dropped", -1), Int(root, "total", -1)) : null,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int Int(JsonElement e, string name, int fallback = 0) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : fallback;

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) && !double.IsNaN(d) ? d : 0;
}
