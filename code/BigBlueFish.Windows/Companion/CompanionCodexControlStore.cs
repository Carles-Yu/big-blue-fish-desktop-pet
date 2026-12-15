using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace BigBlueFish.Windows;

internal sealed class CodexControlRecord
{
    public string Id { get; set; } = "";
    public string? ThreadId { get; set; }
    public string Directory { get; set; } = "";
    public string Task { get; set; } = "";
    public string Status { get; set; } = "unknown";
    public string Transcript { get; set; } = "";
    public DateTimeOffset Updated { get; set; }
}

// Control sessions stay out of agent-active.json. A session that was still
// running when the app stopped is loaded as unknown, never as still running.
internal sealed class CodexControlStore
{
    internal static readonly string[] Statuses = ["running", "waiting_user", "completed", "failed", "cancelled", "interrupted", "unknown"];
    private readonly string path;
    private CodexControlRecord[] records = [];
    internal CodexControlRecord[] Records => records;

    internal CodexControlStore(string path)
    {
        this.path = path;
        if (!File.Exists(path)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<CodexControlRecord[]>(File.ReadAllBytes(path)) ?? [];
            bool changed = false;
            records = loaded.Where(r => r != null && !string.IsNullOrWhiteSpace(r.Id)).Select(r =>
            {
                if (r.Status is "running" or "waiting_user")
                {
                    changed = true;
                    return Copy(r, "unknown");
                }
                if (!Statuses.Contains(r.Status)) { changed = true; return Copy(r, "unknown"); }
                return r;
            }).ToArray();
            if (changed) Save(records);
        }
        catch (JsonException)
        {
            File.Move(path, path + ".invalid-" + Guid.NewGuid().ToString("N"));
            records = [];
        }
    }

    private static CodexControlRecord Copy(CodexControlRecord r, string status) => new()
    {
        Id = r.Id, ThreadId = r.ThreadId, Directory = r.Directory, Task = r.Task,
        Status = status, Transcript = r.Transcript, Updated = r.Updated
    };

    internal void Upsert(CodexControlRecord record)
    {
        var next = records.Where(r => r.Id != record.Id).Append(record).OrderByDescending(r => r.Updated).Take(40).ToArray();
        Save(next);
    }

    private void Save(CodexControlRecord[] next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(next));
        if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
        else File.Move(temp, path);
        records = next;
    }
}