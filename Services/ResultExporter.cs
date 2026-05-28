using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using ETDucky.AvProfiler.Models;

namespace ETDucky.AvProfiler.Services;

/// <summary>
/// Save/load a CaptureSummary as JSON. The exported file is the canonical
/// portable artifact for sharing in tickets, attaching to bug reports, or
/// loading as the "before" side of a Compare run.
///
/// Format choice: System.Text.Json with WriteIndented for readability.
/// Records serialise out of the box, the file is human-grep-able, and any
/// future format-version migration can key on a top-level schemaVersion.
/// </summary>
public static class ResultExporter
{
    private const int  SchemaVersion = 1;
    private static readonly JsonSerializerOptions _opts = new()
    {
        WriteIndented        = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters           = { new JsonStringEnumConverter() },
    };

    public static void Save(CaptureSummary summary, string filePath)
    {
        var envelope = new Envelope(SchemaVersion, summary);
        var json = JsonSerializer.Serialize(envelope, _opts);
        File.WriteAllText(filePath, json);
    }

    public static CaptureSummary? Load(string filePath)
    {
        var json = File.ReadAllText(filePath);
        var env  = JsonSerializer.Deserialize<Envelope>(json, _opts);
        if (env is null) return null;
        if (env.SchemaVersion != SchemaVersion)
            throw new InvalidDataException(
                $"Report schemaVersion {env.SchemaVersion} is not " +
                $"supported by this build (expected {SchemaVersion}).");
        return env.Summary;
    }

    private sealed record Envelope(int SchemaVersion, CaptureSummary Summary);
}
