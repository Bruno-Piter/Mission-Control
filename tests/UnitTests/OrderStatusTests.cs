using OrderApi.Data;

namespace UnitTests;

public class OrderStatusTests
{
    [Theory]
    [InlineData(OrderStatus.Accepted)]
    [InlineData(OrderStatus.Charged, StepKind.Charged)]
    [InlineData(OrderStatus.Declined, StepKind.Declined)]
    [InlineData(OrderStatus.Notified, StepKind.Charged, StepKind.Notified)]
    [InlineData(OrderStatus.Notified, StepKind.Notified, StepKind.Charged)]
    [InlineData(OrderStatus.Notified, StepKind.Notified)]
    [InlineData(OrderStatus.Inconsistent, StepKind.Charged, StepKind.Declined)]
    [InlineData(OrderStatus.Inconsistent, StepKind.Declined, StepKind.Charged)]
    [InlineData(OrderStatus.Inconsistent, StepKind.Declined, StepKind.Notified)]
    public void The_status_depends_on_what_happened_and_not_on_the_order_it_arrived(OrderStatus expected, params StepKind[] steps) =>
        Assert.Equal(expected, Order.StatusOf(steps));
}
