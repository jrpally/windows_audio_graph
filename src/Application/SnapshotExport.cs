using System.IO;
using System.Text.Json;

namespace AudioInspector;
internal static class SnapshotExport {
    private static readonly JsonSerializerOptions Options=new(){WriteIndented=true};
    public static void Write(string path, Snapshot snapshot) =>
        File.WriteAllText(path,JsonSerializer.Serialize(snapshot,Options));
}
