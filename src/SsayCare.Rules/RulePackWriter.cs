using System.Text.Json;

namespace SsayCare.Rules;

/// <summary>Kural paketini <see cref="RulePackReader"/>'ın okuduğu biçimde yazar.</summary>
public static class RulePackWriter
{
    public static byte[] Write(RulePack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteNumber("version", pack.Version);
            json.WriteStartArray("rules");
            foreach (var rule in pack.Rules)
            {
                json.WriteStartObject();
                json.WriteString("id", rule.Id);
                if (rule.Name is not null)
                {
                    json.WriteString("name", rule.Name);
                }

                json.WriteString("risk", rule.Risk.ToString());
                json.WriteString("mode", rule.Mode.ToString());
                json.WriteStartArray("roots");
                foreach (var root in rule.Roots)
                {
                    json.WriteStartObject();
                    json.WriteString("base", root.Base.ToString());
                    json.WriteString("path", root.Path);
                    json.WriteEndObject();
                }

                json.WriteEndArray();
                WriteStrings(json, "patterns", rule.Patterns);
                json.WriteBoolean("recursive", rule.Recursive);
                json.WriteNumber("minimumAgeDays", rule.MinimumAgeDays);
                WriteStrings(json, "blockingProcesses", rule.BlockingProcesses);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void WriteStrings(Utf8JsonWriter json, string name, IReadOnlyList<string> values)
    {
        json.WriteStartArray(name);
        foreach (var value in values)
        {
            json.WriteStringValue(value);
        }

        json.WriteEndArray();
    }
}
