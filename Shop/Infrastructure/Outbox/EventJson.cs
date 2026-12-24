using System.Text.Json;
using System.Text.Json.Serialization;

namespace Shop.Infrastructure.Outbox;

public static class EventJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}
