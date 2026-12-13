using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neptune;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static T Load<T>(string file, T fallback)
    {
        try
        {
            if (!File.Exists(file)) return fallback;
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Options) ?? fallback;
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    public static void Save(string file, object value)
    {
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, value.GetType(), Options));
        File.Move(temp, file, overwrite: true);
    }
}
