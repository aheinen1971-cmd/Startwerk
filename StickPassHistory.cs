using System.IO;
using System.Text.Json;

namespace Startwerk;

public sealed record StickFile(string Path, long Bytes, string Sha256);
public sealed class StickEvidence
{
    public List<StickFile> Files { get; set; } = [];
    public long RawBytes { get; set; }
    public string? RawSha256 { get; set; }
}

public sealed class StickPassHistory
{
    readonly string folder;
    public StickPassHistory(string folder) => this.folder = Path.GetFullPath(folder);
    public static StickPassHistory Current => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Startwerk", "Stickpaesse"));

    public void Save(StickPass pass)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, pass.Id.ToString("N") + ".json");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(pass));
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    public List<StickPass> Load()
    {
        if (!Directory.Exists(folder)) return [];
        var result = new List<StickPass>();
        foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id)) continue;
            try
            {
                if (new FileInfo(path).Length > 16 * 1024 * 1024) continue;
                var pass = JsonSerializer.Deserialize<StickPass>(File.ReadAllText(path));
                if (pass is null || pass.Id != id || pass.Target is null || pass.Plan?.Image is null
                    || pass.Evidence is null || pass.Evidence.Files is null || pass.Sha256?.Length != 64) continue;
                // Reconnected drive numbers and historical results do not prove present-day content.
                pass.CanProbe = false;
                result.Add(pass);
            }
            catch (IOException) { }
            catch (JsonException) { }
        }
        return result.OrderByDescending(pass => pass.WrittenAt).ToList();
    }
}
