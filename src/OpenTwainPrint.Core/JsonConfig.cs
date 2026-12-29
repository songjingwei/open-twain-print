using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTwainPrint.Core;

internal static class JsonConfig
{
    // All writes, including read-modify-write updates from the two UIs, go through one Agent.
    internal static readonly object Gate = new();
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        NumberHandling = JsonNumberHandling.Strict,
        PropertyNameCaseInsensitive = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal static T Read<T>(string path, Func<T> initial, Action<T> validate) where T : class
    {
        if (!File.Exists(path) && !File.Exists(path + ".bak"))
        {
            var first = initial();
            validate(first);
            Write(path, first);
            return first;
        }
        T Load(string file)
        {
            if (new FileInfo(file).Length > 1024 * 1024) throw Invalid();
            using var stream = File.OpenRead(file);
            using var document = JsonDocument.Parse(stream);
            T data;
            try { data = document.RootElement.Deserialize<T>(Json) ?? throw Invalid(); }
            catch (JsonException) { throw Invalid(); }
            validate(data);
            return data;
        }
        try { return Load(path); }
        catch (Exception ex) when (ex is JsonException or FileNotFoundException)
        {
            // Never overwrite an unsupported future schema or a semantically invalid manual edit.
            if (!File.Exists(path + ".bak")) throw Invalid();
            T backup;
            try { backup = Load(path + ".bak"); }
            catch (JsonException) { throw Invalid(); }
            Write(path, backup, recovering: true);
            return backup;
        }
    }

    internal static void Write<T>(string path, T value, bool recovering = false)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        if (bytes.Length > 1024 * 1024) throw Invalid();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, path + (recovering ? ".invalid" : ".bak"));
            else File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    internal static JobException Invalid() => new(400, "config.invalid", "配置格式、版本或参数无效，请检查 JSON 文件。");
}
