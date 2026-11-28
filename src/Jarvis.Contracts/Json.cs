using System.Text.Json;

namespace Jarvis.Contracts;

/// <summary>Shared camelCase JSON options (api-routes.md conventions).</summary>
public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
