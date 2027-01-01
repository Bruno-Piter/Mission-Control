using OrderApi;

namespace UnitTests;

public class OrderRequestTests
{
    [Theory]
    [InlineData("ana", 10.50, "card")]
    [InlineData("ana", 0, "card", "amount")]
    [InlineData("ana", -50, "card", "amount")]
    [InlineData("ana", 10.005, "card", "amount")]
    [InlineData("ana", 10_000_000_000_000_000, "card", "amount")]
    [InlineData(" ", 10, "card", "customerId")]
    [InlineData("ana\0", 10, "card", "customerId")]
    [InlineData("ana", 10, null, "paymentMethod")]
    [InlineData("ana", 10, "card\0", "paymentMethod")]
    [InlineData(null, 0, "", "amount", "customerId", "paymentMethod")]
    public void Says_which_fields_are_wrong(string? customer, decimal amount, string? paymentMethod, params string[] wrong) =>
        Assert.Equal(wrong, new OrderRequest(customer, amount, paymentMethod).Problems().Keys.Order());
}
