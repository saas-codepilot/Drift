using System.Text.Json;

namespace MacAerialScreenSaver.Trial;

/// <summary>Messages the HTML test page sends back to the app.</summary>
internal abstract record TrialMessage;

/// <summary>A batch of presented frames plus the current video size and the browser's own frame counters.</summary>
internal sealed record FramesMessage(
    IReadOnlyList<FrameSample> Samples,
    int Width,
    int Height,
    double? DurationSeconds,
    long? TotalFrames,
    long? DroppedFrames) : TrialMessage;

/// <summary>Milliseconds from setting the video source until the first frame was drawn.</summary>
internal sealed record FirstFrameMessage(double Ms) : TrialMessage;

internal sealed record CapsMessage(IReadOnlyList<CodecCapability> Items, string? Note) : TrialMessage;

internal sealed record VideoErrorMessage(int Code, string Text) : TrialMessage;

internal sealed record KeyMessage(string Key) : TrialMessage;

internal static class TrialMessageParser
{
    /// <summary>Parses one JSON message. Returns null for anything unknown or damaged; never throws.</summary>
    public static TrialMessage? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("type", out JsonElement typeElement) ||
                typeElement.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return typeElement.GetString() switch
            {
                "frames" => ParseFrames(root),
                "first" => ParseFirst(root),
                "caps" => ParseCaps(root),
                "error" => ParseError(root),
                "key" => ParseKey(root),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // A field had an unexpected type.
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string DescribeVideoError(int code) => code switch
    {
        1 => "Playback was aborted.",
        2 => "A network or file-reading error stopped playback.",
        3 => "The video could not be decoded (damaged file, or a codec the browser cannot decode).",
        4 => "WebView2 cannot open this file: its format or codec is not supported.",
        _ => "WebView2 reported a video error.",
    };

    private static TrialMessage ParseFrames(JsonElement root)
    {
        var samples = new List<FrameSample>();

        if (root.TryGetProperty("samples", out JsonElement array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement pair in array.EnumerateArray())
            {
                if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() < 2)
                {
                    continue;
                }

                // [null, null] is the page's way of saying "the video was moved by hand here".
                samples.Add(pair[0].ValueKind == JsonValueKind.Null
                    ? FrameTimingAnalyzer.SeekMarker
                    : new FrameSample(pair[0].GetDouble(), pair[1].GetDouble()));
            }
        }

        return new FramesMessage(
            samples,
            (int)GetNumber(root, "w").GetValueOrDefault(0),
            (int)GetNumber(root, "h").GetValueOrDefault(0),
            GetNumber(root, "dur"),
            (long?)GetNumber(root, "total"),
            (long?)GetNumber(root, "dropped"));
    }

    private static TrialMessage? ParseFirst(JsonElement root)
    {
        double? ms = GetNumber(root, "ms");
        return ms is null ? null : new FirstFrameMessage(ms.Value);
    }

    private static TrialMessage ParseCaps(JsonElement root)
    {
        var items = new List<CodecCapability>();

        if (root.TryGetProperty("items", out JsonElement array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in array.EnumerateArray())
            {
                string name = item.TryGetProperty("name", out JsonElement n) && n.ValueKind == JsonValueKind.String
                    ? n.GetString() ?? "?"
                    : "?";

                string? error = item.TryGetProperty("error", out JsonElement e) && e.ValueKind == JsonValueKind.String
                    ? e.GetString()
                    : null;

                items.Add(new CodecCapability(
                    name,
                    GetBool(item, "supported"),
                    GetBool(item, "smooth"),
                    GetBool(item, "efficient"),
                    error));
            }
        }

        string? note = root.TryGetProperty("note", out JsonElement noteElement) && noteElement.ValueKind == JsonValueKind.String
            ? noteElement.GetString()
            : null;

        return new CapsMessage(items, note);
    }

    private static TrialMessage ParseError(JsonElement root)
    {
        int code = (int)GetNumber(root, "code").GetValueOrDefault(0);
        string text = DescribeVideoError(code);

        string? detail = GetString(root, "detail");
        if (!string.IsNullOrWhiteSpace(detail))
        {
            text += $" ({detail})";
        }

        return new VideoErrorMessage(code, text);
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static TrialMessage? ParseKey(JsonElement root)
    {
        return root.TryGetProperty("key", out JsonElement key) && key.ValueKind == JsonValueKind.String
            ? new KeyMessage(key.GetString() ?? "")
            : null;
    }

    private static double? GetNumber(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number)
        {
            return value.GetDouble();
        }

        return null;
    }

    private static bool GetBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
}
