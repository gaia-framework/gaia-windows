using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gaia.Sdk.Core;
using Gaia.Sdk.Protocol;

internal static class ContractExamples
{
    // Exercise the packaged public methods and wire models against the same
    // published examples used by the backend OpenAPI checks.
    internal static void Verify(string path)
    {
        using var spec = JsonDocument.Parse(File.ReadAllBytes(path));
        var methods = typeof(GaiaProtocolClient).GetMethods()
            .Where(m => m.DeclaringType == typeof(GaiaProtocolClient))
            .ToLookup(m => m.Name, StringComparer.OrdinalIgnoreCase);
        var operations = 0;
        var examples = 0;
        foreach (var route in spec.RootElement.GetProperty("paths").EnumerateObject())
        {
            if (!route.Name.StartsWith("/api/v1/", StringComparison.Ordinal)) continue;
            foreach (var verb in route.Value.EnumerateObject())
            {
                if (verb.Value.ValueKind != JsonValueKind.Object || !verb.Value.TryGetProperty("operationId", out var id)) continue;
                var operation = id.GetString()!;
                var method = methods[operation + "Async"].First();
                operations++;
                var body = method.GetParameters().SingleOrDefault(p => p.Name == "body");
                if (body != null) Check(verb.Value.GetProperty("requestBody"), body.ParameterType);
                var result = method.ReturnType.GenericTypeArguments.SingleOrDefault();
                if (result is { IsGenericType: true } && result.GetGenericTypeDefinition() == typeof(RedirectOrJson<>))
                    result = result.GenericTypeArguments[0];
                if (result != null && result != typeof(HttpResponseMessage))
                    foreach (var response in verb.Value.GetProperty("responses").EnumerateObject())
                        if (response.Name.StartsWith('2')) Check(response.Value, result);

                void Check(JsonElement payload, Type type)
                {
                    if (!payload.TryGetProperty("content", out var content)
                        || !content.TryGetProperty("application/json", out var json)) return;
                    if (json.TryGetProperty("example", out var example)) RoundTrip(example);
                    if (json.TryGetProperty("examples", out var named))
                        foreach (var entry in named.EnumerateObject())
                            if (entry.Value.TryGetProperty("value", out var sample)) RoundTrip(sample);

                    void RoundTrip(JsonElement sample)
                    {
                        var value = JsonSerializer.Deserialize(sample, type, GaiaJson.Options);
                        var output = JsonSerializer.SerializeToNode(value, type, GaiaJson.Options);
                        if (!JsonNode.DeepEquals(JsonNode.Parse(sample.GetRawText()), output))
                            throw new InvalidOperationException($"Example changed during round trip for {operation} ({type.Name}).");
                        examples++;
                    }
                }
            }
        }
        if (operations == 0 || examples == 0 || operations != methods.Count)
            throw new InvalidOperationException("The supplied contract does not match the packaged client.");
        Console.WriteLine($"{operations} operations and {examples} request/response examples verified.");
    }
}
