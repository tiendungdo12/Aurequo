using System.Text.Json;
using Aurequo.Core.Serialization;

namespace Aurequo.Core.Services;

/// <summary>
/// Supported shell navigation route targets accepted via CLI arguments, JumpList tasks, and IPC payloads.
/// </summary>
public enum ShellRouteTarget
{
    Mcp = 0,
    Skills = 1,
    Settings = 2
}

/// <summary>
/// Parsed command-line and IPC activation options for Aurequo.
/// </summary>
public sealed record ShellLaunchOptions(
    ShellRouteTarget? Route = null,
    bool RescanNow = false,
    bool StartMinimized = false,
    bool Diagnostics = false,
    IReadOnlyList<string>? UnrecognizedArgs = null)
{
    /// <summary>
    /// Maximum allowed UTF-16 character length for serialized IPC JSON payloads.
    /// </summary>
    public const int MaxIpcPayloadLength = 4096;

    /// <summary>
    /// Whether this activation should show and foreground the main application window.
    /// </summary>
    public bool ActivateWindow => !StartMinimized || Route.HasValue;

    /// <summary>
    /// Parses command-line arguments safely, supporting <c>--route &lt;val&gt;</c>, <c>--route=&lt;val&gt;</c>,
    /// <c>--rescan</c>, <c>--minimized</c>, and <c>--diag</c>, while ignoring <c>-ToastActivated</c> and unknown tokens.
    /// </summary>
    public static ShellLaunchOptions Parse(IEnumerable<string>? args)
    {
        if (args is null)
        {
            return new ShellLaunchOptions(UnrecognizedArgs: []);
        }

        var tokens = args as IReadOnlyList<string> ?? args.ToList();
        ShellRouteTarget? route = null;
        bool rescanNow = false;
        bool startMinimized = false;
        bool diagnostics = false;
        var unrecognized = new List<string>();

        for (int i = 0; i < tokens.Count; i++)
        {
            string? raw = tokens[i];
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string token = raw.Trim();

            if (token.Equals("--rescan", StringComparison.OrdinalIgnoreCase))
            {
                rescanNow = true;
                continue;
            }

            if (token.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
            {
                startMinimized = true;
                continue;
            }

            if (token.Equals("--diag", StringComparison.OrdinalIgnoreCase))
            {
                diagnostics = true;
                continue;
            }

            if (token.StartsWith("--route=", StringComparison.OrdinalIgnoreCase))
            {
                string value = token["--route=".Length..];
                if (TryParseRoute(value, out var parsed))
                {
                    route = parsed;
                }
                else
                {
                    unrecognized.Add(token);
                }
                continue;
            }

            if (token.Equals("--route", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < tokens.Count && !string.IsNullOrWhiteSpace(tokens[i + 1]) && !tokens[i + 1].TrimStart().StartsWith('-'))
                {
                    string value = tokens[++i].Trim();
                    if (TryParseRoute(value, out var parsed))
                    {
                        route = parsed;
                    }
                    else
                    {
                        unrecognized.Add(token);
                        unrecognized.Add(value);
                    }
                }
                else
                {
                    unrecognized.Add(token);
                }
                continue;
            }

            if (token.StartsWith("-ToastActivated", StringComparison.OrdinalIgnoreCase))
            {
                // Safely ignore Windows AppNotification cold-launch activation argument.
                continue;
            }

            unrecognized.Add(token);
        }

        return new ShellLaunchOptions(
            Route: route,
            RescanNow: rescanNow,
            StartMinimized: startMinimized,
            Diagnostics: diagnostics,
            UnrecognizedArgs: unrecognized);
    }

    /// <summary>
    /// Attempts to parse a route string strictly against known <see cref="ShellRouteTarget"/> names.
    /// Rejects numeric strings and unknown values.
    /// </summary>
    public static bool TryParseRoute(string? value, out ShellRouteTarget route)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            switch (value.Trim().ToLowerInvariant())
            {
                case "mcp":
                    route = ShellRouteTarget.Mcp;
                    return true;
                case "skills":
                    route = ShellRouteTarget.Skills;
                    return true;
                case "settings":
                    route = ShellRouteTarget.Settings;
                    return true;
            }
        }

        route = default;
        return false;
    }

    /// <summary>
    /// Serializes launch options to a compact JSON payload suitable for Named Pipe IPC transfer.
    /// </summary>
    public string SerializeIpcPayload()
    {
        var dto = new IpcPayloadDto(
            Route: Route?.ToString(),
            RescanNow: RescanNow,
            StartMinimized: StartMinimized,
            Diagnostics: Diagnostics);

        return JsonSerializer.Serialize(dto, IpcPayloadJsonContext.Default.IpcPayloadDto);
    }

    /// <summary>
    /// Validates and deserializes a Named Pipe IPC JSON payload with strict enum validation and length bounds.
    /// </summary>
    public static bool TryDeserializeIpcPayload(string? json, out ShellLaunchOptions options)
    {
        options = new ShellLaunchOptions(UnrecognizedArgs: []);

        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxIpcPayloadLength)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            ShellRouteTarget? route = null;
            bool rescanNow = false;
            bool startMinimized = false;
            bool diagnostics = false;

            foreach (JsonProperty prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name.Equals("Route", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind == JsonValueKind.Null)
                    {
                        route = null;
                    }
                    else if (prop.Value.ValueKind == JsonValueKind.String &&
                             TryParseRoute(prop.Value.GetString(), out var parsedRoute))
                    {
                        route = parsedRoute;
                    }
                    else
                    {
                        return false;
                    }
                }
                else if (prop.Name.Equals("RescanNow", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        rescanNow = prop.Value.GetBoolean();
                    }
                    else if (prop.Value.ValueKind != JsonValueKind.Null)
                    {
                        return false;
                    }
                }
                else if (prop.Name.Equals("StartMinimized", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        startMinimized = prop.Value.GetBoolean();
                    }
                    else if (prop.Value.ValueKind != JsonValueKind.Null)
                    {
                        return false;
                    }
                }
                else if (prop.Name.Equals("Diagnostics", StringComparison.OrdinalIgnoreCase))
                {
                    if (prop.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        diagnostics = prop.Value.GetBoolean();
                    }
                    else if (prop.Value.ValueKind != JsonValueKind.Null)
                    {
                        return false;
                    }
                }
            }

            options = new ShellLaunchOptions(
                Route: route,
                RescanNow: rescanNow,
                StartMinimized: startMinimized,
                Diagnostics: diagnostics,
                UnrecognizedArgs: []);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal sealed record IpcPayloadDto(
        string? Route,
        bool RescanNow,
        bool StartMinimized,
        bool Diagnostics);
}
