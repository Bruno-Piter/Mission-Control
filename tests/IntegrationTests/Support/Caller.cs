using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;

namespace IntegrationTests.Support;

/// <summary>Calls a service over HTTP, from outside the system.</summary>
static class Caller
{
    // The services instrument every HttpClient of this process, and a real caller does not send
    // them a trace. This one is left out.
    static readonly HttpClient Http = new(new SocketsHttpHandler { ActivityHeadersPropagator = null });

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static Task<HttpResponseMessage> Get(this WebApplication service, string path) =>
        Http.GetAsync(Address(service, path));

    public static async Task<T> Read<T>(this WebApplication service, string path) =>
        (await Http.GetFromJsonAsync<T>(Address(service, path), Json))!;

    public static Task<HttpResponseMessage> Put<T>(this WebApplication service, string path, T body) =>
        Http.PutAsJsonAsync(Address(service, path), body, Json);

    public static Task<HttpResponseMessage> Post(this WebApplication service, string path) =>
        Http.PostAsync(Address(service, path), null);

    public static Task<HttpResponseMessage> Post<T>(this WebApplication service, string path, T body) =>
        Http.PostAsJsonAsync(Address(service, path), body, Json);

    static Uri Address(WebApplication service, string path) => new(new Uri(service.Urls.First()), path);
}
