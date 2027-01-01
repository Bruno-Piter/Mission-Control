using Microsoft.AspNetCore.Builder;
using OrderApi;
using OrderApi.Data;

namespace IntegrationTests.Support;

static class OrdersClient
{
    public static readonly OrderRequest AnOrder = new("ana", 120, "card");

    public static Task<HttpResponseMessage> PutOrder(this WebApplication orders, Guid id, OrderRequest? request = null) =>
        orders.Put($"orders/{id}", request ?? AnOrder);

    public static Task<OrderView> GetOrder(this WebApplication orders, Guid id) => orders.Read<OrderView>($"orders/{id}");

    public static Task<OrderTotals> GetTotals(this WebApplication orders) => orders.Read<OrderTotals>("orders/summary");
}
