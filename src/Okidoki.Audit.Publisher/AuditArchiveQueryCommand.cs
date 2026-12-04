using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Okidoki.App.Interfaces.Services;
using Okidoki.Domain.Entities;

namespace Okidoki.Audit.Publisher;

public static class AuditArchiveQueryCommand
{
    public static async Task RunAsync(
        string[] args,
        IAuditLogReader reader,
        TextWriter output,
        CancellationToken cancellationToken = default
    )
    {
        var query = Parse(args);
        var entries = await reader.QueryAsync(query, cancellationToken);
        foreach (var entry in entries)
            await output.WriteLineAsync(JsonSerializer.Serialize(entry, SerializerOptions));
    }

    private static AuditLogQuery Parse(string[] args)
    {
        var allowedOptions = new HashSet<string>(
            [
                "--actor-id",
                "--action",
                "--target-kind",
                "--target-id",
                "--outcome",
                "--from",
                "--to",
                "--before-id",
                "--limit",
            ],
            StringComparer.Ordinal
        );
        var values = args.Skip(1)
            .Chunk(2)
            .ToDictionary(
                pair =>
                    pair.Length == 2
                        ? pair[0]
                        : throw new ArgumentException(
                            $"Audit query option '{pair[0]}' requires a value."
                        ),
                pair =>
                    pair.Length == 2
                        ? pair[1]
                        : throw new ArgumentException(
                            $"Audit query option '{pair[0]}' requires a value."
                        ),
                StringComparer.Ordinal
            );
        var unsupported = values.Keys.FirstOrDefault(x => !allowedOptions.Contains(x));
        if (unsupported is not null)
            throw new ArgumentException($"Unknown audit query option '{unsupported}'.");

        return new AuditLogQuery
        {
            ActorId = Get(values, "--actor-id"),
            Action = Get(values, "--action"),
            TargetKind = Get(values, "--target-kind"),
            TargetId = Get(values, "--target-id"),
            Outcome = Get(values, "--outcome") is { } outcome
                ? Enum.Parse<AuditLogOutcome>(outcome, ignoreCase: true)
                : null,
            FromUtc = ParseDate(Get(values, "--from")),
            ToUtc = ParseDate(Get(values, "--to")),
            BeforeId = Get(values, "--before-id") is { } beforeId
                ? long.Parse(beforeId, CultureInfo.InvariantCulture)
                : null,
            Limit = Get(values, "--limit") is { } limit
                ? int.Parse(limit, CultureInfo.InvariantCulture)
                : 50,
        };
    }

    private static string? Get(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) ? value : null;

    private static DateTime? ParseDate(string? value) =>
        value is null
            ? null
            : DateTime.Parse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal
            );

    private static readonly JsonSerializerOptions SerializerOptions = new(
        JsonSerializerDefaults.Web
    )
    {
        Converters = { new JsonStringEnumConverter() },
    };
}
