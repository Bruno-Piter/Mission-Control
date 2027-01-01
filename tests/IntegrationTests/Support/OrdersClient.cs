using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using OrderApi;
using OrderApi.Data;

namespace IntegrationTests.Support;

/// <summary>Talks to the order API over HTTP, as its callers do.</summary>
static class OrdersClient
{
    public static readonly OrderRequest AnOrder = new("ana", 120, "card");

    static readonly HttpClient Http = new();
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static Task<HttpResponseMessage> PutOrder(this WebApplication orders, Guid id, OrderRequest? request = null) =>
        Http.PutAsJsonAsync(Address(orders, $"orders/{id}"), request ?? AnOrder);

    public static async Task<OrderView> GetOrder(this WebApplication orders, Guid id) =>
        (await Http.GetFromJsonAsync<OrderView>(Address(orders, $"orders/{id}"), Json))!;

    public static async Task<OrderTotals> GetTotals(this WebApplication orders) =>
        (await Http.GetFromJsonAsync<OrderTotals>(Address(orders, "orders/summary"), Json))!;

    public static Task<HttpResponseMessage> Get(this WebApplication service, string path) =>
        Http.GetAsync(Address(service, path));

    static Uri Address(WebApplication service, string path) => new(new Uri(service.Urls.First()), path);
}
