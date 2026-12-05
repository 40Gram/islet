using System.Text.Json;

namespace NetBond.Client;

static class AppSettings
{
    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetBond");
    static string FilePath => Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions J = new() { WriteIndented = true };

    public static ClientOptions Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<ClientOptions>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new ClientOptions();
    }

    public static void Save(ClientOptions o)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(o, J));
        }
        catch { }
    }
}
